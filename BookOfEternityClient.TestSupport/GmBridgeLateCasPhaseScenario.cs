using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static class GmBridgeLateCasPhaseScenario
{
    internal static async Task<int> RunAsync(string mode,string package,string output)
    {
        var suffix=mode["terminal-main-late-cas-".Length..];
        var target=suffix.Split('-')[0] switch {
            "prepared"=>GmSessionRunDisposition.Prepared,
            "running"=>GmSessionRunDisposition.Running,
            "stopping"=>GmSessionRunDisposition.Stopping,
            "settled"=>GmSessionRunDisposition.Stopped,
            _=>throw new InvalidDataException("Unknown late CAS target.")
        };
        var readback=suffix.Contains("-readback",StringComparison.Ordinal);
        if(!readback&&!suffix.Contains("-compare",StringComparison.Ordinal))throw new InvalidDataException("Unknown late CAS cut.");
        var abandoned=suffix.EndsWith("-abandoned",StringComparison.Ordinal);
        var launching=target is GmSessionRunDisposition.Prepared or GmSessionRunDisposition.Running;
        if(launching&&abandoned)throw new InvalidDataException("Native launch does not own a stop peer.");
        var prior=target switch {
            GmSessionRunDisposition.Prepared=>GmSessionRunDisposition.Stopped,
            GmSessionRunDisposition.Running=>GmSessionRunDisposition.Prepared,
            GmSessionRunDisposition.Stopping=>GmSessionRunDisposition.Running,
            _=>GmSessionRunDisposition.Stopping
        };
        var evidence=new Dictionary<string,object?>{["Mode"]=mode};
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token=deadline.Token;
        var launch=NeutralTerminalLaunch.Create(package,output);
        var root=Directory.GetParent(launch.Scratch)!.FullName;
        var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        var mainPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
        var statusPath=files.ResolvePath("game_state/control/gm_bridge_status.json");
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        BridgeHost? host=null;Task<int>? running=null;Stream? peer=null;Process? terminal=null;FileStream? held=null;
        GmSessionRunRecord? seeded=null,frozen=null,original=null;
        byte[]? frozenBytes=null;
        int compares=0,fences=0,terminalAcknowledgments=0,holdOnce=0,nativeStarts=0,pid=0,exit=1;
        GmSessionRunRecord ReadRun()=>GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
        async Task<string> WaitStatus()
        {
            while(true)
            {
                token.ThrowIfCancellationRequested();
                if(running?.IsCompleted==true)throw new IOException("Original host ended before status.");
                var status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",token);
                if(status!=null)return status;
                await Task.Delay(20,token);
            }
        }
        try
        {
            files.EnsureDirectoryStructure();
            if(target==GmSessionRunDisposition.Prepared)
            {
                string generation;
                await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())
                    generation=files.GetOrCreateSessionGeneration(lease);
                var id=new GmSessionRunIdentity(files.BasePath,Guid.NewGuid().ToString("N"),generation,1,
                    GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
                seeded=new(1,id,GmSessionRunDisposition.Stopped,new(id,GmSessionRunStopKind.OwnedScopeEmpty,id.BootId));
                Directory.CreateDirectory(Path.GetDirectoryName(mainPath)!);
                File.WriteAllBytes(mainPath,GmSessionRunRecordCodec.Encode(seeded));
            }
            host=new BridgeHost(launch.Scratch,"late-main-cas-"+Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            host.ObserveMainHeldRoot=actual=>{
                if(Interlocked.Increment(ref nativeStarts)!=1)throw new IOException("A second native owner was created.");
                pid=actual;
            };
            host.ObserveMainMetadata=stage=>{
                if(stage is not (MainRunIoStage.BeforeOriginalPlannedCompare or MainRunIoStage.DirectoryFlushed or MainRunIoStage.Readback))return;
                if(!File.Exists(mainPath))return;
                var record=ReadRun();
                var compare=stage==MainRunIoStage.BeforeOriginalPlannedCompare && record.Disposition==prior;
                var fenced=stage==MainRunIoStage.DirectoryFlushed && record.Disposition==target;
                var ack=stage==MainRunIoStage.Readback && record.Disposition==target;
                if(compare)Interlocked.Increment(ref compares);
                if(fenced)Interlocked.Increment(ref fences);
                if(ack)Interlocked.Increment(ref terminalAcknowledgments);
                if((readback?fenced:compare) && Interlocked.Exchange(ref holdOnce,1)==0)
                {
                    frozen=record;frozenBytes=File.ReadAllBytes(mainPath);
                    held=new FileStream(mainPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    try {
                        using var check=new FileStream(mainPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                        throw new InvalidOperationException("Expected exact late constructor sharing refusal.");
                    }
                    catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                    {evidence["ExactConstructorSharing"]=true;}
                    entered.TrySetResult();
                }
            };
            running=host.RunAsync();
            string? status=null;MainOperationReader? reader=null;string? operation=null;
            if(!launching)
            {
                status=await WaitStatus();original=ReadRun();
                terminal=Process.GetProcessById(pid);
                if(original.Disposition!=GmSessionRunDisposition.Running||terminal.HasExited)throw new IOException("Original root not Running.");
                var endpoint=BridgeTransportConnector.DecodeStatus(status);
                peer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
                operation=Guid.NewGuid().ToString("N");
                await MainOperationReader.WriteAsync(peer,new{command="shutdown",rootKey=original.Identity.RootKey,
                    expectedMainIdentity=original.Identity,waitForContention=true,operationId=operation},token);
                reader=new MainOperationReader(peer);
            }
            await entered.Task.WaitAsync(token);
            if(!launching)
            {
                var pulse=await reader!.ReadAsync<JsonElement?>(token);
                if(pulse is not {ValueKind:JsonValueKind.Object} value ||
                    value.GetProperty("state").GetString()!="bridge-contention-wait" ||
                    value.GetProperty("operationId").GetString()!=operation ||
                    value.EnumerateObject().Count()!=2)
                    throw new IOException("Original stop did not retain its exact wait peer.");
                evidence["ExactOriginalWaitPulse"]=true;
            }
            while(true)
            {
                token.ThrowIfCancellationRequested();
                if(running.IsCompleted)throw new IOException("Original host ended before exact late CAS release.");
                try
                {
                    using var lifecycle=new FileStream(files.SessionLifecycleLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    break;
                }
                catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                {await Task.Delay(10,token);}
            }
            evidence["BothPhysicalScopesReleased"]=true;
            if(target==GmSessionRunDisposition.Running)terminal=Process.GetProcessById(pid);
            if(target==GmSessionRunDisposition.Stopped)await terminal!.WaitForExitAsync(token);
            if(target==GmSessionRunDisposition.Running)await Task.Delay(TimeSpan.FromSeconds(7),token);
            else await Task.Delay(500,token);
            if(abandoned)
            {
                await peer!.DisposeAsync();peer=null;
                await Task.Delay(400,token);
            }
            held!.Position=0;var still=new byte[frozenBytes!.Length];held.ReadExactly(still);
            if(!still.AsSpan().SequenceEqual(frozenBytes)||held.ReadByte()!=-1||
                Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(mainPath)!).Count()!=1||
                running.IsCompleted||compares!=1||fences!=(readback?1:0)||terminalAcknowledgments!=0||
                frozen?.Disposition!=(readback?target:prior))
                throw new IOException("Exact planned phase changed before release.");
            if(launching&&File.Exists(statusPath))throw new IOException("Launch published status before acknowledgment.");
            if(target==GmSessionRunDisposition.Prepared&&Volatile.Read(ref nativeStarts)!=0)
                throw new IOException("Native owner created before Prepared acknowledgment.");
            if((target is GmSessionRunDisposition.Running or GmSessionRunDisposition.Stopping) && terminal!.HasExited)
                throw new IOException("Original root exited before pending metadata release.");
            if(target==GmSessionRunDisposition.Stopped&&!terminal!.HasExited)
                throw new IOException("Settled metadata did not follow actual root exit.");
            evidence["ExactFrozenPhaseBeforeRelease"]=true;
            evidence["BeforeDisposition"]=frozen.Disposition.ToString();
            held.Dispose();held=null;
            if(launching)
            {
                status=await WaitStatus();original=ReadRun();
                if(original.Disposition!=GmSessionRunDisposition.Running ||
                    (seeded!=null?(original.Identity.Epoch!=seeded.Identity.Epoch+1 ||
                        original.Identity.RunId==seeded.Identity.RunId ||
                        original.Identity.GenerationId!=seeded.Identity.GenerationId):original.Identity!=frozen!.Identity) ||
                    Volatile.Read(ref nativeStarts)!=1)
                    throw new IOException("Original launch identity changed.");
                using(var doc=JsonDocument.Parse(status))
                    if(doc.RootElement.GetProperty("shellPid").GetInt32()!=pid)throw new IOException("Original native release identity changed.");
                terminal??=Process.GetProcessById(pid);
                if(terminal.HasExited)throw new IOException("Original root absent after release.");
                evidence["ExactLaunchRelease"]=true;
                var response=await BridgeTransportConnector.RequestAsync(status,JsonSerializer.Serialize(new{
                    command="shutdown",rootKey=original.Identity.RootKey,expectedMainIdentity=original.Identity}),12000,token);
                using var docStop=JsonDocument.Parse(response);
                if(!docStop.RootElement.GetProperty("ok").GetBoolean())throw new IOException("Original native stop refused.");
            }
            else if(!abandoned)
            {
                var response=await reader!.ReadOriginalWithWaitAsync(operation!,TimeSpan.FromSeconds(15),token);
                if(response is not {ValueKind:JsonValueKind.Object} receipt || !receipt.GetProperty("ok").GetBoolean() ||
                    receipt.GetProperty("status").GetProperty("terminalRunId").GetString()!=original!.Identity.RunId)
                    throw new IOException("Exact retained original stop receipt missing.");
                var proof=receipt.GetProperty("status").GetProperty("terminalStop");
                if(proof.GetProperty("identity").GetProperty("runId").GetString()!=original.Identity.RunId ||
                    proof.GetProperty("identity").GetProperty("rootPid").GetInt32()!=pid ||
                    proof.GetProperty("state").GetString()!="stopped-within-scope" ||
                    !proof.GetProperty("cleanupComplete").GetBoolean() || proof.GetProperty("authorityRetained").GetBoolean())
                    throw new IOException("Exact original terminal stop proof was not settled.");
                evidence["SamePeerStopReceipt"]=true;
                await peer!.DisposeAsync();peer=null;
            }
            if(await running.WaitAsync(token)!=0)throw new IOException("Original host failed.");
            var final=ReadRun();
            if(final.Identity!=original!.Identity||final.Disposition!=GmSessionRunDisposition.Stopped||
                final.StopEvidence?.Identity!=original.Identity||compares!=1||fences!=1||terminalAcknowledgments!=1||
                nativeStarts!=1)
                throw new IOException("Original plan or terminal effect repeated or changed.");
            evidence["SingleExactPublicationAndNativeOwner"]=true;
            if(abandoned)evidence["AbandonedPeerSettledWithoutReplay"]=true;
            evidence["Original"]=original.Identity;
            evidence["Final"]=final;
            exit=0;
        }
        catch(Exception error){evidence["Failure"]=error.ToString();Console.Error.WriteLine(error);}
        finally
        {
            held?.Dispose();terminal?.Dispose();
            if(peer!=null)try{await peer.DisposeAsync();}catch(Exception error){evidence["PeerFailure"]=error.ToString();exit=1;}
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if(host!=null)try{await Task.Run(host.Dispose).WaitAsync(cleanup.Token);}catch(Exception error){evidence["DisposeFailure"]=error.ToString();exit=1;}
            if(running!=null)try{evidence["HostExit"]=await running.WaitAsync(cleanup.Token);}catch(Exception error){evidence["HostFailure"]=error.ToString();exit=1;}
            evidence["Success"]=exit==0;
            await File.WriteAllTextAsync(Path.Combine(output,"scenario.json"),JsonSerializer.Serialize(evidence));
        }
        return exit;
    }
}
