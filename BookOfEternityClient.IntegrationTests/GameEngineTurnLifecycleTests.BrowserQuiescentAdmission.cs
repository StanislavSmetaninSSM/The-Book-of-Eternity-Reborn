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
    public async Task BrowserOriginalAdmission_ActualQuiescentEvidenceMustRemainExactBeforeOpening(int mode)
    {
        var own = Path.Combine("/tmp","gc-"+Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        _directGachaOutput?.WriteLine("Owned actual staging cut evidence: "+own);
        var package = Path.Combine(own,"package");
        await RunBrowserColdChildAsync("pwsh",["-NoLogo","-NoProfile","-File",Path.Combine(TestRepoPaths.RepoRoot,"scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory",package,"-IncludeHostGuardian","-IncludeTerminalFixture"],Path.Combine(own,"native.log"),25);
        var support = Path.Combine(Path.GetDirectoryName(typeof(GameEngineTurnLifecycleTests).Assembly.Location)!,"BookOfEternityClient.TestSupport.dll");
        await RunBrowserColdChildAsync(Path.Combine(package,"host-guardian"),["--live-turn",Path.Combine(own,"guardian.json"),"25000",
            Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!,"dotnet"),support,"engine-browser-quiescent-admission",
            typeof(GameEngineTurnLifecycleTests).Assembly.Location,package,Path.Combine(own,"result.json"),mode.ToString(),own],Path.Combine(own,"probe.log"),30);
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
        var waitedBeforeAdmission = false;
        var resumedOriginalStaged = false;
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
                    else await admission.AcquireAsync();
                    minted=admission.WasRemote;
                    // A causal RED must close the genuine mistakenly granted
                    // original connection before asserting or fixture stopping.
                    await admission.CompleteAsync(MainOperationOutcome.Completed,false);
                }
                catch(Exception failure) when(failure is IOException or InvalidDataException or InvalidOperationException)
                { blocked=true; refusal=failure.ToString(); }
            }
            matched=hookReached && (mode==5 ? sawPhysicalMainHold && waitedBeforeAdmission && resumedOriginalStaged && !blocked && !minted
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
            HookReached=hookReached,SawPhysicalMainHold=sawPhysicalMainHold,WaitedBeforeAdmission=waitedBeforeAdmission,
            ResumedOriginalStaged=resumedOriginalStaged,Refusal=refusal,OriginalStopped=originalStopped,OriginalUncertain=Owner()?.IsUncertain,CleanupFailure=cleanupFailure?.ToString(),Scope="genuine NativeLineage original owner and guarded original browser staging; no Program/relay/model"}));
    }
}
