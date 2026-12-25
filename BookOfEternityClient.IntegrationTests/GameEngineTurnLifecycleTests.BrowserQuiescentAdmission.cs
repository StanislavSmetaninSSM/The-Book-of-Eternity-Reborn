using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(0)] // originally absent -> genuine newly Running at open
    [InlineData(1)] // genuine stopped -> genuine newly Running at open
    [InlineData(2)] // genuine stopped -> absent at physical guard
    [InlineData(3)] // genuine stopped -> different genuine stopped at guard
    [InlineData(4)] // genuine stopped unchanged positive
    [InlineData(5)] // signed staged Stopped; exact pre-admission Main read waits and resumes
    public Task BrowserOriginalAdmission_ActualQuiescentEvidenceMustRemainExactBeforeOpening(int mode) =>
        RunBrowserQuiescentAdmissionScenarioAsync(mode);

    [Fact]
    public Task BrowserOriginalAdmission_ActualAdmittedStoppedEvidenceWaitsWithoutNewOwner() =>
        RunBrowserQuiescentAdmissionScenarioAsync(6);

    [Fact]
    public Task BrowserOriginalAdmission_ActualPendingTupleWaitsBeforeMintingOwner() =>
        RunBrowserQuiescentAdmissionScenarioAsync(7);

    [Fact]
    public Task BrowserOriginalAdmission_ActualHeldStoppedDisappearanceRefusesOriginal() =>
        RunBrowserQuiescentAdmissionScenarioAsync(8);

    [Fact]
    public Task BrowserOriginalAdmission_ActualHeldPendingDisappearanceRefusesOriginal() =>
        RunBrowserQuiescentAdmissionScenarioAsync(9);

    [Fact]
    public Task BrowserOriginalAdmission_ActualManifestWaitsBeforeMintingOwner() =>
        RunBrowserQuiescentAdmissionScenarioAsync(10);

    [Fact]
    public Task BrowserOriginalAdmission_ActualIndependentMainGuardWaitsBeforeMintingOwner() =>
        RunBrowserQuiescentAdmissionScenarioAsync(11);

    [Fact]
    public Task BrowserOriginalAdmission_ActualHeldManifestDisappearanceRefusesOriginal() =>
        RunBrowserQuiescentAdmissionScenarioAsync(12);

    [Fact]
    public Task BrowserOriginalAdmission_ActualPendingDriftDuringManifestHoldRefusesOriginal() =>
        RunBrowserQuiescentAdmissionScenarioAsync(13);

    [Fact]
    public Task BrowserOriginalAdmission_ActualStoppedDisappearanceDuringGuardHoldRefusesOriginal() =>
        RunBrowserQuiescentAdmissionScenarioAsync(14);

    private async Task RunBrowserQuiescentAdmissionScenarioAsync(int mode)
    {
        var own = Path.Combine("/tmp","gc-"+Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        _directGachaOutput?.WriteLine("Owned actual staging cut evidence: "+own);
        var package = Path.Combine(own,"package");
        await RunBrowserColdChildAsync("pwsh",["-NoLogo","-NoProfile","-File",Path.Combine(TestRepoPaths.RepoRoot,"scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory",package,"-IncludeHostGuardian","-IncludeTerminalFixture"],Path.Combine(own,"native.log"),25);
        var support = Path.Combine(Path.GetDirectoryName(typeof(GameEngineTurnLifecycleTests).Assembly.Location)!,"BookOfEternityClient.TestSupport.dll");
        await RunBrowserColdChildAsync(Path.Combine(package,"host-guardian"),["--live-turn",Path.Combine(own,"guardian.json"),mode==11?"60000":mode>=6?"45000":"25000",
            Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!,"dotnet"),support,"engine-browser-quiescent-admission",
            typeof(GameEngineTurnLifecycleTests).Assembly.Location,package,Path.Combine(own,"result.json"),mode.ToString(),own],Path.Combine(own,"probe.log"),mode==11?65:mode>=6?50:30);
        var guardian = JsonNode.Parse(File.ReadAllText(Path.Combine(own,"guardian.json")))!;
        Assert.True(guardian["echild"]!.GetValue<bool>());
        Assert.Equal(0,guardian["driverExitCode"]!.GetValue<int>());
        Assert.Equal(0,guardian["failures"]!.GetValue<int>());
        Assert.Equal(0,guardian["emergencySignals"]!.GetValue<int>());
        Assert.False(guardian["deadline"]!.GetValue<bool>());
        var result = JsonNode.Parse(File.ReadAllText(Path.Combine(own,"result.json")))!;
        Assert.True(result["BehaviorMatched"]!.GetValue<bool>(),result.ToJsonString());
    }

    public static async Task WriteBrowserQuiescentAdmissionProbeAsync(string package,string output,int mode,string own)
    {
        using var factory = new GameEngineTurnLifecycleTests();
        var launch = NeutralTerminalLaunch.Create(package,own);
        var root = Directory.GetParent(launch.Scratch)!.FullName;
        var files = new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        files.EnsureDirectoryStructure();
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var type = Assembly.LoadFrom(Path.Combine(TestRepoPaths.RepoRoot,"BookOfEternityGMBridge/bin",configuration,"net8.0/BookOfEternityGMBridge.dll"))
            .GetType("BookOfEternityGMBridge.BridgeHost",true)!;
        var host = Activator.CreateInstance(type,[launch.Scratch,"c5-quiescent-"+Guid.NewGuid().ToString("N")])!;
        type.GetMethod("ConfigureNeutral",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,[launch]);
        async Task Call(string name) => await (Task)type.GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,null)!;
        using var control = new CancellationTokenSource();
        var server = (Task)type.GetMethod("RunServerLoopAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,[control.Token])!;
        GmSessionRunCoordinator? Owner() => (GmSessionRunCoordinator?)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host);
        var matched = false;
        var blocked = false;
        var minted = false;
        var hookReached = false;
        var sawPhysicalMainHold = false;
        var sawPhysicalBrowserFileHold = false;
        var waitedForBrowserFile = false;
        var waitedBeforeAdmission = false;
        var waitedAfterAdmission = false;
        var negativeStatePreserved = false;
        var resumedOriginalStaged = false;
        byte[]? guardBefore = null;
        string? guardPath = null;
        string? refusalType = null;
        var refusedExactMissingStoppedRecord = false;
        var refusedExactMissingManifest = false;
        string? refusal = null;
        Exception? cleanupFailure = null;
        GmSessionRunRecord? originalStopped = null;
        try
        {
            if(mode!=0) { await Call("StartShellAsync");await Call("StopShellAsync"); originalStopped=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!); }
            var (_,staged) = await factory.PrepareBrowserInputStagingAsync(files:files);
            var condition = GameEngine.ValidateDetachedBrowserBinding(staged).BrowserOriginalMainCondition!;
            Assert.Equal(mode==0?"quiescentAbsent":"quiescentStopped",condition.Kind);
            Assert.Equal(originalStopped,condition.StoppedRecord);
            var cold = new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{AfterBrowserOriginalPreflightAsync=async()=>
                {
                    if(hookReached)return;
                    hookReached=true;
                    if(mode==2)File.Delete(Path.Combine(root,".boe_runtime/gm-runs/main.json"));
                    else if(mode is 0 or 1 or 3)
                    {
                        // Explicit fixture combination: produce a genuine later
                        // run/stop while preserving exact old signed artifacts.
                        // This setup is not a production recovery permission.
                        var paths=new[]{PendingPlayerActionService.PendingPath,"game_state/control/pending_turn_snapshot.json"};
                        var retained=paths.ToDictionary(path=>path,path=>File.ReadAllBytes(files.ResolvePath(path)));
                        foreach(var path in paths)File.Delete(files.ResolvePath(path));
                        try
                        {
                            await Call("StartShellAsync");
                            await ((TaskCompletionSource)type.GetField("_firstStatus",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!).Task.WaitAsync(TimeSpan.FromSeconds(3));
                            if(mode==3)await Call("StopShellAsync");
                        }
                        finally {foreach(var pair in retained)File.WriteAllBytes(files.ResolvePath(pair.Key),pair.Value);}
                    }
                }});
            await using(var admission=cold.BeginParticipatingMainAdmission())
            {
                try
                {
                    if(mode==5)
                    {
                        // Stage first using the real original stopped owner. The
                        // only interference with the cold replay is an open
                        // handle; none of the signed original bytes are changed.
                        var recordPath=Path.Combine(root,".boe_runtime","gm-runs","main.json");
                        var beforeMain=File.ReadAllBytes(recordPath);
                        var beforePending=File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath));
                        var beforeManifest=File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"));
                        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        var waitObserved=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        Task acquiring;
                        using(var hold=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                        {
                            var physical=Record.Exception(()=>GmSessionRunPersistence.Read(root));
                            sawPhysicalMainHold=physical is IOException io &&
                                FileSystemManager.IsSupportedConstructorSharingFailure(io);
                            if(!sawPhysicalMainHold)throw new InvalidOperationException("Fixture did not physically deny an ordinary read of exact main.json.");
                            acquiring=admission.AcquireAsync(deadline.Token,onPreSendWait:()=>
                            {
                                waitObserved.TrySetResult();
                                return Task.CompletedTask;
                            });
                            await Task.WhenAny(acquiring,waitObserved.Task);
                            waitedBeforeAdmission=waitObserved.Task.IsCompletedSuccessfully && !acquiring.IsCompleted &&
                                !admission.Acquired && !admission.OwnsRemote;
                        }
                        await acquiring; // observe the original refusal or finish; never launch a second admission
                        resumedOriginalStaged=admission.Acquired && !admission.OwnsRemote &&
                            beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
                            beforePending.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath))) &&
                            beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json")));
                    }
                    else if(mode is 6 or 8)
                    {
                        // The staged witness, actual quiescent Main admission and original
                        // physical owner are already established. This cut is not a
                        // second admission and holds no new canonical data or path.
                        await admission.AcquireAsync();
                        Assert.True(admission.Acquired);
                        Assert.False(admission.OwnsRemote);
                        var recordPath=Path.Combine(root,".boe_runtime","gm-runs","main.json");
                        var beforeMain=File.ReadAllBytes(recordPath);
                        var beforePending=File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath));
                        var beforeManifest=File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"));
                        using var hold=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        var physical=Record.Exception(()=>GmSessionRunPersistence.Read(root));
                        sawPhysicalMainHold=physical is IOException io && FileSystemManager.IsSupportedConstructorSharingFailure(io);
                        if(!sawPhysicalMainHold)throw new InvalidOperationException("Fixture did not physically deny exact original main.json.");
                        // The holder releases independently even if the caller blocks synchronously
                        // in its actual scope constructor. Neither branch changes the file.
                        Task release;
                        var releaseStarted=0;
                        var waitClock=System.Diagnostics.Stopwatch.StartNew();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                await Task.Delay(TimeSpan.FromSeconds(3));
                                // Negative control: independently remove this fixture's
                                // own exact record before releasing the blocked open.
                                Interlocked.Exchange(ref releaseStarted,1);
                                if(mode==8)File.Delete(recordPath);
                                hold.Dispose();
                            });
                        BrowserOriginalMainCondition? actual=null;
                        try
                        {
                            using var scope=cold.BeginBrowserOriginalOperation(staged.Binding,staged);
                            actual=scope.Condition;
                        }
                        finally
                        {
                            waitedAfterAdmission=Volatile.Read(ref releaseStarted)==1 && waitClock.Elapsed>=TimeSpan.FromSeconds(2);
                            await release;
                            if(mode==8)negativeStatePreserved=!File.Exists(recordPath) &&
                                beforePending.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath))) &&
                                beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"))) &&
                                actual==null && admission.Acquired && !admission.OwnsRemote;
                        }
                        resumedOriginalStaged=mode==6 && actual==condition && admission.Acquired && !admission.OwnsRemote &&
                            beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
                            beforePending.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath))) &&
                            beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json")));
                    }
                    else if(mode is 7 or 9)
                    {
                        // Original signed staged tuple already exists, but there is
                        // no Main admission yet. Hold the actual pending action
                        // file on the production preflight read path.
                        var recordPath=Path.Combine(root,".boe_runtime","gm-runs","main.json");
                        var pendingPath=files.ResolvePath(PendingPlayerActionService.PendingPath);
                        var beforeMain=File.ReadAllBytes(recordPath);
                        var beforePending=File.ReadAllBytes(pendingPath);
                        var beforeManifest=File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"));
                        using var hold=new FileStream(pendingPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        var physical=Record.Exception(()=>File.ReadAllBytes(pendingPath));
                        sawPhysicalBrowserFileHold=physical is IOException io && FileSystemManager.IsSupportedConstructorSharingFailure(io);
                        if(!sawPhysicalBrowserFileHold)throw new InvalidOperationException("Fixture did not physically deny exact original pending action.");
                        Task release;
                        var releaseStarted=0;
                        var waitClock=System.Diagnostics.Stopwatch.StartNew();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                await Task.Delay(TimeSpan.FromSeconds(3));
                                // Independently remove this fixture's original pending
                                // file; the signed manifest and Main record survive.
                                Interlocked.Exchange(ref releaseStarted,1);
                                if(mode==9)File.Delete(pendingPath);
                                hold.Dispose();
                            });
                        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                        try
                        {
                            await admission.AcquireAsync(deadline.Token);
                        }
                        finally
                        {
                            waitedForBrowserFile=Volatile.Read(ref releaseStarted)==1 && waitClock.Elapsed>=TimeSpan.FromSeconds(2);
                            await release;
                            if(mode==9)negativeStatePreserved=!File.Exists(pendingPath) &&
                                beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
                                beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"))) &&
                                !admission.Acquired && !admission.OwnsRemote;
                        }
                        resumedOriginalStaged=mode==7 && admission.Acquired && !admission.OwnsRemote &&
                            beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
                            beforePending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath)) &&
                            beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json")));
                    }
                    else if(mode is >=10 and <=14)
                    {
                        // Actual staged original, with no Main or canonical
                        // admission yet. Only this one private exact file is held.
                        var recordPath=Path.Combine(root,".boe_runtime","gm-runs","main.json");
                        var pendingPath=files.ResolvePath(PendingPlayerActionService.PendingPath);
                        var manifestPath=files.ResolvePath("game_state/control/pending_turn_snapshot.json");
                        var target=mode is 10 or 12 or 13?manifestPath:Path.Combine(root,".boe_runtime","locks","gm-main-owner.lock");
                        var beforeMain=File.ReadAllBytes(recordPath);
                        var beforePending=File.ReadAllBytes(pendingPath);
                        var beforeManifest=File.ReadAllBytes(manifestPath);
                        var beforeTarget=File.ReadAllBytes(target);
                        if(mode==11){guardBefore=beforeTarget;guardPath=target;}
                        using var hold=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        var physical=Record.Exception(()=>File.ReadAllBytes(target));
                        sawPhysicalBrowserFileHold=physical is IOException io && FileSystemManager.IsSupportedConstructorSharingFailure(io);
                        if(!sawPhysicalBrowserFileHold)throw new InvalidOperationException("Fixture did not physically hold the exact target.");
                        Task release;
                        var releaseStarted=0;
                        var waitClock=System.Diagnostics.Stopwatch.StartNew();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                await Task.Delay(TimeSpan.FromSeconds(mode==11?18:3));
                                // Distinct negative cuts happen while the independent
                                // holder still owns the original file and preserve every
                                // other witness. They must refuse, not acquire a pin.
                                Interlocked.Exchange(ref releaseStarted,1);
                                if(mode==12)File.Delete(manifestPath);
                                if(mode==13)File.AppendAllText(pendingPath," ");
                                if(mode==14)File.Delete(recordPath);
                                hold.Dispose();
                            });
                        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(mode==11?28:10));
                        try {await admission.AcquireAsync(deadline.Token);}
                        finally
                        {
                            waitedForBrowserFile=Volatile.Read(ref releaseStarted)==1 &&
                                waitClock.Elapsed>=TimeSpan.FromSeconds(mode==11?17:2);
                            await release;
                            if(mode>=12)
                            {
                                var exactPending=mode==13
                                    ? beforePending.Concat(new byte[]{(byte)' '}).ToArray()
                                    : beforePending;
                                negativeStatePreserved=!admission.Acquired && !admission.OwnsRemote &&
                                    (mode==14 ? !File.Exists(recordPath) :
                                        beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath))) &&
                                    exactPending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath)) &&
                                    (mode==12 ? !File.Exists(manifestPath) :
                                        beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(manifestPath))) &&
                                    (mode!=14 || beforeTarget.AsSpan().SequenceEqual(File.ReadAllBytes(target)));
                            }
                        }
                        resumedOriginalStaged=mode is 10 or 11 && admission.Acquired && !admission.OwnsRemote &&
                            beforeMain.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
                            beforePending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath)) &&
                            beforeManifest.AsSpan().SequenceEqual(File.ReadAllBytes(manifestPath)) &&
                            (mode==11
                                ? Record.Exception(()=>File.ReadAllBytes(target)) is IOException ownGuard &&
                                    FileSystemManager.IsSupportedConstructorSharingFailure(ownGuard)
                                : beforeTarget.AsSpan().SequenceEqual(File.ReadAllBytes(target)));
                    }
                    else await admission.AcquireAsync();
                    minted=admission.WasRemote;
                    // A causal RED must close the genuine mistakenly granted
                    // original connection before asserting or fixture stopping.
                    await admission.CompleteAsync(MainOperationOutcome.Completed,false);
                }
                catch(Exception failure) when(failure is IOException or InvalidDataException or InvalidOperationException)
                {
                    blocked=true; refusal=failure.ToString();refusalType=failure.GetType().FullName;
                    // The independent deletion can occur between the trusted
                    // namespace observation and the fresh exact constructor.
                    // Accept that exact missing original record, never a generic
                    // IO/sharing failure or an unrelated missing file.
                    refusedExactMissingStoppedRecord=mode is 8 or 14 && failure is FileNotFoundException absent &&
                        absent.FileName==Path.Combine(root,".boe_runtime","gm-runs","main.json");
                    refusedExactMissingManifest=mode==12 && failure is FileNotFoundException missingManifest &&
                        missingManifest.FileName==files.ResolvePath("game_state/control/pending_turn_snapshot.json");
                }
            }
            // The original successful admission owns this guard exclusively.
            // Read its bytes only after the production admission disposed it.
            if(mode==11 && resumedOriginalStaged)
                resumedOriginalStaged=guardBefore!=null && guardPath!=null &&
                    guardBefore.AsSpan().SequenceEqual(File.ReadAllBytes(guardPath));
            matched=(mode is 9 or 12 or 13||hookReached) && (mode==5 ? sawPhysicalMainHold && waitedBeforeAdmission && resumedOriginalStaged && !blocked && !minted
                : mode==6 ? sawPhysicalMainHold && waitedAfterAdmission && resumedOriginalStaged && !blocked && !minted
                : mode==7 ? sawPhysicalBrowserFileHold && waitedForBrowserFile && resumedOriginalStaged && !blocked && !minted
                : mode==8 ? sawPhysicalMainHold && waitedAfterAdmission && negativeStatePreserved && blocked && !minted &&
                    (refusalType==typeof(InvalidDataException).FullName || refusedExactMissingStoppedRecord)
                : mode==9 ? sawPhysicalBrowserFileHold && waitedForBrowserFile && negativeStatePreserved && blocked && !minted && refusalType==typeof(InvalidDataException).FullName
                : mode is 10 or 11 ? sawPhysicalBrowserFileHold && waitedForBrowserFile && resumedOriginalStaged && !blocked && !minted
                : mode is 12 or 13 or 14 ? sawPhysicalBrowserFileHold && waitedForBrowserFile && negativeStatePreserved && blocked && !minted &&
                    (refusalType==typeof(InvalidDataException).FullName || refusedExactMissingManifest || refusedExactMissingStoppedRecord)
                : mode==4 ? !blocked && !minted : blocked && !minted);
        }
        finally
        {
            if(Owner()?.Record?.Disposition==GmSessionRunDisposition.Running)
            {
                var paths=new[]{PendingPlayerActionService.PendingPath,"game_state/control/pending_turn_snapshot.json"};
                var retained=paths.ToDictionary(path=>path,path=>File.ReadAllBytes(files.ResolvePath(path)));
                foreach(var path in paths)File.Delete(files.ResolvePath(path));
                try{await Call("StopShellAsync");}
                catch(Exception failure){cleanupFailure=failure;}
                finally{foreach(var pair in retained)File.WriteAllBytes(files.ResolvePath(pair.Key),pair.Value);}
            }
            await control.CancelAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            ((IDisposable)host).Dispose();
        }
        await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new{Mode=mode,BehaviorMatched=matched && cleanupFailure==null,Blocked=blocked,MintedRemotePin=minted,
            HookReached=hookReached,SawPhysicalMainHold=sawPhysicalMainHold,WaitedBeforeAdmission=waitedBeforeAdmission,WaitedAfterAdmission=waitedAfterAdmission,SawPhysicalBrowserFileHold=sawPhysicalBrowserFileHold,WaitedForBrowserFile=waitedForBrowserFile,
            ResumedOriginalStaged=resumedOriginalStaged,NegativeStatePreserved=negativeStatePreserved,RefusalType=refusalType,RefusedExactMissingStoppedRecord=refusedExactMissingStoppedRecord,RefusedExactMissingManifest=refusedExactMissingManifest,Refusal=refusal,OriginalStopped=originalStopped,OriginalUncertain=Owner()?.IsUncertain,CleanupFailure=cleanupFailure?.ToString(),Scope="genuine NativeLineage original owner and guarded original browser staging; no Program/relay/model"}));
    }
}
