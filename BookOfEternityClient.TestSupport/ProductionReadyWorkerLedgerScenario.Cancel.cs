using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;

namespace BookOfEternityClient.Tests;

internal static partial class ProductionReadyWorkerLedgerScenario
{
    // One actual queued explicit Cancelled close while the original Active
    // helper is waiting on the production Main record. The original managed
    // protocol writes its late Ready and close acknowledgement, never a body.
    private static async Task VerifyCancelledReadyAsync(FileSystemManager files,string folder,
        GmSessionRunRecord original,WorkerLedgerObservation prior,
        Dictionary<string,object?> evidence,CancellationToken token,int cancelHoldSeconds)
    {
        var holderEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseHolder=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeMarker=new TaskCompletionSource<MainOperationReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var busyMarker=new TaskCompletionSource<MainOperationReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var marks=new ConcurrentQueue<JsonElement>();
        var nonce=Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable);
        var recordPath=Path.Combine(files.BasePath,".boe_runtime","gm-runs","main.json");
        var markerPath=files.ResolvePath("game_state/control/ready_wait_probe.txt");
        MainOperationClose? holderClose=null;bool holderObserved=false;
        var holding=SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>{
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
            holderEntered.TrySetResult();await releaseHolder.Task;return true;
        },observeOriginalClose:(close,observed,remote)=>{holderClose=close;holderObserved=observed&&remote;});
        Process? child=null;Task? errors=null;
        try
        {
            await Task.WhenAny(holderEntered.Task,holding).WaitAsync(token);
            if(!holderEntered.Task.IsCompletedSuccessfully){await holding;throw new IOException("Original canonical holder absent.");}
            var start=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=folder};
            foreach(var arg in new[]{Path.Combine(folder,"ship/BookOfEternityClient/BookOfEternityClient.dll"),"--gm-main-operation","--root",files.BasePath,"--ready-wait"})
                start.ArgumentList.Add(arg);
            child=Process.Start(start)??throw new IOException("Original external managed helper absent.");
            errors=ReadErrorsAsync(child);
            var reader=new MainOperationReader(child.StandardOutput.BaseStream);
            async Task<JsonElement> Read() => await reader.ReadAsync<JsonElement?>(token)
                ??throw new IOException("Original managed Ready transport ended.");
            bool IsWait(JsonElement row)=>row.ValueKind==JsonValueKind.Object&&
                row.GetProperty("state").GetString()=="current-generation-wait"&&row.GetProperty("sequence").GetInt64()==0&&
                row.EnumerateObject().Count()==2;
            if(!IsWait(await Read()))throw new IOException("Expected original sequence-0 current-generation wait.");
            var active=await activeMarker.Task.WaitAsync(token);
            if(!active.Ok||active.State!=MainOperationState.Active||active.Identity!=original.Identity)
                throw new IOException("Original production Active grant not witnessed.");
            var record=File.ReadAllBytes(recordPath);
            if(GmSessionRunRecordCodec.Decode(record)!=original)throw new IOException("Original Main record changed before hold.");
            using(var held=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                bool sharing=false;
                try{using var probe=new FileStream(recordPath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
                catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)){sharing=true;}
                if(!sharing)throw new IOException("Expected exact physical shared Main record.");
                var busy=await busyMarker.Task.WaitAsync(token);
                if(busy!=active)throw new IOException("Observed Main sharing did not retain the actual original Active grant.");
                if(!IsWait(await Read()))throw new IOException("Observer-backed progress missing during original held record.");
                releaseHolder.TrySetResult();
                // This is the one allowed original pre-Ready input. No body
                // command and no replacement reader/connection are sent.
                await MainOperationReader.WriteAsync(child.StandardInput.BaseStream,new{sequence=1,action="close",outcome=MainOperationOutcome.Cancelled},token);
                evidence["OriginalExplicitCancellationSent"]=true;
                if(cancelHoldSeconds==2)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2),token);
                    if(!IsWait(await Read()))throw new IOException("Original waiting helper stopped progress or returned Ready before release.");
                }
                else
                {
                    var heldAfterCancel=Stopwatch.StartNew();
                    var progress=0;
                    double previous=0,first=-1,maxGap=0;
                    while(heldAfterCancel.Elapsed<TimeSpan.FromSeconds(cancelHoldSeconds))
                    {
                        // Independent oracle: one original frame reader and a
                        // real per-frame bound below the PowerShell 10 s quiet
                        // budget. An early burst cannot mask a later silence.
                        // Never read again if this single frame read expires.
                        using var quiet=CancellationTokenSource.CreateLinkedTokenSource(token);
                        quiet.CancelAfter(TimeSpan.FromSeconds(9));
                        var frame=await reader.ReadAsync<JsonElement?>(quiet.Token)
                            ??throw new IOException("Original cancelled helper progress stream ended.");
                        var at=heldAfterCancel.Elapsed.TotalSeconds;
                        maxGap=Math.Max(maxGap,at-previous);previous=at;
                        if(first<0)first=at;
                        if(!IsWait(frame))
                            throw new IOException("Original cancelled helper left its wait while exact record remained held.");
                        progress++;
                        if(child.HasExited||File.Exists(markerPath))
                            throw new IOException("Cancelled original helper completed or applied body during prolonged hold.");
                    }
                    evidence["StressCancellationHeldAfterSendSeconds"]=heldAfterCancel.Elapsed.TotalSeconds;
                    evidence["StressCancellationProgressCount"]=progress;
                    evidence["StressCancellationFirstProgressSeconds"]=first;
                    evidence["StressCancellationLastProgressSeconds"]=previous;
                    evidence["StressCancellationMaxProgressGapSeconds"]=maxGap;
                    if(progress<cancelHoldSeconds/4||first<0||first>=9||maxGap>=9||
                        previous-first<cancelHoldSeconds-9)
                        throw new IOException("Continuous original progress not demonstrated during long cancellation hold.");
                }
                if(child.HasExited||File.Exists(markerPath))throw new IOException("Original body or helper ended while record held.");
                held.Position=0;var retained=new byte[record.Length];held.ReadExactly(retained);
                if(held.ReadByte()!=-1||!record.SequenceEqual(retained))throw new IOException("Original Main record changed under holder.");
                evidence["OriginalCancellationDuringExactRecordHold"]=true;
            }
            var recordReleasedUtc=DateTimeOffset.UtcNow;
            await holding.WaitAsync(token);
            JsonElement ready;
            do{ready=await Read();}while(IsWait(ready));
            if(!ready.GetProperty("ok").GetBoolean()||ready.GetProperty("state").GetString()!="active"||
                ready.GetProperty("sequence").GetInt64()!=0)throw new IOException("Original late Ready absent.");
            var projection=JsonSerializer.Deserialize<MainOperationClose>(ready.GetProperty("originalClose"),MainOperationReader.Json)
                ??throw new IOException("Original late projection absent.");
            if(projection.Identity!=active.Identity||projection.PinId!=active.PinId||projection.CloseId!=active.CloseId||
                projection.OperationId!=active.OperationId||projection.Outcome!=MainOperationOutcome.Completed||projection.ClosingFailed)
                throw new IOException("Original late Ready changed pin/identity.");
            var reply=await Read();
            var terminal=JsonSerializer.Deserialize<MainOperationClose>(reply.GetProperty("terminalClose"),MainOperationReader.Json);
            if(!reply.GetProperty("ok").GetBoolean()||reply.GetProperty("state").GetString()!="closed-observed"||
                reply.GetProperty("sequence").GetInt64()!=1||!reply.GetProperty("closeObserved").GetBoolean()||
                reply.GetProperty("effectiveOutcome").GetInt32()!=(int)MainOperationOutcome.Cancelled||
                reply.GetProperty("continuationFailed").GetBoolean()||
                terminal!=(projection with{Outcome=MainOperationOutcome.Cancelled}))
                throw new IOException("Original cancelled close was not confirmed.");
            child.StandardInput.Close();
            await child.WaitForExitAsync(token);await errors.WaitAsync(token);
            if(child.ExitCode!=0||(await reader.ReadAsync<JsonElement?>(token))!=null||
                marks.Count(m=>m.GetProperty("Stage").GetString()=="active-received")!=1||
                File.Exists(markerPath)||!holderObserved||holderClose?.Identity!=original.Identity||
                holderClose.PinId==projection.PinId)
                throw new IOException("Original cancelled helper retained body, grant or uncertain close.");
            if(cancelHoldSeconds>2)
            {
                var emitted=marks.Where(m=>m.GetProperty("Stage").GetString()=="helper-ready-written").ToArray();
                if(emitted.Length!=1||emitted[0].GetProperty("ObservedAtUtc").GetDateTimeOffset()<recordReleasedUtc||
                    JsonSerializer.Deserialize<MainOperationClose>(emitted[0].GetProperty("OriginalClose"),MainOperationReader.Json)!=projection)
                    throw new IOException("Original managed Ready emission did not join the actual record release and same projection.");
                evidence["StressRecordReleasedUtc"]=recordReleasedUtc;
                evidence["StressReadyEmittedUtc"]=emitted[0].GetProperty("ObservedAtUtc").GetDateTimeOffset();
            }
            if(!record.SequenceEqual(File.ReadAllBytes(recordPath)))
                throw new IOException("Original cancelled helper changed Running record.");
            var after=await GmWorkerRunLedger.ObserveAsync(new(files.BasePath),token);
            if(after.Kind!=WorkerRunObservationKind.Quiescent||after.Entries.Count!=0||after.Sequence!=prior.Sequence||after.EpochHighWater!=prior.EpochHighWater)
                throw new IOException("Original cancelled helper changed worker authority.");
            evidence["OriginalCancelledLateReadyAndClose"]=terminal;
            evidence["OriginalCancellationBodyAbsent"]=true;
            evidence["OriginalCancellationSingleActive"]=true;
        }
        finally
        {
            releaseHolder.TrySetResult();
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(12));
            await holding.WaitAsync(cleanup.Token);
            if(child!=null)
            {
                try{if(!child.HasExited)child.Kill(entireProcessTree:true);}
                finally{await child.WaitForExitAsync(cleanup.Token);}
                if(errors!=null)await errors.WaitAsync(cleanup.Token);
                child.Dispose();
            }
        }

        async Task ReadErrorsAsync(Process actual)
        {
            await using var log=File.Create(Path.Combine(folder,"production-ready-cancel.stderr.log"));
            await using var writer=new StreamWriter(log);
            while(await actual.StandardError.ReadLineAsync() is { } line)
            {
                await writer.WriteLineAsync(line);
                const string prefix="BOE_MAIN_OPERATION_MARKER ";
                if(!line.StartsWith(prefix,StringComparison.Ordinal))continue;
                using var doc=JsonDocument.Parse(line[prefix.Length..]);var row=doc.RootElement;
                if(row.GetProperty("Nonce").GetString()!=nonce||row.GetProperty("ProcessId").GetInt32()!=actual.Id)
                    throw new IOException("Original managed Ready marker changed PID/nonce.");
                marks.Enqueue(row.Clone());
                var stage=row.GetProperty("Stage").GetString();
                if(stage is not ("active-received" or "main-record-busy-observer-present"))continue;
                var grant=JsonSerializer.Deserialize<MainOperationReply>(row.GetProperty("OriginalPin"),MainOperationReader.Json)
                    ??throw new IOException("Original marked Active grant absent.");
                if(stage=="active-received")activeMarker.TrySetResult(grant);
                else busyMarker.TrySetResult(grant);
            }
        }
    }
}
