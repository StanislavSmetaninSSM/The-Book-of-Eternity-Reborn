using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;

namespace BookOfEternityGMBridge;

internal sealed partial class ReviewerLinkLaunch
{
    // Transitional detached inline transport budgets, not save-file limits.
    internal const int RequestBudget=ReviewerBridgeWire.RequestBudget;
    internal const int VerdictBudget=ReviewerBridgeWire.VerdictBudget;
    private const int ReceiptBudget=4096;
    private static readonly UTF8Encoding StrictUtf8=new(false,true);
    private readonly SemaphoreSlim _exchangeGate=new(1,1);
    private sealed record Exchange(string Directory,string RequestId,string Digest);
    private Exchange? _unsettled;

    private static string Sha(byte[] data)=>Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private void RequireLinkDirectory(string directory)
    {
        if(_disposed || (File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0 ||
            (File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("Original reviewer link directory changed.");
    }
    private static bool Exact(JsonElement root,string property,string value)=>
        root.TryGetProperty(property,out var field)&&field.ValueKind==JsonValueKind.String&&field.GetString()==value;

    internal async Task<byte[]> ExchangeAsync(MortalAuditRelayRequest request,Action requireOriginal,CancellationToken token,
        Func<ReviewerHistoryDescriptor,Stream,CancellationToken,Task<string>>? transferHistory=null,
        Action? bodyReceived=null)
    {
        await _exchangeGate.WaitAsync(token);
        Exchange? exchange=null;
        var published=false;
        try
        {
            requireOriginal();token.ThrowIfCancellationRequested();
            if(!IsReady(token))throw new InvalidDataException("Original reviewer capability is unavailable.");
            if(_unsettled is { } outstanding)
            {
                // A missing receipt is not proof of cancellation. A lost peer
                // cannot make a new role exchange by resending an old command.
                if(!await IsPositivelyRetiredAsync(outstanding,token))
                    throw new InvalidDataException("Original reviewer exchange remains unsettled.");
                _unsettled=null;
            }
            if(!IsId(request.RequestId)||request.PacketDigest.Length!=64||
                !request.PacketDigest.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f'))
                throw new InvalidDataException("Invalid original reviewer request.");
            var packet=StrictUtf8.GetBytes(request.PacketJson);var instructions=StrictUtf8.GetBytes(request.Instructions);
            if((long)packet.Length+instructions.Length>RequestBudget || Sha(packet)!=request.PacketDigest)
                throw new InvalidDataException("Reviewer packet exceeds its inline budget or digest differs.");
            IReadOnlyList<ReviewerHistoryDescriptor> histories;
            using(var parsed=JsonDocument.Parse(packet))
            {
                if(parsed.RootElement.ValueKind!=JsonValueKind.Object ||
                    !Exact(parsed.RootElement,"generation",Identity.GenerationId))
                    throw new InvalidDataException("Reviewer packet belongs to another generation.");
                histories=ReviewerHistoryWire.ReadDescriptors(parsed.RootElement);
            }
            if(request.Instructions!=MortalTurnAuditRelayTransport.InstructionsFor(histories.Count!=0))
                throw new InvalidDataException("Reviewer instructions differ from the original packet protocol.");
            if(histories.Count!=0 && transferHistory==null)
                throw new InvalidDataException("Original reviewer history source transfer is missing.");
            var directory=Path.Combine(Root,"exchange-"+request.RequestId);
            if(Directory.Exists(directory)||File.Exists(directory))throw new InvalidDataException("Original reviewer exchange already exists.");
            requireOriginal();token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            exchange=new(directory,request.RequestId,request.PacketDigest);
            void RequireCurrent(){requireOriginal();RequireLinkDirectory(directory);token.ThrowIfCancellationRequested();}
            RequireCurrent();
            await PublishOnceAsync(directory,"packet.json",packet,RequireCurrent,token);
            await PublishOnceAsync(directory,"instructions.txt",instructions,RequireCurrent,token);
            foreach(var history in histories)
                await PublishHistoryOnceAsync(directory,history,transferHistory!,RequireCurrent,token);
            // The peer watcher must start only after every framed source
            // byte arrived, never while that reader is still copying data.
            bodyReceived?.Invoke();
            var header=JsonSerializer.SerializeToUtf8Bytes(new {RequestId=request.RequestId,PacketDigest=request.PacketDigest,
                RunId=Identity.RunId,Generation=Identity.GenerationId,LinkNonce=Nonce,InstructionsSHA256=Sha(instructions),
                RequestBytes=RequestBudget,VerdictBytes=VerdictBudget});
            // Once header publication is attempted, never replay it.
            _unsettled=exchange;published=true;
            await PublishOnceAsync(directory,"request.json",header,RequireCurrent,token);
            while(true)
            {
                RequireCurrent();
                if(File.Exists(Path.Combine(Root,"reviewer-closed.json")))
                    throw new InvalidDataException("Original reviewer role closed.");
                if(File.Exists(Path.Combine(directory,"settled.json")))
                {
                    if(await IsPositivelyRetiredAsync(exchange,token))_unsettled=null;
                    throw new InvalidDataException("Original reviewer did not provide a verdict.");
                }
                if(File.Exists(Path.Combine(directory,"reply.json")))
                {
                    var raw=await ReadReplyAsync(exchange,token);
                    RequireCurrent();
                    if(!IsReady(token)||File.Exists(Path.Combine(directory,"settled.json")))
                        throw new InvalidDataException("Original reviewer settlement changed.");
                    RequireCurrent();_unsettled=null;
                    return raw;
                }
                await Task.Delay(TimeSpan.FromSeconds(1),token);
            }
        }
        finally
        {
            try
            {
                if(published && exchange!=null && ReferenceEquals(_unsettled,exchange))
                {
                    // The cancellation marker is a distinct one-use local
                    // control, never a replay of the original request.
                    // Do not borrow a revoked caller's cancellation token.
                    // The link stays blocked until a positive role receipt.
                    var path=Path.Combine(exchange.Directory,"cancel.json");
                    if(!File.Exists(path))
                    {
                        using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await PublishOnceAsync(exchange.Directory,"cancel.json","{}"u8.ToArray(),
                            ()=>RequireLinkDirectory(exchange.Directory),cleanup.Token);
                    }
                }
            }
            finally {_exchangeGate.Release();}
        }
    }

    private async Task<bool> IsPositivelyRetiredAsync(Exchange exchange,CancellationToken token)
    {
        var d=exchange.Directory;
        if(File.Exists(Path.Combine(d,"settled.json")))
        {
            using var receipt=JsonDocument.Parse(await ReadBoundedAsync(d,"settled.json",ReceiptBudget,token));
            var root=receipt.RootElement;
            return root.ValueKind==JsonValueKind.Object&&root.EnumerateObject().Count()==5&&
                (Exact(root,"State","cancelled")||Exact(root,"State","refused"))&&
                Exact(root,"RequestId",exchange.RequestId)&&OwnerMatches(root);
        }
        // A verified reply may already have won before cancellation. It can
        // retire this role exchange, but it is never returned to a later caller.
        if(!File.Exists(Path.Combine(d,"reply.json")))return false;
        _=await ReadReplyAsync(exchange,token);return true;
    }
    private bool OwnerMatches(JsonElement root)=>Exact(root,"RunId",Identity.RunId)&&
        Exact(root,"Generation",Identity.GenerationId)&&Exact(root,"LinkNonce",Nonce);

    private async Task<byte[]> ReadReplyAsync(Exchange exchange,CancellationToken token)
    {
        using var receipt=JsonDocument.Parse(await ReadBoundedAsync(exchange.Directory,"reply.json",ReceiptBudget,token));
        var root=receipt.RootElement;
        if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Count()!=7||
            !Exact(root,"Role","reviewer")||!Exact(root,"RequestId",exchange.RequestId)||
            !Exact(root,"PacketDigest",exchange.Digest)||!OwnerMatches(root))
            throw new InvalidDataException("Reviewer reply belongs to another exchange.");
        var raw=await ReadBoundedAsync(exchange.Directory,"verdict.json",VerdictBudget,token);
        if(raw.Length==0||!Exact(root,"VerdictSHA256",Sha(raw)))throw new InvalidDataException("Reviewer verdict digest differs.");
        return raw;
    }

    private async Task<byte[]> ReadBoundedAsync(string directory,string name,int maximum,CancellationToken token)
    {
        var path=Path.Combine(directory,name);
        void Validate()
        {
            RequireLinkDirectory(directory);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException("Original reviewer reply is not an ordinary file.");
        }
        await using var stream=await new OrdinaryContentionWait().OpenFileAsync(
            ()=>new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.Asynchronous),
            validateBeforeOpen:Validate,token:token);
        if(stream.Length>maximum)throw new InvalidDataException("Reviewer role file exceeds its inline budget.");
        var result=new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(result,token);
        var extra=new byte[1];
        if(await stream.ReadAsync(extra,token)!=0)throw new InvalidDataException("Reviewer role file changed during read.");
        Validate();return result;
    }

    private static async Task PublishHistoryOnceAsync(string directory,ReviewerHistoryDescriptor history,
        Func<ReviewerHistoryDescriptor,Stream,CancellationToken,Task<string>> transfer,Action validate,CancellationToken token)
    {
        var temporary=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".history-partial");
        try
        {
            await using(var stream=await new OrdinaryContentionWait().OpenFileAsync(
                ()=>new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous),
                validateBeforeOpen:validate,token:token))
            {
                var digest=await transfer(history,stream,token);
                if(stream.Length!=history.SourceBytes||digest!=history.SourceSHA256)
                    throw new InvalidDataException("Original streamed reviewer history digest or length differs.");
                await stream.FlushAsync(token);
            }
            validate();token.ThrowIfCancellationRequested();
            File.Move(temporary,Path.Combine(directory,history.FileName),overwrite:false);
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }

    private static async Task PublishOnceAsync(string directory,string name,byte[] data,Action validate,CancellationToken token)
    {
        var temporary=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".partial");
        try
        {
            await using(var stream=await new OrdinaryContentionWait().OpenFileAsync(
                ()=>new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.Asynchronous),
                validateBeforeOpen:validate,token:token))
            {
                await stream.WriteAsync(data,token);await stream.FlushAsync(token);
            }
            validate();token.ThrowIfCancellationRequested();
            File.Move(temporary,Path.Combine(directory,name),overwrite:false);
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
}
