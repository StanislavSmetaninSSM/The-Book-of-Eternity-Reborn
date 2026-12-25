using System.Text.Json;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmReviewerLinkLaunchTests
{
    private static GmSessionRunIdentity Identity()=>new("/unused",Guid.NewGuid().ToString("N"),
        Guid.NewGuid().ToString("N"),1,GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture");
    [Fact]
    public void FreshLinkBindsExactLaunchAndRetainsExistingEnvironment()
    {
        if(!OperatingSystem.IsLinux())return;
        var identity=Identity();
        using var first=ReviewerLinkLaunch.Create(identity);
        using var second=ReviewerLinkLaunch.Create(Identity());
        Assert.NotEqual(first.Root,second.Root);
        Assert.Empty(Directory.EnumerateFileSystemEntries(first.Root));
        Assert.Equal(UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute,File.GetUnixFileMode(first.Root));
        var config=new ProductionMainConfiguration("unused","unused","unused","/tmp",new(80,25))
            {ChildEnvironment=new Dictionary<string,string?>{{"EXISTING","retained"}}};
        var env=first.Bind(config).ChildEnvironment!;
        Assert.Equal("retained",env["EXISTING"]);
        Assert.Equal(first.Root,env["BOE_REVIEWER_LINK_ROOT"]);
        Assert.Equal(identity.RunId,env["BOE_REVIEWER_LINK_RUN"]);
        Assert.Equal(identity.GenerationId,env["BOE_REVIEWER_LINK_GENERATION"]);
        Assert.Equal(first.Nonce,env["BOE_REVIEWER_LINK_NONCE"]);
        Assert.NotEqual(first.Nonce,second.Nonce);
    }

    [Fact]
    public void ReadyReceiptMustMatchOriginalExactRoleOwnerAndNonce()
    {
        if(!OperatingSystem.IsLinux())return;
        var identity=Identity();
        using var link=ReviewerLinkLaunch.Create(identity);
        var receipt=Path.Combine(link.Root,"reviewer-ready.json");
        Assert.False(link.IsReady());
        void Write(string role,string run,string generation,string nonce)=>File.WriteAllText(receipt,
            JsonSerializer.Serialize(new {Role=role,RunId=run,Generation=generation,LinkNonce=nonce}));
        Write("gm",identity.RunId,identity.GenerationId,link.Nonce);Assert.False(link.IsReady());
        Write("reviewer",Identity().RunId,identity.GenerationId,link.Nonce);Assert.False(link.IsReady());
        Write("reviewer",identity.RunId,Identity().GenerationId,link.Nonce);Assert.False(link.IsReady());
        Write("reviewer",identity.RunId,identity.GenerationId,Identity().RunId);Assert.False(link.IsReady());
        Write("reviewer",identity.RunId,identity.GenerationId,link.Nonce);Assert.True(link.IsReady());
        File.WriteAllText(Path.Combine(link.Root,"reviewer-closed.json"),"{}");
        Assert.False(link.IsReady());
    }
}
