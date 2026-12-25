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
