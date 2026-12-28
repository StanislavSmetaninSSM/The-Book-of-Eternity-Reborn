using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Request-local scheduling DATA only. No Main pin, lease, cached state,
    // or authority crosses this backoff. Only explicitly marked HTTP reads
    // enter this scope; daemon/worker/direct and effectful browser paths keep
    // their separate original refusal and handoff contracts.
    private readonly AsyncLocal<BrowserReadAdmissionWait?> _browserReadAdmissionWait=new();

    internal sealed class BrowserReadWaitRetiredException() :
        InvalidOperationException("The original browser read wait was replaced.");

    private sealed class BrowserReadAdmissionWait(FileSystemManager files,
        BrowserReadAdmissionWait? previous,CancellationToken cancellation) : IDisposable
    {
        private readonly OrdinaryContentionWait backoff=new();
        private string? action;
        internal string? Generation {get;private set;}
        internal bool Active {get;private set;}=true;
        internal CancellationToken Cancellation {get;}=cancellation;

        internal async Task WaitAsync(BrowserOriginalPhaseRefusal refusal,CancellationToken token,bool closedPreEffectAdmission=false)
        {
            if(!Active || !ReferenceEquals(refusal.Files,files) || (refusal.Cut!=BrowserPhaseCut.InitialAdmission &&
                 !(closedPreEffectAdmission && refusal.Cut==BrowserPhaseCut.BeforeRecovery)) ||
                refusal.Phase is not ("preparing" or "terminalProcessing"))
                throw refusal;
            if(Generation!=null && (Generation!=refusal.Generation || action!=refusal.ActionId))
                throw new BrowserReadWaitRetiredException();
            Generation=refusal.Generation;
            action=refusal.ActionId;
            if(files._hooks?.BrowserReadPhaseWaitAsync is { } observe)
                await observe(token);
            await backoff.WaitAsync(token);
        }

        internal void RequireActive()
        {
            if(!Active)throw new BrowserReadWaitRetiredException();
            Cancellation.ThrowIfCancellationRequested();
        }

        internal void RequireGeneration(string? observed)
        {
            if(Active && Generation!=null && Generation!=observed)
                throw new BrowserReadWaitRetiredException();
        }

        public void Dispose()
        {
            if(!Active)return;
            Active=false;
            if(ReferenceEquals(files._browserReadAdmissionWait.Value,this))
                files._browserReadAdmissionWait.Value=previous;
        }
    }

    internal IDisposable BeginBrowserReadAdmissionWait(CancellationToken cancellation)
    {
        var scope=new BrowserReadAdmissionWait(this,_browserReadAdmissionWait.Value,cancellation);
        _browserReadAdmissionWait.Value=scope;
        return scope;
    }

    private BrowserReadAdmissionWait? CurrentBrowserReadAdmissionWait =>
        _browserReadAdmissionWait.Value is {Active:true} scope ? scope:null;

    // Only an independent endpoint root may relinquish an already-admitted
    // participant and schedule a new pre-body admission. Nested consumers
    // may never drop or re-admit their caller's owner.
    internal bool CanDeferBrowserReadRoot()
    {
        if(CurrentBrowserReadAdmissionWait==null || HasAmbientCanonicalLease() ||
            GmSessionRunCoordinator.Current?.Owner.RootIdentity==CanonicalRootAuthorityIdentity)
            return false;
        for(var entry=MainAdmissions.Value;entry!=null;entry=entry.Parent)
            if(!entry.Closed && entry.RootIdentity==CanonicalRootAuthorityIdentity)return false;
        return true;
    }

    internal async Task DeferClosedBrowserReadAdmissionAsync(Exception failure)
    {
        var scope=CurrentBrowserReadAdmissionWait;
        if(scope==null || !CanDeferBrowserReadRoot() ||
            !IsPreEffectBrowserPhaseRefusal(failure) || failure is not BrowserOriginalPhaseRefusal refusal)
            throw failure;
        scope.RequireActive();
        await scope.WaitAsync(refusal,scope.Cancellation,closedPreEffectAdmission:true);
    }

    internal string? WaitedBrowserReadGeneration=>CurrentBrowserReadAdmissionWait?.Generation;

    internal void RequireWaitedBrowserReadGeneration(string? observed) =>
        CurrentBrowserReadAdmissionWait?.RequireGeneration(observed);
}
