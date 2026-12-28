using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Services;

internal sealed record ReviewerBridgeBegin(string RequestId,string PacketDigest,int PacketBytes);
internal sealed record ReviewerBridgeReply(string State,string RequestId,string PacketDigest,string RunId,
    int VerdictBytes=0,string? VerdictSHA256=null,bool HistoryCoverage=false);
internal static class ReviewerBridgeWire
{
    internal const int RequestBudget=256*1024*1024;
    internal const int VerdictBudget=4*1024*1024;
    internal static string Sha(byte[] value)=>Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
    internal static bool IsHex(string value,int length)=>value!=null&&value.Length==length&&
        value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

// One local versioned bridge connection, separate from the original GM paste
// route. A lost peer never retries this operation. The host retains any
// unresolved role exchange until exact settlement, independently of this client.
internal sealed class MortalAuditBridgeChannel(FileSystemManager files) : IMortalAuditRelayChannel
{
    private static readonly UTF8Encoding Utf8=new(false,true);
    private readonly CancellationTokenSource _lifetime=new();
    private bool _disposed;

    public async Task<MortalAuditRelayReply?> ExchangeAsync(MortalAuditRelayRequest request,CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,_lifetime.Token);
        var token=lifetime.Token;
        if(!OperatingSystem.IsLinux()||
            !ReviewerBridgeWire.IsHex(request.RequestId,32)||!ReviewerBridgeWire.IsHex(request.PacketDigest,64))return null;
        var packet=Utf8.GetBytes(request.PacketJson);
        if((long)packet.Length+Utf8.GetByteCount(request.Instructions)>ReviewerBridgeWire.RequestBudget)return null;
        IReadOnlyList<ReviewerHistoryDescriptor> descriptors;
        using(var parsed=JsonDocument.Parse(packet))
            descriptors=ReviewerHistoryWire.ReadDescriptors(parsed.RootElement);
        if(request.Instructions!=MortalTurnAuditRelayTransport.InstructionsFor(descriptors.Count!=0)||
            !descriptors.SequenceEqual(request.HistorySources.Select(source=>source.Descriptor)) ||
            request.HistorySources.Any(source=>source.Bytes.IsDefault || source.Bytes.Length!=source.Descriptor.SourceBytes))
            return null;
        var original=await GmSessionRunPersistence.ReadBeforeSendAsync(files.BasePath,token);
        if(original==null)return null;
        var owner=GmSessionRunRecordCodec.Decode(original);
        if(owner.Disposition!=GmSessionRunDisposition.Running||owner.Identity.Backend!=GmSessionRunBackend.LinuxSupervisor)return null;
        var status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",token);
        if(status==null)return null;
        using var observed=JsonDocument.Parse(status);
        if(!observed.RootElement.TryGetProperty("terminalRunId",out var run)||run.GetString()!=owner.Identity.RunId)return null;
        var endpoint=BridgeTransportConnector.DecodeStatus(observed.RootElement);
        // Scope is transitional Linux native FIFO, not a provider or direct Unix socket.
        if(endpoint.Kind!="linux-fifo-v1")return null;
        using var admission=CancellationTokenSource.CreateLinkedTokenSource(token);
        admission.CancelAfter(TimeSpan.FromSeconds(10));
        await using var peer=await BridgeTransportConnector.ConnectAsync(endpoint,admission.Token);
        var reader=new MainOperationReader(peer);
        await MainOperationReader.WriteAsync(peer,new {command="reviewerExchange",rootKey=files.BasePath,
            expectedMainIdentity=owner.Identity,reviewerExchange=new ReviewerBridgeBegin(request.RequestId,request.PacketDigest,packet.Length)},admission.Token);
        var grant=await reader.ReadAsync<ReviewerBridgeReply>(admission.Token);
        if(grant!=new ReviewerBridgeReply("grant",request.RequestId,request.PacketDigest,owner.Identity.RunId))return null;
        token.ThrowIfCancellationRequested();
        await peer.WriteAsync(packet,token);
        // Only the compact request is inline. Stream exact immutable source
        // bytes using bounded chunks in the declared order; the other end
        // independently authenticates length and digest before its header.
        foreach(var source in request.HistorySources)
        {
            var bytes=source.Bytes.AsMemory();
            for(var offset=0;offset<bytes.Length;)
            {
                token.ThrowIfCancellationRequested();
                var count=Math.Min(65536,bytes.Length-offset);
                await peer.WriteAsync(bytes.Slice(offset,count),token);
                offset+=count;
            }
        }
        await peer.FlushAsync(token);
        var reply=await reader.ReadAsync<ReviewerBridgeReply>(token);
        if(reply==null||reply.State!="reply"||reply.RequestId!=request.RequestId||reply.PacketDigest!=request.PacketDigest||
            reply.RunId!=owner.Identity.RunId||reply.HistoryCoverage!=(descriptors.Count!=0)||reply.VerdictBytes<=0||reply.VerdictBytes>ReviewerBridgeWire.VerdictBudget||
            !ReviewerBridgeWire.IsHex(reply.VerdictSHA256!,64))return null;
        var raw=await reader.ReadPayloadAsync(reply.VerdictBytes,ReviewerBridgeWire.VerdictBudget,token);
        if(ReviewerBridgeWire.Sha(raw)!=reply.VerdictSHA256)return null;
        var current=await GmSessionRunPersistence.ReadBeforeSendAsync(files.BasePath,token);
        if(current==null||!current.AsSpan().SequenceEqual(original))return null;
        token.ThrowIfCancellationRequested();
        return new(request.RequestId,request.PacketDigest,new MemoryStream(raw,writable:false),reply.HistoryCoverage);
    }

    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;_lifetime.Cancel();_lifetime.Dispose();
    }
}
