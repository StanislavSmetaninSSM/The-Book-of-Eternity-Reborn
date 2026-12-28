using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

// One original scoped shutdown over actual FIFO/native Main, with a genuine
// independent physical file holder and one fixture-only namespace replacement.
internal static class GmBridgeStopLockDriftScenario
{
    internal static async Task<int> RunAsync(string mode,string package,string output)
    {
        var evidence=new Dictionary<string,object?> { ["Mode"]=mode };
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token=deadline.Token;
        var launch=NeutralTerminalLaunch.Create(package,output);
        var root=Directory.GetParent(launch.Scratch)!.FullName;
        var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        var target=mode.EndsWith("-opening",StringComparison.Ordinal)
            ?files.CanonicalOpeningLockPath:files.CanonicalWriteLockPath;
        var displaced=target+".fixture-displaced";
        var replacementPath=target+".fixture-replacement";
        var transitions=new ConcurrentQueue<GmSessionRunDisposition>();
        var statusAtGate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStatus=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var metadataAdvanced=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed=0;var entered=0;var rootPid=0;var exit=1;
        bool replaced=false;
        BridgeHost? host=null;Task<int>? running=null;Stream? peer=null;
        Process? holder=null;Task<string>? holderError=null;
        GmSessionRunIdentity? monitored=null;
        GmSessionRunRecord ReadRun()=>GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
        async Task ReleaseHolderAsync(CancellationToken cleanup)
        {
            if(holder==null)return;
            if(!holder.HasExited)await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync(cleanup);
            if(holder.ExitCode!=0)throw new IOException("Independent holder failed: "+await holderError!);
            holder.Dispose();holder=null;
        }
        void RestoreExactFixture()
        {
            if(!replaced)return;
            File.Move(target,replacementPath);
            File.Move(displaced,target);
            replaced=false;
        }
        async Task<MainOperationReader> SendStopAsync(BridgeTransportEndpoint endpoint,GmSessionRunIdentity identity,string operation)
        {
            peer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
            await MainOperationReader.WriteAsync(peer,new { command="shutdown",rootKey=identity.RootKey,
                expectedMainIdentity=identity,waitForContention=true,operationId=operation },token);
            return new MainOperationReader(peer);
        }
        try
        {
            files.EnsureDirectoryStructure();
            host=new BridgeHost(launch.Scratch,"stop-lock-drift-"+Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            host.BeforeStatusPublication=async()=>
            {
                if(Volatile.Read(ref armed)==0||Interlocked.Exchange(ref entered,1)!=0)return;
                statusAtGate.TrySetResult();await releaseStatus.Task.ConfigureAwait(false);
            };
            host.ObserveMainHeldRoot=pid=>Volatile.Write(ref rootPid,pid);
            host.ObserveMainMetadata=stage=>
            {
                var identity=Volatile.Read(ref monitored);
                if(stage!=MainRunIoStage.Readback||identity==null)return;
                var record=ReadRun();
                if(record.Identity==identity&&record.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Stopped)
                {transitions.Enqueue(record.Disposition);metadataAdvanced.TrySetResult();}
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
            var original=ReadRun();Volatile.Write(ref monitored,original.Identity);
            var endpoint=BridgeTransportConnector.DecodeStatus(status);
            using var terminal=Process.GetProcessById(Volatile.Read(ref rootPid));
            if(original.Disposition!=GmSessionRunDisposition.Running||endpoint.Kind!="linux-fifo-v1"||terminal.HasExited)
                throw new IOException("Fixture requires actual Running Linux owner.");
            Volatile.Write(ref armed,1);
            var queued=await BridgeTransportConnector.RequestAsync(status,
                JsonSerializer.Serialize(new{command="setready",ready=false}),3000,token);
            using(var queuedReply=JsonDocument.Parse(queued))
                if(!queuedReply.RootElement.GetProperty("ok").GetBoolean())throw new IOException("Status refresh refused.");
            await statusAtGate.Task.WaitAsync(token);

            var bytes=File.ReadAllBytes(target);
            var originalIdentity=TrustedLocalFileScope.ProbeWithIdentity(target).Identity
                ??throw new IOException("Missing original physical fixture identity.");
            var start=new ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                target})start.ArgumentList.Add(arg);
            holder=Process.Start(start)??throw new IOException("Independent holder failed to start.");
            holderError=holder.StandardError.ReadToEndAsync();
            if(await holder.StandardOutput.ReadLineAsync().WaitAsync(token)!="held")throw new IOException("Holder handshake missing.");
            try { using var probe=new FileStream(target,FileMode.Open,FileAccess.ReadWrite,FileShare.None);throw new InvalidOperationException("Expected real sharing."); }
            catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
            {evidence["ExactConstructorSharing"]=true;}

            var firstOperation=Guid.NewGuid().ToString("N");
            var reader=await SendStopAsync(endpoint,original.Identity,firstOperation);
            var pulse=await reader.ReadAsync<JsonElement?>(token);
            if(pulse is not {ValueKind:JsonValueKind.Object} value ||
                value.GetProperty("state").GetString()!="bridge-contention-wait" ||
                value.GetProperty("operationId").GetString()!=firstOperation || value.EnumerateObject().Count()!=2)
                throw new IOException("Exact original stop did not wait: "+pulse);
            if(ReadRun()!=original||!transitions.IsEmpty||terminal.HasExited||holder.HasExited)
                throw new IOException("Original stopped or holder disappeared before replacement.");
            evidence["ExactWaitPulse"]=true;
            File.Move(target,displaced);
            File.WriteAllBytes(target,bytes);
            replaced=true;
            var newIdentity=TrustedLocalFileScope.ProbeWithIdentity(target).Identity;
            if(newIdentity==null||newIdentity==originalIdentity||
                TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity!=originalIdentity)
                throw new IOException("Fixture did not replace the occupied inode.");
            evidence["DistinctPhysicalIdentities"]=true;

            var responseTask=reader.ReadOriginalWithWaitAsync(firstOperation,TimeSpan.FromSeconds(15),token);
            var first=await Task.WhenAny(responseTask,metadataAdvanced.Task).WaitAsync(token);
            // RED must be recorded even if its already started stop drains
            // the gated original status publication before its reply.
            if(first==metadataAdvanced.Task)releaseStatus.TrySetResult();
            var response=await responseTask.WaitAsync(token);
            evidence["FirstReply"]=response;
            var advanced=!transitions.IsEmpty||ReadRun()!=original||terminal.HasExited;
            evidence["OriginalAdvancedWhileHeld"]=advanced;
            evidence["HolderStillAlive"]=!holder.HasExited;
            if(holder.HasExited||TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity!=originalIdentity||
                TrustedLocalFileScope.ProbeWithIdentity(target).Identity!=newIdentity||!File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes))
                throw new IOException("Physical fixture changed unexpectedly.");
            var explicitRefusal=response is {ValueKind:JsonValueKind.Object} refusal &&
                refusal.TryGetProperty("ok",out var ok)&&!ok.GetBoolean()&&
                refusal.TryGetProperty("error",out var message)&&
                message.GetString()?.Contains("occupied original file identity changed",StringComparison.Ordinal)==true;
            evidence["ExactIdentityRefusal"]=explicitRefusal;
            await peer!.DisposeAsync();peer=null;
            await ReleaseHolderAsync(token);RestoreExactFixture();
            releaseStatus.TrySetResult();
            if(advanced||!explicitRefusal)
            {
                // The first stop may have committed. Never issue another
                // command to compensate for an observed or ambiguous effect.
                if(advanced)
                {
                    await terminal.WaitForExitAsync(token);
                    evidence["HostExit"]=await running.WaitAsync(token);
                }
                throw new IOException("Original scoped stop did not refuse changed occupied lock before effect.");
            }
            if(!transitions.IsEmpty||ReadRun()!=original||terminal.HasExited||running.IsCompleted)
                throw new IOException("Original failed stop changed the live owner.");
            evidence["OriginalRunningPreserved"]=true;
            // Distinct cleanup request, only after the first was explicitly
            // refused before its metadata boundary and original inode restored.
            var cleanupOperation=Guid.NewGuid().ToString("N");
            reader=await SendStopAsync(endpoint,original.Identity,cleanupOperation);
            var cleanupReply=await reader.ReadOriginalWithWaitAsync(cleanupOperation,TimeSpan.FromSeconds(15),token);
            if(cleanupReply is not {ValueKind:JsonValueKind.Object} ack||!ack.GetProperty("ok").GetBoolean())
                throw new IOException("Distinct cleanup stop failed: "+cleanupReply);
            await peer!.DisposeAsync();peer=null;
            await terminal.WaitForExitAsync(token);
            if(await running.WaitAsync(token)!=0)throw new IOException("Host cleanup failed.");
            var stopped=ReadRun();
            if(stopped.Identity!=original.Identity||stopped.Disposition!=GmSessionRunDisposition.Stopped||
                !transitions.SequenceEqual(new[]{GmSessionRunDisposition.Stopping,GmSessionRunDisposition.Stopped}))
                throw new IOException("Cleanup stop was not a single exact transition.");
            evidence["DistinctCleanupStop"]=true;exit=0;
        }
        catch(Exception failure){evidence["Failure"]=failure.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            releaseStatus.TrySetResult();
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try{await ReleaseHolderAsync(cleanup.Token);RestoreExactFixture();}catch(Exception failure)
            {evidence["FixtureCleanupFailure"]=failure.ToString();exit=1;}
            if(peer!=null)try{await peer.DisposeAsync();}catch(Exception failure){evidence["PeerFailure"]=failure.ToString();exit=1;}
            if(host!=null)try{await Task.Run(host.Dispose).WaitAsync(cleanup.Token);}catch(Exception failure){evidence["DisposeFailure"]=failure.ToString();exit=1;}
            if(running!=null)try{evidence["HostExit"]=await running.WaitAsync(cleanup.Token);}catch(Exception failure){evidence["HostFailure"]=failure.ToString();exit=1;}
            evidence["Success"]=exit==0;
            await File.WriteAllTextAsync(Path.Combine(output,"scenario.json"),JsonSerializer.Serialize(evidence));
        }
        return exit;
    }
}
