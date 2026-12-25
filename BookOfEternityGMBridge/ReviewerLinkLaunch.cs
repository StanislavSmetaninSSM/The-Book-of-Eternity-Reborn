using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityGMBridge;

// Per-original local role transport. A receipt is DATA, not Main authority;
// the host must separately retain the actual owner, terminal and input lifetime.
internal sealed partial class ReviewerLinkLaunch : IDisposable
{
    internal GmSessionRunIdentity Identity { get; }
    internal string Root { get; }
    internal string Nonce { get; }=Guid.NewGuid().ToString("N");
    private bool _disposed;
    private ReviewerLinkLaunch(GmSessionRunIdentity identity,string root)
    { Identity=identity; Root=root; }

    internal static ReviewerLinkLaunch Create(GmSessionRunIdentity identity)
    {
        if(!OperatingSystem.IsLinux())throw new PlatformNotSupportedException();
        if(identity.Backend!=GmSessionRunBackend.LinuxSupervisor ||
            !IsId(identity.RunId) || !IsId(identity.GenerationId))
            throw new InvalidDataException("Invalid original reviewer launch identity.");
        return new(identity,Directory.CreateTempSubdirectory("boe-review-").FullName);
    }
    private static bool IsId(string value)=>value.Length==32 &&
        value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal ProductionMainConfiguration Bind(ProductionMainConfiguration configuration)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        var env=configuration.ChildEnvironment==null?new Dictionary<string,string?>():
            new Dictionary<string,string?>(configuration.ChildEnvironment);
        env.Add("BOE_REVIEWER_LINK_ROOT",Root);
        env.Add("BOE_REVIEWER_LINK_RUN",Identity.RunId);
        env.Add("BOE_REVIEWER_LINK_GENERATION",Identity.GenerationId);
        env.Add("BOE_REVIEWER_LINK_NONCE",Nonce);
        return configuration with {ChildEnvironment=env};
    }

    internal bool IsReady(CancellationToken token=default)
    {
        if(_disposed || File.Exists(Path.Combine(Root,"reviewer-closed.json")))return false;
        var path=Path.Combine(Root,"reviewer-ready.json");
        if(!File.Exists(path))return false;
        try
        {
            void RequireOriginal()
            {
                if(_disposed || (File.GetAttributes(Root)&FileAttributes.ReparsePoint)!=0 ||
                    (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException("Reviewer capability path changed.");
            }
            using var stream=new OrdinaryContentionWait().OpenFile(
                ()=>new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read),
                RequireOriginal,token);
            const int maximum=4096;
            if(stream.Length>maximum)return false;
            var bytes=new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            if(stream.ReadByte()!=-1)return false;
            using var document=JsonDocument.Parse(bytes);
            var root=document.RootElement;
            if(root.ValueKind!=JsonValueKind.Object || root.EnumerateObject().Count()!=4 ||
                !Exact("Role","reviewer") || !Exact("RunId",Identity.RunId) ||
                !Exact("Generation",Identity.GenerationId) || !Exact("LinkNonce",Nonce))return false;
            RequireOriginal();
            token.ThrowIfCancellationRequested();
            return !File.Exists(Path.Combine(Root,"reviewer-closed.json"));
            bool Exact(string name,string value)=>root.TryGetProperty(name,out var property) &&
                property.ValueKind==JsonValueKind.String && property.GetString()==value;
        }
        catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {return false;}
    }

    // Call only after actual native scope retirement (or no child was created).
    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;
        Directory.Delete(Root,recursive:true);
    }
}
