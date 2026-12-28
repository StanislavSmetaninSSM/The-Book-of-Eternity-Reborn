using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BookOfEternityClient.Services.GmRuntime;

internal enum MainOperationState { PreparedGrant, Active, Closing, ClosedObserved, Unresolved, RevokedBeforeActivation = 5 }
internal enum MainOperationOutcome { Completed, Failed, Cancelled, Committed, RolledBack, Uncertain, NotLoaded }
internal sealed record MainOperationClose(string PinId,string CloseId,string OperationId,GmSessionRunIdentity Identity,
    [property:JsonRequired] MainOperationOutcome Outcome,[property:JsonRequired] bool ClosingFailed);
internal sealed record MainOperationReply(bool Ok,MainOperationState? State=null,string? PinId=null,string? CloseId=null,
    string? OperationId=null,GmSessionRunIdentity? Identity=null,string? Error=null);
internal sealed class MainOperationFrame
{
    public string? Command {get;set;}
    public MainOperationClose? Close {get;set;}
    public string? PinId {get;set;}
    public string? CloseId {get;set;}
    public string? OperationId {get;set;}
    public GmSessionRunIdentity? Identity {get;set;}
}
// One reader per original connection. No buffering beyond a complete bounded frame,
// strict UTF8, no ReadLineAsync/StreamReader replacement that can discard a second frame.
internal sealed class MainOperationReader(Stream stream)
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private readonly byte[] _buffer=new byte[4096];
    private int _position,_length;
    internal int LastFrameBytes {get;private set;}
    internal async Task<T?> ReadAsync<T>(CancellationToken token,int maximum=65536)
    {
        using var bytes=new MemoryStream();
        while(true) {
            if(_position==_length) {
                _length=await stream.ReadAsync(_buffer,token);_position=0;
                if(_length==0){if(bytes.Length==0)return default;throw new IOException("Incomplete operation frame.");}
            }
            var newline=Array.IndexOf(_buffer,(byte)10,_position,_length-_position);
            var end=newline<0?_length:newline;
            var count=end-_position;
            if(bytes.Length+count>maximum)throw new InvalidDataException("Operation frame exceeds bound.");
            bytes.Write(_buffer,_position,count);_position=end;
            if(newline>=0){_position++;break;}
        }
        LastFrameBytes=checked((int)bytes.Length);
        var text=new UTF8Encoding(false,true).GetString(bytes.ToArray());
        return JsonSerializer.Deserialize<T>(text,Json)??throw new InvalidDataException("Empty operation frame.");
    }
    // A bounded raw payload immediately follows the preceding JSON envelope.
    // Keep already buffered bytes; a new reader would silently lose them.
    internal async Task<byte[]> ReadPayloadAsync(int count,int maximum,CancellationToken token)
    {
        if(count<=0||count>maximum)throw new InvalidDataException("Raw operation payload exceeds bound.");
        var result=new byte[count];
        var copied=Math.Min(count,_length-_position);
        if(copied!=0){_buffer.AsSpan(_position,copied).CopyTo(result);_position+=copied;}
        while(copied<count)
        {
            var read=await stream.ReadAsync(result.AsMemory(copied),token);
            if(read==0)throw new IOException("Incomplete raw operation payload.");
            copied+=read;
        }
        token.ThrowIfCancellationRequested();return result;
    }

    // Detached source transfer has a bounded buffer, not a bound on the
    // complete source size. Preserve already buffered bytes and leave the
    // next operation frame intact. Return the digest of bytes actually sent
    // to this exact original destination.
    internal async Task<string> CopyPayloadAsync(long count, Stream destination, CancellationToken token)
    {
        if (count <= 0) throw new InvalidDataException("Invalid detached raw payload length.");
        ArgumentNullException.ThrowIfNull(destination);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var remaining = count;
        async Task ForwardAsync(ReadOnlyMemory<byte> value)
        {
            token.ThrowIfCancellationRequested();
            await destination.WriteAsync(value, token);
            digest.AppendData(value.Span);
            remaining -= value.Length;
        }
        var buffered = (int)Math.Min(remaining, _length - _position);
        if (buffered != 0)
        {
            await ForwardAsync(_buffer.AsMemory(_position, buffered));
            _position += buffered;
        }
        var scratch = new byte[65536];
        while (remaining != 0)
        {
            var read = await stream.ReadAsync(scratch.AsMemory(0, (int)Math.Min(remaining, scratch.Length)), token);
            if (read == 0) throw new IOException("Incomplete detached raw operation payload.");
            await ForwardAsync(scratch.AsMemory(0, read));
        }
        token.ThrowIfCancellationRequested();
        return Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
    }

    // Fixed informational frame, emitted only from a positively observed
    // pre-send busy callback. It is not Ready and carries no authority or ID.
    internal static Func<Task> CreatePreAdmissionWaitPulse(Stream output)
    {
        var lastWait=0L;
        return () =>
        {
            var now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(lastWait!=0 && System.Diagnostics.Stopwatch.GetElapsedTime(lastWait,now)<TimeSpan.FromSeconds(1))
                return Task.CompletedTask;
            lastWait=now;
            return WriteAsync(output,new { state="pre-admission-wait", sequence=0 },CancellationToken.None);
        };
    }

    // Post-Active, before usable Ready; informational only. Negotiated
    // separately so a legacy caller's original quiet-timeout still works.
    internal static Func<Task> CreateCurrentGenerationWaitPulse(Stream output)
    {
        long last=0;
        return async ()=>{
            var now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(last!=0 && System.Diagnostics.Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return;
            last=now;
            // A non-draining peer is not a busy game file. Bound just this
            // progress transport write so it cannot strand the original pin.
            using var transport=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await WriteAsync(output,new { state="current-generation-wait",sequence=0 },transport.Token);
        };
    }

    // A single negotiated helper command, not background keepalive: only an
    // observed exact constructor-sharing wait can invoke this callback.
    internal static Func<Task> CreateCommandSharingWaitPulse(Stream output,long sequence,string action)
    {
        long last=0;
        return async ()=>{
            var now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(last!=0 && System.Diagnostics.Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return;
            last=now;
            using var transport=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await WriteAsync(output,new {state="command-sharing-wait",sequence,action},transport.Token);
        };
    }

    // A progress frame renews only the quiet interval for this original
    // peer. It is neither a grant nor a publication/stop receipt.
    internal static Func<Task> CreateBridgeWaitPulse(Stream output,string operationId,CancellationToken peerToken,string? phase=null)
    {
        long last=0;
        return async () =>
        {
            var now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(last!=0 && System.Diagnostics.Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return;
            last=now;
            using var write=CancellationTokenSource.CreateLinkedTokenSource(peerToken);
            write.CancelAfter(TimeSpan.FromSeconds(3));
            if(phase==null)await WriteAsync(output,new { state="bridge-contention-wait", operationId },write.Token);
            else await WriteAsync(output,new { state="bridge-contention-wait", operationId, phase },write.Token);
        };
    }

    internal async Task<JsonElement?> ReadOriginalWithWaitAsync(string operationId,TimeSpan quietBudget,CancellationToken token,int maximum=65536,string? phase=null)
    {
        while(true)
        {
            using var quiet=CancellationTokenSource.CreateLinkedTokenSource(token);
            quiet.CancelAfter(quietBudget);
            var reply=await ReadAsync<JsonElement?>(quiet.Token,maximum);
            if(reply is not { ValueKind: JsonValueKind.Object } value ||
                !value.TryGetProperty("state",out var state) ||
                state.ValueKind!=JsonValueKind.String || state.GetString()!="bridge-contention-wait")
                return reply;
            if(value.EnumerateObject().Count()!=(phase==null?2:3) ||
                !value.TryGetProperty("operationId",out var id) || id.ValueKind!=JsonValueKind.String ||
                id.GetString()!=operationId ||
                (phase!=null && (!value.TryGetProperty("phase",out var phaseField) ||
                    phaseField.ValueKind!=JsonValueKind.String || phaseField.GetString()!=phase)))
                throw new InvalidDataException("Original wait progress identity or phase is invalid.");
        }
    }

    internal static async Task WriteAsync<T>(Stream stream,T value,CancellationToken token,int maximum=65536)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Json);
        if(bytes.Length>maximum)throw new InvalidDataException("Operation frame exceeds bound.");
        await stream.WriteAsync(bytes,token);await stream.WriteAsync(new byte[]{10},token);await stream.FlushAsync(token);
    }
}
