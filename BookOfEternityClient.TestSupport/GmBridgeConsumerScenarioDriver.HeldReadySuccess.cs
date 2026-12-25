using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Tests;
internal static partial class GmBridgeConsumerScenarioDriver
{
    // Default production PowerShell path, one original Active grant and one
    // genuine append. Retain physical holder until observed wait exceeds the
    // former quiet/constructor budgets. No private timeout override.
    internal static async Task VerifyHeldReadySuccessAsync(FileSystemManager files,string status,string session,string repo,string output,
        GmSessionRunRecord original,Dictionary<string,object?> evidence,CancellationToken token,bool overlapMainRecord=false,string? shippedClient=null,int recordHoldSeconds=13)
    {
        const string marker="game_state/control/ready_wait_probe.txt";
        var markerPath=files.ResolvePath(marker);
        var holderEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var actualWait=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events=new ConcurrentQueue<JsonElement>();
        MainOperationClose? holderClose=null;bool holderObserved=false;
        var holding=SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>{
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
            holderEntered.TrySetResult();await release.Task;return true;
        },observeOriginalClose:(close,observed,remote)=>{holderClose=close;holderObserved=observed&&remote;});
        Process? child=null;Task<string>? stdout=null;Task? errors=null;
        var nonce=Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable);
        try
        {
            await Task.WhenAny(holderEntered.Task,holding).WaitAsync(token);
            if(!holderEntered.Task.IsCompletedSuccessfully){await holding;throw new IOException("Original holder did not acquire.");}
            var info=new ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=repo};
            foreach(var arg in new[]{"-NoProfile","-File",shippedClient==null
                    ?Path.Combine(repo,"tests/fixtures/ProductionMain/held-ready-success.ps1"):Path.Combine(shippedClient,"held-ready-success.ps1"),
                "-GameSessionPath",session,"-Helper",shippedClient==null
                    ?Path.Combine(repo,"BookOfEternityClient/Launcher/gm_main_operation.ps1"):Path.Combine(shippedClient,"Launcher/gm_main_operation.ps1")})
                info.ArgumentList.Add(arg);
            child=Process.Start(info)??throw new IOException("Original PS helper absent.");
            child.StandardInput.Close();
            stdout=child.StandardOutput.ReadToEndAsync();
            errors=ReadErrorsAsync(child);
            var exited=child.WaitForExitAsync(token);
            await Task.WhenAny(actualWait.Task,exited,errors).WaitAsync(token);
            if(!actualWait.Task.IsCompletedSuccessfully)throw new IOException("Real helper wait progress missing.");
            var timer=Stopwatch.StartNew();
            DateTimeOffset? stressHoldStart=null,stressHoldEnd=null;
            if(overlapMainRecord)
            {
                // Begin from witnessed original Active wait, not a pre-send
                // probe. The physical canonical holder is already admitted.
                // Independently contest the live Main record while that
                // holder's continuation releases its canonical scope.
                var recordPath=Path.Combine(files.BasePath,".boe_runtime","gm-runs","main.json");
                var recordBytes=File.ReadAllBytes(recordPath);
                if(GmSessionRunRecordCodec.Decode(recordBytes)!=original)
                    throw new IOException("Original Running record changed before overlap.");
                using(var recordHolder=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    bool sharing=false;
                    try{using var probe=new FileStream(recordPath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
                    catch(IOException e) when(FileSystemManager.IsSupportedConstructorSharingFailure(e)){sharing=true;}
                    if(!sharing)throw new IOException("Physical overlap of original Main record not established.");
                    evidence["OverlappingMainRecordHeld"]=true;
                    var recordTimer=Stopwatch.StartNew();
                    stressHoldStart=DateTimeOffset.UtcNow;
                    await Task.Delay(TimeSpan.FromSeconds(2),token);
                    release.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(recordHoldSeconds-2),token);
                    recordHolder.Position=0;var retained=new byte[recordBytes.Length];recordHolder.ReadExactly(retained);
                    if(recordHolder.ReadByte()!=-1||!retained.SequenceEqual(recordBytes))
                        throw new IOException("Overlapping exact Main record changed.");
                    stressHoldEnd=DateTimeOffset.UtcNow;
                    evidence["MainRecordOverlapSeconds"]=recordTimer.Elapsed.TotalSeconds;
                    evidence["OriginalHelperExitedWhileRecordHeld"]=child.HasExited;
                    evidence["OriginalBodyPublishedWhileRecordHeld"]=File.Exists(markerPath);
                    // The desired-success assertion must not abort an
                    // original queued Ready cancellation before the real
                    // holder is released and its diagnostics/close drain.
                    if(shippedClient==null && (child.HasExited||File.Exists(markerPath)))
                        throw new IOException("Original pre-Ready helper exited or published while Main record remained busy.");
                }
            }
            else
            {
                await Task.Delay(TimeSpan.FromSeconds(12),token);
                if(child.HasExited||File.Exists(markerPath)||holding.IsCompleted)
                    throw new IOException("Original helper completed or holder changed before release.");
            }
            var waits=events.Count(x=>x.GetProperty("stage").GetString()=="current-generation-wait");
            if(shippedClient==null&&waits<2)throw new IOException("Original healthy progress did not renew quiet budget.");
            evidence["OriginalReadyWaitProgress"]=waits;
            evidence["HeldPastOriginalBudgets"]=timer.Elapsed.TotalSeconds;
            release.TrySetResult();
            await holding.WaitAsync(token);
            await exited;await errors.WaitAsync(token);
            var raw=await stdout.WaitAsync(token);
            await File.WriteAllTextAsync(Path.Combine(output,"held-ready-success.stdout.json"),raw,token);
            evidence["OriginalReadyHelperExitCode"]=child.ExitCode;
            evidence["OriginalReadyTimeoutObserved"]=events.Any(e=>e.GetProperty("stage").GetString()=="reply-timeout");
            evidence["OriginalReadyCancellationCount"]=events.Count(e=>e.GetProperty("stage").GetString()=="readiness-cancel-sent");
            evidence["OriginalReadyBodyFileExists"]=File.Exists(markerPath);
            if(child.ExitCode!=0)throw new IOException("Production helper failed after release.");
            if(waits<2)throw new IOException("Original healthy progress did not renew quiet budget.");
            if(recordHoldSeconds>13)
            {
                // The new heavy test must prove continued progress over the
                // actual long same-record hold, not merely an elapsed delay.
                var progress=events.Where(e=>e.GetProperty("stage").GetString()=="current-generation-wait")
                    .Select(e=>e.GetProperty("observedAtUtc").GetDateTimeOffset())
                    .Where(t=>t>=stressHoldStart!.Value&&t<=stressHoldEnd!.Value).Order().ToArray();
                var span=progress.Length>1?(progress[^1]-progress[0]).TotalSeconds:0;
                evidence["StressProgressCount"]=progress.Length;
                evidence["StressProgressSpanSeconds"]=span;
                if((double)evidence["MainRecordOverlapSeconds"]!<recordHoldSeconds-0.5 || span<recordHoldSeconds-10)
                    throw new IOException("Long actual busy interval or continuous original progress not proved.");
            }
            if(shippedClient!=null&&
                (Equals(evidence["OriginalHelperExitedWhileRecordHeld"],true)||Equals(evidence["OriginalBodyPublishedWhileRecordHeld"],true)))
                throw new IOException("Original pre-Ready helper exited or published while Main record remained busy.");
            using var body=JsonDocument.Parse(raw);var x=body.RootElement;
            var grant=JsonSerializer.Deserialize<MainOperationClose>(x.GetProperty("originalClose"),MainOperationReader.Json)
                ??throw new IOException("Original grant projection missing.");
            var close=JsonSerializer.Deserialize<MainOperationClose>(x.GetProperty("terminalClose"),MainOperationReader.Json)
                ??throw new IOException("Original close receipt missing.");
            var active=ReadOriginalReadyActive(x.GetProperty("managedDiagnostic").GetString()!,nonce);
            if(x.GetProperty("bodyInvocations").GetInt32()!=1 || !x.GetProperty("closeObserved").GetBoolean() ||
                grant.Identity!=original.Identity||active.Identity!=grant.Identity||active.PinId!=grant.PinId||
                active.CloseId!=grant.CloseId||active.OperationId!=grant.OperationId||
                close!=(grant with{Outcome=MainOperationOutcome.Completed,ClosingFailed=false}) ||
                holderClose==null||!holderObserved||holderClose.Identity!=original.Identity||grant.PinId==holderClose.PinId)
                throw new IOException("Waited helper changed original admission or close.");
            if(shippedClient!=null)
            {
                // Both production inventory and exact busy remote validator
                // must really be involved, not just the physical holder.
                var rawDiagnostic=x.GetProperty("managedDiagnostic").GetString()!;
                var marks=rawDiagnostic.Split('\n',StringSplitOptions.RemoveEmptyEntries)
                    .Where(line=>line.StartsWith("BOE_MAIN_OPERATION_MARKER ",StringComparison.Ordinal))
                    .Select(line=>JsonSerializer.Deserialize<JsonElement>(line["BOE_MAIN_OPERATION_MARKER ".Length..]))
                    .ToArray();
                var readyIndex=Array.FindIndex(marks,row=>row.GetProperty("Stage").GetString()=="helper-ready-written");
                if(readyIndex<0)throw new IOException("Original managed Ready marker absent.");
                var originalActiveMark=marks.Take(readyIndex).Single(row=>row.GetProperty("Stage").GetString()=="active-received");
                var busy=marks.Take(readyIndex)
                    .Where(row=>row.GetProperty("Stage").GetString()=="main-record-busy-observer-present"&&
                        row.GetProperty("Nonce").GetString()==nonce&&
                        row.GetProperty("ProcessId").GetInt32()==originalActiveMark.GetProperty("ProcessId").GetInt32())
                    .Select(row=>JsonSerializer.Deserialize<MainOperationReply>(row.GetProperty("OriginalPin"),MainOperationReader.Json))
                    .Where(pin=>pin!=null&&pin.PinId==active.PinId&&pin.CloseId==active.CloseId&&pin.OperationId==active.OperationId&&pin.Identity==active.Identity)
                    .ToArray();
                if(busy.Length==0)throw new IOException("Exact original Ready remote Main record sharing with observer was not witnessed.");
                evidence["OriginalReadyRemoteSharingObserved"]=true;
            }
            if(await File.ReadAllTextAsync(markerPath,token)!="original-ready-once\n")
                throw new IOException("Original append missing or repeated.");
            if(events.Any(e=>e.GetProperty("stage").GetString()=="reply-timeout"))
                throw new IOException("Healthy original helper emitted a timeout.");
            evidence["OneOriginalReadyBodyAndClose"]=true;
            evidence["OriginalWaitedClose"]=close;
            evidence["HolderCloseObserved"]=holderObserved;
        }
        finally
        {
            release.TrySetResult();
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await holding.WaitAsync(cleanup.Token);
            if(child!=null)
            {
                try{if(!child.HasExited)child.Kill(entireProcessTree:true);}finally{await child.WaitForExitAsync(cleanup.Token);}
                if(stdout!=null)await stdout.WaitAsync(cleanup.Token);
                if(errors!=null)await errors.WaitAsync(cleanup.Token);
                child.Dispose();
            }
        }
        async Task ReadErrorsAsync(Process actual)
        {
            await using var log=File.Create(Path.Combine(output,"held-ready-success.stderr.log"));
            await using var writer=new StreamWriter(log);
            while(await actual.StandardError.ReadLineAsync() is { } line)
            {
                await writer.WriteLineAsync(line);
                const string prefix="BOE_MAIN_OPERATION_PS ";
                if(!line.StartsWith(prefix,StringComparison.Ordinal))continue;
                using var doc=JsonDocument.Parse(line[prefix.Length..]);var row=doc.RootElement;
                if(row.GetProperty("nonce").GetString()!=nonce || row.GetProperty("processId").GetInt32()!=actual.Id)
                    throw new IOException("Original helper wait diagnostic identity changed.");
                events.Enqueue(row.Clone());
                if(row.GetProperty("stage").GetString()!="current-generation-wait")continue;
                if(row.GetProperty("lastAction").GetString()!="helper-ready"||row.GetProperty("sequence").GetInt64()!=0)
                    throw new IOException("Original helper wait diagnostic left its Ready phase.");
                actualWait.TrySetResult();
            }
        }
    }

    // A genuine EOF while still Active, before current-generation admission
    // or body, releases that one helper rather than waiting forever.
    private static async Task VerifyHeldReadyEofAsync(FileSystemManager files,GmSessionRunRecord original,string output,
        Dictionary<string,object?> evidence,CancellationToken token,bool premature)
    {
        var holderEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding=SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>{
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
            holderEntered.TrySetResult();await release.Task;return true;
        });
        Process? child=null;Task<string>? errors=null;
        try
        {
            await holderEntered.Task.WaitAsync(token);
            var info=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{typeof(FileSystemManager).Assembly.Location,"--gm-main-operation","--root",files.BasePath,"--ready-wait"})info.ArgumentList.Add(arg);
            child=Process.Start(info)??throw new IOException("Original EOF helper absent.");
            errors=child.StandardError.ReadToEndAsync();
            var reader=new MainOperationReader(child.StandardOutput.BaseStream);
            var first=await reader.ReadAsync<JsonElement?>(token);
            if(first is not {ValueKind:JsonValueKind.Object} wait ||
                wait.GetProperty("state").GetString()!="current-generation-wait" ||
                wait.GetProperty("sequence").GetInt32()!=0 || wait.EnumerateObject().Count()!=2)
                throw new IOException("EOF test did not reach original Active wait.");
            const string rejectedPath="game_state/control/premature_ready_probe.txt";
            if(premature)
            {
                // Deliberately send a prohibited body command while actual
                // Active wait is still pending and keep stdin open.
                await MainOperationReader.WriteAsync(child.StandardInput.BaseStream,new{
                    sequence=1,action="write",path=rejectedPath,
                    bytes=Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("not-admitted"))
                },token);
            }
            else child.StandardInput.Close();
            await child.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(8));
            if(child.ExitCode!=2||holding.IsCompleted)throw new IOException("EOF did not retire original helper before holder release.");
            while(await reader.ReadAsync<JsonElement?>(token) is { } row)
                if(row.ValueKind!=JsonValueKind.Object || row.GetProperty("state").GetString()!="current-generation-wait")
                    throw new IOException("Abandoned original helper returned usable Ready.");
            var raw=await errors.WaitAsync(token);
            await File.WriteAllTextAsync(Path.Combine(output,"held-ready-eof.stderr.log"),raw,token);
            const string failurePrefix="BOE_MAIN_OPERATION_FAILURE ";
            var terminal=raw.Split('\n',StringSplitOptions.RemoveEmptyEntries)
                .Where(x=>x.StartsWith(failurePrefix,StringComparison.Ordinal))
                .Select(x=>JsonDocument.Parse(x[failurePrefix.Length..])).FirstOrDefault();
            var active=ReadOriginalReadyActive(raw,Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable));
            using(terminal)
            {
                var close=terminal==null?null:JsonSerializer.Deserialize<MainOperationClose>(
                    terminal.RootElement.GetProperty("TerminalClose"),MainOperationReader.Json);
                if(close==null || active.Identity!=original.Identity || close.Identity!=original.Identity ||
                    close.PinId!=active.PinId||close.CloseId!=active.CloseId||close.OperationId!=active.OperationId||
                    close.Outcome!=MainOperationOutcome.Failed||close.ClosingFailed)
                    throw new IOException("EOF exact original Active and failed-close IDs did not join.");
            }
            if(File.Exists(files.ResolvePath(rejectedPath)))throw new IOException("Premature body mutated data.");
            evidence[premature?"PrematureCommandRefusedBeforeReady":"OriginalEofRetiredBeforeHolderRelease"]=true;
            release.TrySetResult();await holding.WaitAsync(token);
            await using var fresh=await GmMainOperationClient.OpenAsync(files,token,original.Identity);
            await fresh.CompleteAsync(MainOperationOutcome.Completed,false);
            if(fresh.Identity!=original.Identity||!fresh.CloseObserved)throw new IOException("EOF stranded original Main ownership.");
            evidence["FreshOriginalPinAfterEof"]=true;
        }
        finally
        {
            release.TrySetResult();using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await holding.WaitAsync(cleanup.Token);
            if(child!=null)
            {
                try{if(!child.HasExited)child.Kill(entireProcessTree:true);}finally{await child.WaitForExitAsync(cleanup.Token);}
                if(errors!=null)await errors.WaitAsync(cleanup.Token);child.Dispose();
            }
        }
    }
    private static MainOperationReply ReadOriginalReadyActive(string raw,string? nonce)
    {
        const string prefix="BOE_MAIN_OPERATION_MARKER ";
        MainOperationReply? active=null;
        foreach(var line in raw.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            if(!line.StartsWith(prefix,StringComparison.Ordinal))continue;
            using var doc=JsonDocument.Parse(line[prefix.Length..]);
            var x=doc.RootElement;
            if(x.GetProperty("Stage").GetString()!="active-received")continue;
            if(active!=null || x.GetProperty("Nonce").GetString()!=nonce)
                throw new IOException("Original Ready Active marker duplicated or rebound.");
            active=JsonSerializer.Deserialize<MainOperationReply>(x.GetProperty("OriginalPin"),MainOperationReader.Json);
        }
        if(active is not {Ok:true,State:MainOperationState.Active} || active.PinId==null || active.CloseId==null ||
            active.OperationId==null || active.Identity==null)throw new IOException("Exact original Active marker absent.");
        return active;
    }
}
