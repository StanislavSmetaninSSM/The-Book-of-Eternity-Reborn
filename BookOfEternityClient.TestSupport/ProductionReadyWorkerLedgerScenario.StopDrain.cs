using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;
using BookOfEternityGMBridge;

namespace BookOfEternityClient.Tests;

internal static partial class ProductionReadyWorkerLedgerScenario
{
    // Real production original Main, its actual FIFO, two original concurrent
    // operations. No fabricated pin, replacement stop or second command.
    private static async Task VerifyScopedActivePinDrainAsync(string status,GmSessionRunRecord original,
        string root,Dictionary<string,object?> evidence,CancellationToken token,bool losePin)
    {
        var endpoint=BridgeTransportConnector.DecodeStatus(status);
        await using var pin=await BridgeTransportConnector.ConnectAsync(endpoint,token);
        var pinReader=new MainOperationReader(pin);
        var operation=Guid.NewGuid().ToString("N");
        await MainOperationReader.WriteAsync(pin,new{command="beginMainOperation",rootKey=root,operationId=operation,expectedMainIdentity=original.Identity},token);
        var grant=await pinReader.ReadAsync<MainOperationReply>(token)??throw new IOException("No original active-drain grant.");
        if(!grant.Ok||grant.State!=MainOperationState.PreparedGrant||grant.Identity!=original.Identity||grant.OperationId!=operation||
            !Guid.TryParseExact(grant.PinId,"N",out _)||!Guid.TryParseExact(grant.CloseId,"N",out _))
            throw new IOException("Original active-drain grant differs.");
        await MainOperationReader.WriteAsync(pin,new MainOperationFrame{Command="activateMainOperation",PinId=grant.PinId,CloseId=grant.CloseId,OperationId=operation,Identity=original.Identity},token);
        if(await pinReader.ReadAsync<MainOperationReply>(token)!=(grant with{State=MainOperationState.Active}))
            throw new IOException("Original active-drain pin never activated.");
        evidence["ActiveOriginalPin"]=grant with{State=MainOperationState.Active};
        var close=new MainOperationClose(grant.PinId!,grant.CloseId!,operation,original.Identity,MainOperationOutcome.Completed,false);
        var pinSettled=false;
        async Task CloseOriginalAsync()
        {
            await MainOperationReader.WriteAsync(pin,new MainOperationFrame{Command="closeMainOperation",Close=close},token);
            if(await pinReader.ReadAsync<MainOperationReply>(token)!=(grant with{State=MainOperationState.ClosedObserved}))
                throw new IOException("Original held pin close was not observed.");
            pinSettled=true;
            evidence["OriginalPinClose"]=close;
        }
        try
        {
            await using var stopPeer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
            var stopReader=new MainOperationReader(stopPeer);
            var stopOperation=Guid.NewGuid().ToString("N");
            await MainOperationReader.WriteAsync(stopPeer,new{command="shutdown",rootKey=root,expectedMainIdentity=original.Identity,
                operationId=stopOperation,waitForContention=true},token);
            evidence["OriginalStopOperation"]=stopOperation;
            var holdSeconds=losePin?13:75;
            Stopwatch? held=null;
            var observations=0;
            double last=0,maxGap=0;
            while(held==null||held.Elapsed<TimeSpan.FromSeconds(holdSeconds))
            {
                using var quiet=CancellationTokenSource.CreateLinkedTokenSource(token);
                quiet.CancelAfter(TimeSpan.FromSeconds(9));
                var frame=await stopReader.ReadAsync<JsonElement?>(quiet.Token)
                    ??throw new IOException("Original scoped stop stream ended while active pin was retained.");
                if(!frame.TryGetProperty("state",out var state)||state.GetString()!="bridge-contention-wait")
                {
                    evidence["PrematureStopReply"]=frame;
                    throw new IOException("Original scoped shutdown returned before release of its active pin.");
                }
                if(frame.EnumerateObject().Count()!=2||frame.GetProperty("operationId").GetString()!=stopOperation)
                    throw new IOException("Original scoped stop progress identity changed.");
                if(held==null)
                {
                    var record=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)??throw new IOException("Original stop record absent."));
                    if(record.Identity!=original.Identity)throw new IOException("Original stop identity changed.");
                    if(record.Disposition==GmSessionRunDisposition.Stopping&&record.StopEvidence==null)
                    {
                        evidence["OriginalStoppingWhileActive"]=record;
                        held=Stopwatch.StartNew();
                    }
                }
                if(held!=null)
                {
                    var now=held.Elapsed.TotalSeconds;
                    maxGap=Math.Max(maxGap,now-last);
                    last=now;observations++;
                }
            }
            if(observations<holdSeconds/4||last<holdSeconds||maxGap>=9)
                throw new IOException("Actual negotiated progress was not continuous while original pin was active.");
            evidence["ActiveHoldSeconds"]=held!.Elapsed.TotalSeconds;
            evidence["ProgressObservations"]=observations;
            evidence["MaximumProgressGapSeconds"]=maxGap;
            if(losePin)
            {
                await pin.DisposeAsync();
                pinSettled=true;
                evidence["OriginalActiveConnectionLost"]=true;
            }
            else await CloseOriginalAsync();
            var reply=await stopReader.ReadOriginalWithWaitAsync(stopOperation,TimeSpan.FromSeconds(9),token,int.MaxValue)
                ??throw new IOException("Original scoped stop has no final receipt.");
            evidence["OriginalShutdownAck"]=reply;
            var final=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)??throw new IOException("Original final record absent."));
            evidence["OriginalFinalRecord"]=final;
            if(final.Identity!=original.Identity)throw new IOException("Original stop changed durable identity.");
            if(losePin)
            {
                if(reply.GetProperty("ok").GetBoolean()||reply.GetProperty("error").GetString()!="Original active pin drain is unresolved."||
                    final.Disposition is not (GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain)||final.StopEvidence!=null)
                    throw new IOException("A lost active pin incorrectly granted logical retirement.");
                evidence["OriginalLossRefused"]=true;
                return;
            }
            var proof=reply.GetProperty("status").GetProperty("terminalStop");
            if(!reply.GetProperty("ok").GetBoolean()||proof.GetProperty("identity").GetProperty("runId").GetString()!=original.Identity.RunId||
                proof.GetProperty("state").GetString()!="stopped-within-scope"||!proof.GetProperty("cleanupComplete").GetBoolean()||
                proof.GetProperty("authorityRetained").GetBoolean()||final.Disposition!=GmSessionRunDisposition.Stopped||
                final.StopEvidence?.Identity!=original.Identity||final.StopEvidence.Kind!=GmSessionRunStopKind.OwnedScopeEmpty)
                throw new IOException("Original scoped stop did not retire once after exact pin closed.");
            evidence["OriginalStopped"]=final;
        }
        finally
        {
            // RED may return an early negative receipt. Still retire this exact
            // originally activated pin, not a substitute pin or second stop.
            if(!pinSettled)
                try{await CloseOriginalAsync();}
                catch(Exception failure){evidence["OriginalPinCleanupFailure"]=failure.ToString();}
        }
    }

    // Only this deliberate peer-loss control is permitted to physically tear
    // down its otherwise retained disposable terminal after proving the real
    // negative logical receipt. This is not a second bridge stop, pin closure,
    // or successful game stop; the original durable refusal must survive.
    private static async Task CleanDeliberatelyLostPinFixtureAsync(BridgeHost host,Task<int> running,
        GmSessionRunRecord original,string root,Dictionary<string,object?> evidence)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var terminal=typeof(BridgeHost).GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)?.GetValue(host) as IOwnedTerminalSession
            ??throw new IOException("Retained original fixture terminal absent after loss refusal.");
        if(terminal.Identity.RunId!=original.Identity.RunId)throw new IOException("Refused fixture no longer owns its exact original terminal.");
        var proof=await terminal.StopAndObserveAsync(CancellationToken.None).WaitAsync(deadline.Token);
        if(proof.Identity!=terminal.Identity||proof.State!=GmWorkerStopState.StoppedWithinScope||!proof.CleanupComplete||proof.AuthorityRetained)
            throw new IOException("Independent physical fixture teardown unconfirmed.");
        evidence["IndependentPhysicalFixtureTeardown"]=proof;
        bool ExpectedLogicalRefusal(Exception failure)
        {
            if(failure is AggregateException aggregate)return aggregate.Flatten().InnerExceptions.All(ExpectedLogicalRefusal);
            var report=GmSessionRunCoordinator.GetStopFailureReport(failure);
            return report?.OriginalOwnerIdentity==original.Identity&&report.FirstFailure?.Stage=="pin_drain_unresolved"&&
                report.FirstFailure.State?.Pins==1&&report.FirstFailure.State.PinDrainCompleted==false;
        }
        async Task ObserveTeardown(Task task,string label)
        {
            try{await task.WaitAsync(deadline.Token);}
            catch(Exception failure)
            {
                if(!task.IsFaulted||!ExpectedLogicalRefusal(failure))throw;
                evidence[label+"ExpectedLogicalRefusal"]=failure.GetType().Name;
            }
            if(!task.IsCompleted)throw new IOException("Original fixture teardown task did not settle.");
        }
        await ObserveTeardown(Task.Run(host.Dispose),"FixtureDispose");
        await ObserveTeardown(running,"FixtureHostJoin");
        var retained=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)??throw new IOException("Lost original durable record absent after fixture cleanup."));
        if(retained.Identity!=original.Identity||retained.Disposition is not (GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain)||retained.StopEvidence!=null)
            throw new IOException("Fixture-only physical teardown minted logical retirement.");
        evidence["OriginalLogicalRefusalRetainedAfterFixtureCleanup"]=retained;
    }
}
