using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static class GmBridgeSettledRecordCasScenario
{
    internal static async Task<int> RunAsync(string mode,string package,string output)
    {
        var abandoned=mode=="terminal-main-settled-cas-abandoned";
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token=deadline.Token;var evidence=new Dictionary<string,object?> { ["Mode"]=mode };
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transitions=new ConcurrentQueue<GmSessionRunDisposition>();
        var launch=NeutralTerminalLaunch.Create(package,output);
        var root=Directory.GetParent(launch.Scratch)!.FullName;
        var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        var mainPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
        BridgeHost? host=null;Task<int>? running=null;Stream? peer=null;FileStream? held=null;
        GmSessionRunRecord? stopping=null;byte[]? stoppingBytes=null;
        int nativeStarts=0,pid=0,holds=0,exit=1;
        GmSessionRunRecord ReadRun()=>GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
        try
        {
            files.EnsureDirectoryStructure();
            host=new BridgeHost(launch.Scratch,"settled-record-cas-"+Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            host.ObserveMainHeldRoot=actual=>
            {
                if(Interlocked.Increment(ref nativeStarts)!=1)throw new IOException("Unexpected second native start.");
                pid=actual;
            };
            host.ObserveMainMetadata=stage=>
            {
                if(stage!=MainRunIoStage.Readback)return;
                var current=ReadRun();
                if(current.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Stopped)
                    transitions.Enqueue(current.Disposition);
                if(current.Disposition!=GmSessionRunDisposition.Stopping || Interlocked.Increment(ref holds)!=1)return;
                stopping=current;stoppingBytes=File.ReadAllBytes(mainPath);
                held=new FileStream(mainPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                try
                {
                    using var probe=new FileStream(mainPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    throw new InvalidOperationException("Expected actual settled CAS record sharing violation.");
                }
                catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                {evidence["ExactConstructorSharing"]=true;}
                entered.TrySetResult();
            };
            running=host.RunAsync();
            string? status=null;
            while(status==null)
            {
                token.ThrowIfCancellationRequested();
                if(running.IsCompleted)throw new IOException("Host ended before original Running.");
                status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",token);
                if(status==null)await Task.Delay(20,token);
            }
            var original=ReadRun();var endpoint=BridgeTransportConnector.DecodeStatus(status);
            using var terminal=Process.GetProcessById(pid);
            if(original.Disposition!=GmSessionRunDisposition.Running || endpoint.Kind!="linux-fifo-v1" || terminal.HasExited)
                throw new IOException("Fixture requires actual original Running.");
            evidence["Original"]=original.Identity;
            peer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
            var operation=Guid.NewGuid().ToString("N");
            await MainOperationReader.WriteAsync(peer,new{command="shutdown",rootKey=original.Identity.RootKey,
                expectedMainIdentity=original.Identity,waitForContention=true,operationId=operation},token);
            var reader=new MainOperationReader(peer);
            await entered.Task.WaitAsync(token);
            await terminal.WaitForExitAsync(token); // irreversible native effect has already happened
            var progress=await reader.ReadAsync<JsonElement?>(token);
            if(progress is not {ValueKind:JsonValueKind.Object} pulse ||
                pulse.GetProperty("state").GetString()!="bridge-contention-wait" ||
                pulse.GetProperty("operationId").GetString()!=operation || pulse.EnumerateObject().Count()!=2)
                throw new IOException("Original peer did not retain committed stop wait.");
            evidence["ExactPostcommitPulseAndNativeExit"]=true;
            while(true)
            {
                token.ThrowIfCancellationRequested();
                if(running.IsCompleted)throw new IOException("Host ended before retained settled-stop publication.");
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
            held!.Position=0;var still=new byte[stoppingBytes!.Length];held.ReadExactly(still);
            if(!still.AsSpan().SequenceEqual(stoppingBytes) || held.ReadByte()!=-1 ||
                stopping?.Identity!=original.Identity || !transitions.SequenceEqual(new[]{GmSessionRunDisposition.Stopping}) ||
                Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(mainPath)!).Count()!=1 || running.IsCompleted)
                throw new IOException("Original Stopping changed before holder release.");
            evidence["ExactStoppingRetained"]=true;
            if(abandoned)
            {
                // Peer disappears after the already durable Stopping and actual
                // root exit, the opposite side of the stop cancellation gate.
                await peer.DisposeAsync();peer=null;
                await Task.Delay(300,token);
                if(running.IsCompleted || !transitions.SequenceEqual(new[]{GmSessionRunDisposition.Stopping}))
                    throw new IOException("Original committed stop abandoned or published through hold.");
            }
            held.Dispose();held=null;
            if(!abandoned)
            {
                var response=await reader.ReadOriginalWithWaitAsync(operation,TimeSpan.FromSeconds(15),token);
                if(response is not {ValueKind:JsonValueKind.Object} ack || !ack.GetProperty("ok").GetBoolean())
                    throw new IOException("Original stop receipt failed after release: "+response);
                var final=ack.GetProperty("status");var proof=final.GetProperty("terminalStop");
                if(final.GetProperty("terminalRunId").GetString()!=original.Identity.RunId ||
                    proof.GetProperty("identity").GetProperty("runId").GetString()!=original.Identity.RunId ||
                    proof.GetProperty("identity").GetProperty("rootPid").GetInt32()!=pid ||
                    proof.GetProperty("state").GetString()!="stopped-within-scope" ||
                    !proof.GetProperty("cleanupComplete").GetBoolean() || proof.GetProperty("authorityRetained").GetBoolean())
                    throw new IOException("Original stop receipt lacks exact physical proof.");
                evidence["SamePeerExactReceipt"]=true;
                await peer!.DisposeAsync();peer=null;
            }
            // In the abandoned row there is deliberately no second stop.
            if(await running.WaitAsync(token)!=0)throw new IOException("Host did not settle original committed stop.");
            var stopped=ReadRun();
            if(stopped.Identity!=original.Identity || stopped.Disposition!=GmSessionRunDisposition.Stopped ||
                stopped.StopEvidence?.Identity!=original.Identity || Volatile.Read(ref nativeStarts)!=1 ||
                !transitions.SequenceEqual(new[]{GmSessionRunDisposition.Stopping,GmSessionRunDisposition.Stopped}))
                throw new IOException("Original durable stop not exactly settled.");
            evidence["SameOriginalSettled"]=true;
            if(abandoned)evidence["AbandonedCommittedPeerSettledWithoutReplay"]=true;
            evidence["Stopped"]=stopped;exit=0;
        }
        catch(Exception error){evidence["Failure"]=error.ToString();Console.Error.WriteLine(error);}
        finally
        {
            held?.Dispose();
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
