using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Services;
using Xunit;
namespace BookOfEternityClient.Tests;

public sealed class MortalTurnAuditRelayTransportTests
{
    private static MortalTurnAuditPacket Packet() => new("session", "generation", "request", 42, 1,
        [new("before", "original", "world/map", "{}"), new("after", "candidate", "world/map", "{}"),
         new("story", "narrative", "output/story", "Someone dreams of a new crossing.")]);
    private static MortalTurnAuditRelayTransport Transport(Channel channel, TimeSpan? timeout=null,
        int maxRequestBytes=16_384,int maxResponseBytes=16_384) => new(channel,timeout??TimeSpan.FromSeconds(5),maxRequestBytes,maxResponseBytes);
    private static string Verdict(MortalTurnAuditPacket packet)=>JsonSerializer.Serialize(new {schemaVersion=1,packetDigest=packet.Digest,verdict="pass",reviewedDocuments=packet.Documents.Select(d=>d.Id).Concat(packet.HistorySources.Select(s=>s.Descriptor.Section)),findings=Array.Empty<object>()});
    private static MortalAuditRelayReply Reply(MortalAuditRelayRequest r,string text)=>new(r.RequestId,r.PacketDigest,new MemoryStream(Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData("unavailable")][InlineData("transport-loss")][InlineData("foreign-request")][InlineData("foreign-digest")]
    public async Task UnavailableOrForeignReplyNeverResends(string mode)
    {
        var p=Packet();var channel=new Channel((r,_)=>mode switch
        {
            "unavailable"=>Task.FromResult<MortalAuditRelayReply?>(null),
            "transport-loss"=>Task.FromException<MortalAuditRelayReply?>(new IOException("Original reply lost")),
            "foreign-request"=>Task.FromResult<MortalAuditRelayReply?>(Reply(r,Verdict(p)) with{RequestId=Guid.NewGuid().ToString("N")}),
            _=>Task.FromResult<MortalAuditRelayReply?>(Reply(r,Verdict(p)) with{PacketDigest=new string('0',64)})
        });
        using var transport=Transport(channel);var result=await transport.ReviewAsync(p,CancellationToken.None);
        Assert.Equal(1,channel.Sends);Assert.Equal(MortalAuditTransportStatus.Unavailable,result.Status);Assert.Null(result.Verdict);
        Assert.Equal(Assert.Single(channel.RequestIds),result.ClientRequestId);
    }
    [Fact]
    public async Task TimeoutCancelsOneAttempt()
    {
        var channel=new Channel(async (_,token)=>{await Task.Delay(Timeout.InfiniteTimeSpan,token);throw new InvalidOperationException();});
        using var transport=Transport(channel,TimeSpan.FromMilliseconds(300));var result=await transport.ReviewAsync(Packet(),CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(1,channel.Sends);Assert.Equal(MortalAuditTransportStatus.TimedOut,result.Status);Assert.Null(result.Verdict);
    }
    [Fact]
    public async Task AlreadyCancelledNeverSends()
    {
        var channel=new Channel((_,_)=>throw new InvalidOperationException());using var transport=Transport(channel);
        var result=await transport.ReviewAsync(Packet(),new CancellationToken(true));Assert.Equal(0,channel.Sends);Assert.Equal(MortalAuditTransportStatus.Cancelled,result.Status);Assert.Null(result.Verdict);
    }
    [Theory]
    [InlineData(true)][InlineData(false)]
    public async Task InlineRequestAndReplyCapsNeverTruncateOrRetry(bool seekable)
    {
        var body=Encoding.UTF8.GetBytes(new string('x',4500));
        var channel=new Channel((r,_)=>Task.FromResult<MortalAuditRelayReply?>(new(r.RequestId,r.PacketDigest,seekable?new MemoryStream(body):new NonSeekableBody(body))));
        using(var t=Transport(channel,maxRequestBytes:32)){var result=await t.ReviewAsync(Packet(),CancellationToken.None);Assert.Equal(MortalAuditTransportStatus.InputTooLarge,result.Status);Assert.Equal(0,channel.Sends);}
        using(var t=Transport(channel,maxResponseBytes:1000)){var result=await t.ReviewAsync(Packet(),CancellationToken.None);Assert.Equal(MortalAuditTransportStatus.Unavailable,result.Status);Assert.Null(result.Verdict);Assert.Equal(1,channel.Sends);}
    }
    [Fact]
    public async Task TimeoutWhileReadingReplyNeverResends()
    {
        var body=new NonSeekableBody([],stall:true);var channel=new Channel((r,_)=>Task.FromResult<MortalAuditRelayReply?>(new(r.RequestId,r.PacketDigest,body)));
        using var t=Transport(channel,TimeSpan.FromMilliseconds(300));var result=await t.ReviewAsync(Packet(),CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(1,channel.Sends);Assert.Equal(1,body.ReadCalls);Assert.Equal(MortalAuditTransportStatus.TimedOut,result.Status);Assert.Null(result.Verdict);
    }
    [Fact]
    public async Task BoundRawVerdictUsesSeparateRoleAndExactPacket()
    {
        var packet=Packet();var channel=new Channel((r,_)=>{Assert.Equal("reviewer",r.Role);Assert.Equal(packet.InputJson,r.PacketJson);Assert.Equal(packet.Digest,r.PacketDigest);Assert.DoesNotContain(packet.Documents.Single(d=>d.Id=="story").Text,r.Instructions);return Task.FromResult<MortalAuditRelayReply?>(Reply(r,Verdict(packet)));});
        using(var t=Transport(channel)) {var a=await t.ReviewAsync(packet,CancellationToken.None);var b=await t.ReviewAsync(packet,CancellationToken.None);Assert.True(a.Verdict!.IsConsistent);Assert.True(b.Verdict!.IsConsistent);Assert.NotEqual(a.ClientRequestId,b.ClientRequestId);Assert.Equal(2,channel.Sends);}
        Assert.Equal(1,channel.Disposals);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task PagedVerdictRequiresOriginalRoleCoverage(bool covered)
    {
        var raw = Encoding.UTF8.GetBytes("""{"schemaVersion":2,"entries":[{"turn":42}]}""");
        var p = new MortalTurnAuditPacket("s","g","r",42,1,Packet().Documents,
            [new(new("readback.history",ReviewerBridgeWire.Sha(raw),raw.Length,1,0),raw.ToImmutableArray())]);
        var channel = new Channel((r,_) =>
        {
            Assert.Equal(p.HistorySources, r.HistorySources);
            Assert.Equal(MortalTurnAuditRelayTransport.PagedInstructions,r.Instructions);
            Assert.Contains("fragment.text", r.Instructions, StringComparison.Ordinal);
            Assert.Contains("all fragments", r.Instructions, StringComparison.Ordinal);
            Assert.Contains("offset", r.Instructions, StringComparison.Ordinal);
            return Task.FromResult<MortalAuditRelayReply?>(Reply(r,Verdict(p)) with {HistoryCoverage=covered});
        });
        using var transport=Transport(channel);
        var result=await transport.ReviewAsync(p,CancellationToken.None);
        Assert.Equal(1,channel.Sends);
        Assert.Equal(covered?MortalAuditTransportStatus.Received:MortalAuditTransportStatus.Unavailable,result.Status);
        Assert.Equal(covered,result.Verdict?.IsConsistent==true);
    }
    [Fact]
    public async Task ProviderEnvelopeIsNotARawVerdict()
    {
        var p=Packet();var channel=new Channel((r,_)=>Task.FromResult<MortalAuditRelayReply?>(Reply(r,"{\"object\":\"response\",\"status\":\"completed\",\"output\":[]}")));
        using var t=Transport(channel);var result=await t.ReviewAsync(p,CancellationToken.None);Assert.Equal(MortalAuditTransportStatus.Received,result.Status);Assert.Equal(MortalTurnAuditVerdict.Invalid,result.Verdict!.Verdict);Assert.Empty(result.Verdict.Findings);
    }
    private sealed class NonSeekableBody(byte[] bytes,bool stall=false):MemoryStream(bytes)
    {public override bool CanSeek=>false;internal int ReadCalls{get;private set;}public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default){ReadCalls++;if(stall)await Task.Delay(Timeout.InfiniteTimeSpan,token);return await base.ReadAsync(buffer,token);}}
    private sealed class Channel(Func<MortalAuditRelayRequest,CancellationToken,Task<MortalAuditRelayReply?>> send):IMortalAuditRelayChannel
    {internal int Sends{get;private set;}internal int Disposals{get;private set;}internal List<string> RequestIds{get;}=[];public Task<MortalAuditRelayReply?> ExchangeAsync(MortalAuditRelayRequest r,CancellationToken token){Sends++;RequestIds.Add(r.RequestId);return send(r,token);}public void Dispose()=>Disposals++;}
}
