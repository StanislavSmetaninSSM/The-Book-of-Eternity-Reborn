using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

// Production Main, published player layout and actual observed FIFO, not
// ConfigureNeutral (which lacks the retained durable worker registration).
internal static partial class ProductionReadyWorkerLedgerScenario
{
    internal static async Task<int> RunAsync(string folder,bool cancelBeforeReady=false,bool stress=false,string? stopDrainMode=null)
    {
        var root=Path.Combine(folder,"root");
        var session=Path.Combine(root,"game_session");
        var evidence=new Dictionary<string,object?>();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(stress?240:80));
        var oldNonce=Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable);
        Environment.SetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable,Guid.NewGuid().ToString("N"));
        var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
        var host=new BridgeHost(session,"production-ready-"+Guid.NewGuid().ToString("N"));
        var running=host.RunAsync();
        GmSessionRunRecord? original=null;string? status=null;var success=false;var stopAttempted=false;
        try
        {
            while(status==null)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if(running.IsCompleted)throw new IOException("Production host ended before original Running.");
                var candidate=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",deadline.Token);
                if(candidate!=null)
                {
                    using var data=JsonDocument.Parse(candidate);
                    if(data.RootElement.TryGetProperty("terminalRunId",out var id)&&id.ValueKind==JsonValueKind.String)
                    {
                        var record=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)
                            ??throw new IOException("Original Main record absent."));
                        if(record.Disposition==GmSessionRunDisposition.Running&&id.GetString()==record.Identity.RunId)
                        { original=record;status=candidate; }
                    }
                }
                if(status==null)await Task.Delay(20,deadline.Token);
            }
            var endpoint=BridgeTransportConnector.DecodeStatus(status);
            if(endpoint.Kind!="linux-fifo-v1")throw new IOException("Expected actual original production FIFO transport.");
            evidence["ActualEndpoint"]=endpoint;
            evidence["OriginalRunning"]=original;
            var target=new WorkerLedgerTarget(root);
            var prior=await GmWorkerRunLedger.ObserveAsync(target,deadline.Token);
            if(prior.Kind!=WorkerRunObservationKind.Quiescent||prior.Entries.Count!=0||!Directory.Exists(target.DirectoryPath))
                throw new IOException("Production Main did not establish its actual quiescent worker ledger.");
            evidence["OriginalQuiescentWorkerLedger"]=prior;
            if(stopDrainMode!=null)
            {
                stopAttempted=true;
                await VerifyScopedActivePinDrainAsync(status,original!,root,evidence,deadline.Token,stopDrainMode=="loss");
                if(stopDrainMode!="loss"&&await running.WaitAsync(TimeSpan.FromSeconds(10))!=0)
                    throw new IOException("Original negotiated production host did not exit normally.");
                success=true;
            }
            else
            {
                if(cancelBeforeReady)
                    await VerifyCancelledReadyAsync(files,folder,original!,prior,evidence,deadline.Token,stress?75:2);
                else
                    await GmBridgeConsumerScenarioDriver.VerifyHeldReadySuccessAsync(files,status,session,folder,folder,original!,evidence,
                        deadline.Token,overlapMainRecord:true,shippedClient:Path.Combine(folder,"ship/BookOfEternityClient"),recordHoldSeconds:stress?75:13);
                var after=await GmWorkerRunLedger.ObserveAsync(target,deadline.Token);
                if(after.Kind!=WorkerRunObservationKind.Quiescent||after.Entries.Count!=0||after.Sequence!=prior.Sequence||after.EpochHighWater!=prior.EpochHighWater)
                    throw new IOException("Original worker ledger changed during Ready/append.");
                evidence["OriginalQuiescentLedgerPreserved"]=true;
                success=true;
            }
        }
        catch(Exception failure){evidence["Failure"]=failure.ToString();}
        finally
        {
            if(original!=null&&status!=null&&!stopAttempted)
            {
                try
                {
                    var response=await BridgeTransportConnector.RequestAsync(status,JsonSerializer.Serialize(new{
                        command="shutdown",rootKey=original.Identity.RootKey,expectedMainIdentity=original.Identity}),
                        15000,CancellationToken.None);
                    using var ack=JsonDocument.Parse(response);
                    evidence["OriginalShutdownAck"]=ack.RootElement.Clone();
                    if(!ack.RootElement.GetProperty("ok").GetBoolean()||
                        !ack.RootElement.GetProperty("status").TryGetProperty("terminalStop",out var proof)||proof.ValueKind!=JsonValueKind.Object||
                        proof.GetProperty("identity").GetProperty("runId").GetString()!=original.Identity.RunId||
                        proof.GetProperty("state").GetString()!="stopped-within-scope"||
                        !proof.GetProperty("cleanupComplete").GetBoolean()||proof.GetProperty("authorityRetained").GetBoolean())
                        throw new IOException("Original production stop not confirmed.");
                    if(await running.WaitAsync(TimeSpan.FromSeconds(5))!=0)throw new IOException("Production host exit failed.");
                    var stopped=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)??throw new IOException("Stopped record absent."));
                    if(stopped.Identity!=original.Identity||stopped.Disposition!=GmSessionRunDisposition.Stopped||
                        stopped.StopEvidence?.Identity!=original.Identity||stopped.StopEvidence.Kind!=GmSessionRunStopKind.OwnedScopeEmpty)
                        throw new IOException("Original durable stop evidence absent.");
                    evidence["OriginalStopped"]=stopped;
                }
                catch(Exception failure){evidence["CleanupFailure"]=failure.ToString();success=false;}
            }
            if(stopDrainMode=="loss"&&success&&original!=null&&evidence.TryGetValue("OriginalLossRefused",out var refused)&&refused is true)
            {
                try{await CleanDeliberatelyLostPinFixtureAsync(host,running,original,root,evidence);}
                catch(Exception failure){evidence["LossFixtureCleanupFailure"]=failure.ToString();success=false;}
            }
            else
            {
                try{host.Dispose();}
                catch(Exception failure){evidence["DisposeFailure"]=failure.ToString();success=false;}
                try{await running.WaitAsync(TimeSpan.FromSeconds(5));}
                catch(Exception failure){evidence["JoinFailure"]=failure.ToString();success=false;}
            }
            Environment.SetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable,oldNonce);
            evidence["Success"]=success;
            await File.WriteAllTextAsync(Path.Combine(folder,"scenario.json"),JsonSerializer.Serialize(evidence));
        }
        return success?0:1;
    }
}
