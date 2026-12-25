using System.Diagnostics;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Reproduce the precise live public synchronous read's second canonical
    // acquisition under an already active, bound original Main. The first
    // read observes absence; a separate physical holder owns the actual
    // canonical lock and produces fixture bytes before release.
    private static async Task<bool> VerifyBoundReadQuiescenceWaitAsync(
        FileSystemManager files,GmSessionRunRecord original,Dictionary<string,object?> evidence,CancellationToken token)
    {
        const string relative="input/read-quiescence-fixture.json";
        const string expected="{\"source\":\"independent-holder-after-release\"}";
        var path=files.ResolvePath(relative);
        if(File.Exists(path))throw new IOException("Fixture read source already exists.");
        var beforeMain=GmSessionRunPersistence.Read(files.BasePath)??throw new IOException("Original Main missing.");
        var entered=0;var released=0;var heldPhysically=false;long heldAt=0;
        Task? release=null;
        var observed=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                AfterCanonicalReadAttemptAsync=async name=>
                {
                    if(name!=relative||Interlocked.Exchange(ref entered,1)!=0)return;
                    if(File.Exists(path))throw new IOException("Initial fixture absence changed before holder.");
                    FileStream? holder=null;
                    var clock=Stopwatch.StartNew();
                    while(holder==null)
                    {
                        token.ThrowIfCancellationRequested();
                        try{holder=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
                        catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)&&clock.Elapsed<TimeSpan.FromSeconds(3))
                        {await Task.Delay(25,token);}
                    }
                    try
                    {
                        try {using var another=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
                        catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)){heldPhysically=true;}
                        if(!heldPhysically)throw new IOException("Actual independent canonical holder did not deny another constructor.");
                        heldAt=Stopwatch.GetTimestamp();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                try
                                {
                                    await Task.Delay(TimeSpan.FromSeconds(18));
                                    // This is solely a neutral fixture-owned fresh source
                                    // appearing under the independent physical guard.
                                    File.WriteAllText(path,expected);
                                }
                                finally {Interlocked.Exchange(ref released,1);holder.Dispose();}
                            });
                    }
                    catch{holder.Dispose();throw;}
                }
            });
        Exception? actualFailure=null; string? result=null; bool waited=false;bool closeObserved=false;bool remote=false;
        MainOperationClose? close=null;
        try
        {
            result=await SessionOperationContext.RunParticipatingCurrentSessionAsync(observed,
                ()=>Task.FromResult(observed.ReadFileSync(relative)),
                observeOriginalClose:(settled,confirmed,isRemote)=>{close=settled;closeObserved=confirmed;remote=isRemote;});
            waited=Volatile.Read(ref released)==1 && heldAt!=0 && Stopwatch.GetElapsedTime(heldAt)>=TimeSpan.FromSeconds(17);
        }
        catch(Exception failure){actualFailure=failure;}
        finally{if(release!=null)await release;}
        evidence["BoundReadInitialAbsenceHook"]=entered!=0;
        evidence["CanonicalLockPhysicallyContended"]=heldPhysically;
        evidence["OriginalBoundReadWaitedBeyondBudget"]=waited;
        evidence["OriginalBoundReadCloseObserved"]=closeObserved;
        evidence["OriginalBoundReadRemote"]=remote;
        evidence["OriginalBoundReadClose"]=close;
        evidence["OriginalMainBytesUnchanged"]=beforeMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
        if(actualFailure!=null)evidence["OriginalBoundReadFailure"]=actualFailure.ToString();
        var matched=actualFailure==null&&entered!=0&&heldPhysically&&waited&&result==expected&&closeObserved&&remote&&
            close!=null&&close.Identity==original.Identity&&close.Outcome==MainOperationOutcome.Completed&&!close.ClosingFailed&&
            beforeMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath))&&File.ReadAllText(path)==expected;
        evidence["BoundReadFreshSourceAndOriginalClose"]=matched;
        return matched;
    }
}
