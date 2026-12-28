using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmReviewerLinkExchangeTests
{
    private static string Digest(byte[] data)=>Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static ReviewerLinkLaunch Open()
    {
        var identity=new GmSessionRunIdentity("/unused",Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"),
            1,GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture");
        var link=ReviewerLinkLaunch.Create(identity);
        File.WriteAllText(Path.Combine(link.Root,"reviewer-ready.json"),
            JsonSerializer.Serialize(new {Role="reviewer",RunId=identity.RunId,Generation=identity.GenerationId,LinkNonce=link.Nonce}));
        return link;
    }
    private static MortalAuditRelayRequest Request(ReviewerLinkLaunch link)
    {
        var packet=new MortalTurnAuditPacket("session",link.Identity.GenerationId,"game-request",42,1,
            new MortalTurnAuditDocument[] {new("1","original","old","{}"),new("2","candidate","new","{}"),new("3","narrative","story","Русский текст")});
        return new(Guid.NewGuid().ToString("N"),packet.Digest,packet.InputJson,MortalTurnAuditRelayTransport.Instructions);
    }
    private static MortalAuditRelayRequest PagedRequest(ReviewerLinkLaunch link, byte[] source)
    {
        var packet=JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion=2, session="session", generation=link.Identity.GenerationId, request="game-request",
            turn=42, attempt=1, documents=Array.Empty<object>(),
            historySources=new[] { new { section="readback.history", sourceFormat="canonical-history-v2",
                sourceSHA256=Digest(source), sourceBytes=(long)source.Length, recordCount=1, requiredOrdinal=0 } }
        });
        return new(Guid.NewGuid().ToString("N"),Digest(packet),Encoding.UTF8.GetString(packet),
            MortalTurnAuditRelayTransport.PagedInstructions);
    }

    [Fact]
    public async Task PagedRequestWithoutOriginalSourceTransferCannotPublishHeader()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var source="""{"schemaVersion":2,"entries":[{"turn":42,"sessionId":"session","requestId":"game-request"}]}"""u8.ToArray();
        var request=PagedRequest(link,source);var dir=ExchangeDir(link,request);
        // The compact catalog cannot become an inspectable review until the
        // original detached source has been fully streamed and authenticated.
        var failure=await Record.ExceptionAsync(()=>link.ExchangeAsync(request,()=>{},deadline.Token));
        Assert.False(File.Exists(Path.Combine(dir,"request.json")));
        Assert.IsType<InvalidDataException>(failure);
    }

    [Fact]
    public async Task PagedSourceStreamPublishesAfterExactBoundedCopyAndPreservesFollowingFrame()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var source=Encoding.UTF8.GetBytes("{\"schemaVersion\":2,\"entries\":[{\"turn\":42,\"sessionId\":\"session\",\"requestId\":\"game-request\",\"note\":\"" +
            new string('я',100000)+"\"}]}");
        var request=PagedRequest(link,source);var dir=ExchangeDir(link,request);
        using var input=new MemoryStream("{}\n"u8.ToArray().Concat(source).Concat("{\"after\":true}\n"u8.ToArray()).ToArray());
        var reader=new MainOperationReader(input);
        Assert.Equal(JsonValueKind.Object,(await reader.ReadAsync<JsonElement>(deadline.Token)).ValueKind);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyReceived=false;
        var task=link.ExchangeAsync(request,()=>{},deadline.Token,async(history,destination,token)=>
        {
            entered.TrySetResult();await release.Task.WaitAsync(token);
            return await reader.CopyPayloadAsync(history.SourceBytes,destination,token);
        },()=>bodyReceived=true);
        await entered.Task.WaitAsync(deadline.Token);
        Assert.False(File.Exists(Path.Combine(dir,"request.json")));
        Assert.False(File.Exists(Path.Combine(dir,"readback.history.json")));
        Assert.False(bodyReceived);
        release.TrySetResult();
        await WaitHeader(dir,deadline.Token);
        Assert.True(bodyReceived);
        Assert.Equal(source,await File.ReadAllBytesAsync(Path.Combine(dir,"readback.history.json"),deadline.Token));
        Assert.True((await reader.ReadAsync<JsonElement>(deadline.Token)).GetProperty("after").GetBoolean());
        Publish(link,request,"{}"u8.ToArray());
        Assert.Equal("{}"u8.ToArray(),await task);
    }

    [Fact]
    public async Task PagedSourceDigestMismatchNeverPublishesHeaderOrSource()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var source="""{"schemaVersion":2,"entries":[{"turn":42,"sessionId":"session","requestId":"game-request"}]}"""u8.ToArray();
        var request=PagedRequest(link,source);var dir=ExchangeDir(link,request);
        var changed=source.ToArray();changed[^1]=(byte)' ';
        await Assert.ThrowsAsync<InvalidDataException>(()=>link.ExchangeAsync(request,()=>{},deadline.Token,
            async(history,destination,token)=> { await destination.WriteAsync(changed,token);return Digest(changed); }));
        Assert.False(File.Exists(Path.Combine(dir,"request.json")));
        Assert.False(File.Exists(Path.Combine(dir,"readback.history.json")));
    }

    private static string ExchangeDir(ReviewerLinkLaunch link,MortalAuditRelayRequest request)=>Path.Combine(link.Root,"exchange-"+request.RequestId);
    private static async Task WaitHeader(string directory,CancellationToken token)
    {
        while(!File.Exists(Path.Combine(directory,"request.json")))await Task.Delay(20,token);
    }
    private static void Publish(ReviewerLinkLaunch link,MortalAuditRelayRequest request,byte[] raw,string? digest=null)
    {
        var dir=ExchangeDir(link,request);
        File.WriteAllBytes(Path.Combine(dir,"verdict.json"),raw);
        var tmp=Path.Combine(dir,"reply.partial");
        File.WriteAllText(tmp,JsonSerializer.Serialize(new {Role="reviewer",RequestId=request.RequestId,PacketDigest=request.PacketDigest,
            VerdictSHA256=digest??Digest(raw),RunId=link.Identity.RunId,Generation=link.Identity.GenerationId,LinkNonce=link.Nonce}));
        File.Move(tmp,Path.Combine(dir,"reply.json"));
    }

    [Fact]
    public async Task HeaderLastExchangeDeliversExactRawVerdictOnce()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request=Request(link);var dir=ExchangeDir(link,request);
        var task=link.ExchangeAsync(request,()=>{},deadline.Token);
        await WaitHeader(dir,deadline.Token);
        Assert.Equal(Encoding.UTF8.GetBytes(request.PacketJson),File.ReadAllBytes(Path.Combine(dir,"packet.json")));
        Assert.Equal(Encoding.UTF8.GetBytes(request.Instructions),File.ReadAllBytes(Path.Combine(dir,"instructions.txt")));
        using var header=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"request.json")));
        Assert.Equal(request.PacketDigest,header.RootElement.GetProperty("PacketDigest").GetString());
        Assert.Equal(link.Nonce,header.RootElement.GetProperty("LinkNonce").GetString());
        var verdict=Encoding.UTF8.GetBytes("{\"text\":\"Независимый вердикт\"}");
        Publish(link,request,verdict);
        Assert.Equal(verdict,await task);
        Assert.False(File.Exists(Path.Combine(dir,"cancel.json")));
        await Assert.ThrowsAsync<InvalidDataException>(()=>link.ExchangeAsync(request,()=>{},deadline.Token));
    }

    [Fact]
    public async Task ChangedVerdictNeverReturnsBytes()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var request=Request(link);var dir=ExchangeDir(link,request);
        var task=link.ExchangeAsync(request,()=>{},deadline.Token);
        await WaitHeader(dir,deadline.Token);
        Publish(link,request,"{}"u8.ToArray(),new string('0',64));
        await Assert.ThrowsAsync<InvalidDataException>(async()=>await task);
        Assert.True(File.Exists(Path.Combine(dir,"cancel.json")));
    }

    [Fact]
    public async Task CancellationRetainsUnsettledExchangeAndNeverPublishesSecondRequest()
    {
        if(!OperatingSystem.IsLinux())return;
        using var link=Open();using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancellation=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var request=Request(link);var dir=ExchangeDir(link,request);
        var task=link.ExchangeAsync(request,()=>{},cancellation.Token);
        await WaitHeader(dir,deadline.Token);cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await task);
        Assert.True(File.Exists(Path.Combine(dir,"cancel.json")));
        var next=Request(link);
        await Assert.ThrowsAsync<InvalidDataException>(()=>link.ExchangeAsync(next,()=>{},deadline.Token));
        Assert.False(Directory.Exists(ExchangeDir(link,next)));
        // A positive cancellation receipt is not a verdict. The next distinct
        // exchange may now be admitted; the original may never be replayed.
        File.WriteAllText(Path.Combine(dir,"settled.json"),JsonSerializer.Serialize(new {State="cancelled",RequestId=request.RequestId,
            RunId=link.Identity.RunId,Generation=link.Identity.GenerationId,LinkNonce=link.Nonce}));
        var nextTask=link.ExchangeAsync(next,()=>{},deadline.Token);
        await WaitHeader(ExchangeDir(link,next),deadline.Token);Publish(link,next,"{}"u8.ToArray());
        Assert.Equal("{}"u8.ToArray(),await nextTask);
    }
}
