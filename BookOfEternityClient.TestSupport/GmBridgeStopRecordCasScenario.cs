using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static class GmBridgeStopRecordCasScenario
{
    internal static async Task<int> RunAsync(string mode,string package,string output)
    {
        var abandoned=mode=="terminal-main-stop-cas-cancel";
        var legacy=mode=="terminal-main-stop-cas-legacy";
        var overlap=mode=="terminal-main-stop-cas-status-overlap";
        var evidence=new Dictionary<string,object?> { ["Mode"]=mode };
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token=deadline.Token;
        var launch=NeutralTerminalLaunch.Create(package,output);
        var root=Directory.GetParent(launch.Scratch)!.FullName;
        var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        var mainPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
        var transitions=new ConcurrentQueue<GmSessionRunDisposition>();
        var statusAtGate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStatus=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armedStatus=0;var enteredStatus=0;
        async Task GateStatusAsync()
        {
            if(Volatile.Read(ref armedStatus)==0||Interlocked.Exchange(ref enteredStatus,1)!=0)return;
            statusAtGate.TrySetResult();await releaseStatus.Task.ConfigureAwait(false);
        }
        BridgeHost? host=null;Task<int>? running=null;Stream? peer=null;FileStream? held=null;
        GmSessionRunIdentity? monitored=null;
        var rootPid=0;var exit=1;
        GmSessionRunRecord ReadRun()=>GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
        async Task<MainOperationReader> SendStopAsync(BridgeTransportEndpoint endpoint,GmSessionRunIdentity identity,
            bool progress,string operation)
        {
            peer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
            await MainOperationReader.WriteAsync(peer,new { command="shutdown",rootKey=identity.RootKey,
                expectedMainIdentity=identity,waitForContention=progress,operationId=operation },token);
            return new MainOperationReader(peer);
        }
        try
        {
            files.EnsureDirectoryStructure();
            host=new BridgeHost(launch.Scratch,"stop-record-cas-"+Guid.NewGuid().ToString("N"));
            if(overlap)
                host.ConfigureNeutralWithTestFileHooks(launch,new FileSystemManagerHooks {
                    // The original diagnostic has entered its real physical
                    // lease. No fabricated metadata or status authority.
                    BeforeCanonicalMutationBoundaryAsync=path=>path=="game_state/control/gm_bridge_status.json"
                        ?GateStatusAsync():Task.CompletedTask
                });
            else
            {
                host.ConfigureNeutral(launch);
                // Isolate the stop's pre-effect CAS from an unrelated original
                // status publication already holding canonical authority.
                host.BeforeStatusPublication=GateStatusAsync;
            }
            host.ObserveMainHeldRoot=pid=>Volatile.Write(ref rootPid,pid);
            host.ObserveMainMetadata=stage=>
            {
                var identity=Volatile.Read(ref monitored);
                if(stage!=MainRunIoStage.Readback || identity==null)return;
                var current=ReadRun();
                if(current.Identity==identity && current.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Stopped)
                    transitions.Enqueue(current.Disposition);
            };
            running=host.RunAsync();
            string? status=null;
            while(status==null)
            {
                token.ThrowIfCancellationRequested();
                if(running.IsCompleted)throw new IOException("Host ended before original Running publication.");
                status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",token);
                if(status==null)await Task.Delay(20,token);
            }
            var original=ReadRun();
            Volatile.Write(ref monitored,original.Identity);
            var endpoint=BridgeTransportConnector.DecodeStatus(status);
            using var terminal=Process.GetProcessById(Volatile.Read(ref rootPid));
            if(original.Disposition!=GmSessionRunDisposition.Running || endpoint.Kind!="linux-fifo-v1" || terminal.HasExited)
                throw new IOException("Fixture requires real original Running Linux owner.");
            evidence["Original"]=original.Identity;
            Volatile.Write(ref armedStatus,1);
            var queued=await BridgeTransportConnector.RequestAsync(status,
                JsonSerializer.Serialize(new{command="setready",ready=false}),3000,token);
            using(var queuedReply=JsonDocument.Parse(queued))
                if(!queuedReply.RootElement.GetProperty("ok").GetBoolean())throw new IOException("Original status refresh refused.");
            await statusAtGate.Task.WaitAsync(token);
            evidence["OriginalStatusAtGate"]=true;
            var before=File.ReadAllBytes(mainPath);
            held=new FileStream(mainPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            try
            {
                using var probe=new FileStream(mainPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                throw new InvalidOperationException("Expected real record constructor sharing failure.");
            }
            catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
            {evidence["ExactConstructorSharing"]=true;}
            if(overlap)
            {
                try
                {
                    using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    throw new InvalidOperationException("The original status publisher did not actually own canonical.");
                }
                catch(IOException failure)when(FileSystemManager.IsSupportedConstructorSharingFailure(failure))
                {evidence["OriginalStatusOwnsCanonical"]=true;}
                // Let the real writer reach the now occupied Main record.
                // Stop must wait for that original writer; the independent
                // fixture releases Main, not wait for canonical in reverse.
                releaseStatus.TrySetResult();
            }
            var operation=Guid.NewGuid().ToString("N");
            var reader=await SendStopAsync(endpoint,original.Identity,!legacy,operation);
            Task<JsonElement?>? pendingReply=null;
            if(legacy)
            {
                pendingReply=reader.ReadAsync<JsonElement?>(token);
                await Task.WhenAny(pendingReply,Task.Delay(500,token));
                if(pendingReply.IsCompleted)throw new IOException("Legacy original stop completed before release: "+await pendingReply);
            }
            else
            {
                var pulse=await reader.ReadAsync<JsonElement?>(token);
                if(pulse is not {ValueKind:JsonValueKind.Object} value ||
                    value.GetProperty("state").GetString()!="bridge-contention-wait" ||
                    value.GetProperty("operationId").GetString()!=operation ||
                    value.EnumerateObject().Count()!=2)
                    throw new IOException("Original stop did not emit exact pre-effect wait pulse.");
                evidence["ExactWaitPulse"]=true;
            }
            // Main is held while the original caller waits. Canonical must be
            // obtainable as a separate physical handle before we release Main.
            if(!overlap)
            {
                var contention=new OrdinaryContentionWait();
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        break;
                    }
                    catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                    {await contention.WaitAsync(token);}
                }
                evidence["PhysicalCanonicalReleasedWhileWaiting"]=true;
            }
            else
            {
                // The overlapping status transaction is different from the
                // original stop CAS. Do not construct a fixture lock cycle.
                try
                {
                    using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    throw new InvalidOperationException("The overlapping original status scope was no longer physically held.");
                }
                catch(IOException failure)when(FileSystemManager.IsSupportedConstructorSharingFailure(failure))
                {evidence["StopWaitedOriginalStatusCanonical"]=true;}
            }
            held.Position=0;var still=new byte[before.Length];held.ReadExactly(still);
            if(!still.AsSpan().SequenceEqual(before) || held.ReadByte()!=-1 ||
                Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(mainPath)!).Count()!=1 ||
                terminal.HasExited || running.IsCompleted || !transitions.IsEmpty)
                throw new IOException("Original stop crossed durable or physical-effect boundary while held.");
            evidence["OriginalRunningUnchangedWhileHeld"]=true;
            if(abandoned)
            {
                // Original peer EOF after a proven wait, before entry to the
                // first metadata-effect gate. Do not release the file yet.
                await peer!.DisposeAsync();peer=null;
                await Task.Delay(500,token);
                if(terminal.HasExited || !transitions.IsEmpty)throw new IOException("Cancelled stop advanced while held.");
            }
            held.Dispose();held=null;releaseStatus.TrySetResult();
            if(abandoned)
            {
                await Task.Delay(300,token);
                if(ReadRun()!=original || running.IsCompleted || terminal.HasExited || !transitions.IsEmpty)
                    throw new IOException("Abandoned original stop changed Running after release.");
                // A real fresh pin must still be usable, not merely stale
                // status reporting. Complete and join that exact operation.
                await using(var fresh=await GmMainOperationClient.OpenAsync(files,token,original.Identity))
                {
                    if(fresh.Identity!=original.Identity)throw new IOException("Fresh pin rebound original owner.");
                    await fresh.CompleteAsync(MainOperationOutcome.Completed,false);
                    if(!fresh.CloseObserved || fresh.TerminalClose?.Identity!=original.Identity)
                        throw new IOException("Fresh pin close not observed.");
                }
                evidence["AbandonedPeerHadNoLateEffect"]=true;
                evidence["FreshExactPinAfterCancellation"]=true;
                operation=Guid.NewGuid().ToString("N");
                reader=await SendStopAsync(endpoint,original.Identity,true,operation);
            }
            var response=legacy?await pendingReply!:await reader.ReadOriginalWithWaitAsync(operation,TimeSpan.FromSeconds(15),token);
            if(response is not {ValueKind:JsonValueKind.Object} ack || !ack.GetProperty("ok").GetBoolean())
                throw new IOException("Retained original scoped stop did not succeed: "+response);
            var final=ack.GetProperty("status");var proof=final.GetProperty("terminalStop");
            if(final.GetProperty("terminalRunId").GetString()!=original.Identity.RunId ||
                proof.GetProperty("identity").GetProperty("runId").GetString()!=original.Identity.RunId ||
                proof.GetProperty("identity").GetProperty("rootPid").GetInt32()!=terminal.Id ||
                proof.GetProperty("state").GetString()!="stopped-within-scope" ||
                !proof.GetProperty("cleanupComplete").GetBoolean() || proof.GetProperty("authorityRetained").GetBoolean())
                throw new IOException("Scoped stop lacks exact original terminal proof.");
            await peer!.DisposeAsync();peer=null;
            await terminal.WaitForExitAsync(token);
            if(await running.WaitAsync(token)!=0)throw new IOException("Original host did not settle.");
            var stopped=ReadRun();
            if(stopped.Identity!=original.Identity || stopped.Disposition!=GmSessionRunDisposition.Stopped ||
                stopped.StopEvidence?.Identity!=original.Identity ||
                !transitions.SequenceEqual(new[]{GmSessionRunDisposition.Stopping,GmSessionRunDisposition.Stopped}))
                throw new IOException("Original durable stop transitions were not exactly once.");
            evidence["SingleExactStop"]=true;evidence["Stopped"]=stopped;
            exit=0;
        }
        catch(Exception error){evidence["Failure"]=error.ToString();Console.Error.WriteLine(error);}
        finally
        {
            held?.Dispose();releaseStatus.TrySetResult();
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
