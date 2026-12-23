using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Pause the actual status write just before the existing trusted local
    // mutation boundary, after original admission. No synthetic IO exception.
    private sealed class HeldActiveStatusCut(CancellationToken token)
    {
        private readonly TaskCompletionSource _reached=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;
        internal Task Reached=>_reached.Task;
        internal void Arm()=>Interlocked.Exchange(ref _armed,1);
        internal void Continue()=>_continue.TrySetResult();
        internal async Task ObserveAsync(string path)
        {
            if(path!="game_state/control/gm_bridge_status.json"||Interlocked.CompareExchange(ref _armed,2,1)!=1)return;
            _reached.TrySetResult();
            await _continue.Task.WaitAsync(token);
        }
    }

    // The already authenticated original helper reaches usable Ready. An
    // independent physical holder then contests the persisted exact Running
    // record while the original command is pending, not a pre-admission probe.
    private static async Task VerifyHeldActiveMainRecordAsync(FileSystemManager files,string session,string repo,string output,
        GmSessionRunRecord original,Dictionary<string,object?> evidence,HeldActiveStatusCut lateStatus,CancellationToken token)
    {
        const string marker="game_state/control/ready_wait_probe.txt";
        var markerPath=files.ResolvePath(marker);
        var recordPath=Path.Combine(files.BasePath,".boe_runtime","gm-runs","main.json");
        var ready=Path.Combine(output,"active-record-ready.marker");
        var held=Path.Combine(output,"active-record-holder.marker");
        var info=new ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=repo};
        foreach(var arg in new[]{"-NoProfile","-File",Path.Combine(repo,"tests/fixtures/ProductionMain/held-ready-success.ps1"),
            "-GameSessionPath",session,"-Helper",Path.Combine(repo,"BookOfEternityClient/Launcher/gm_main_operation.ps1"),
            "-ActiveRecordReady",ready,"-ActiveRecordHolder",held})info.ArgumentList.Add(arg);
        using var child=Process.Start(info)??throw new IOException("Original PS helper absent.");
        child.StandardInput.Close();
        var stdout=child.StandardOutput.ReadToEndAsync();
        var stderr=child.StandardError.ReadToEndAsync();
        try
        {
            while(!File.Exists(ready))
            {
                token.ThrowIfCancellationRequested();
                if(child.HasExited)throw new IOException("Original helper ended before active Ready.");
                await Task.Delay(30,token);
            }
            lateStatus.Arm();
            await lateStatus.Reached.WaitAsync(token);
            evidence["OriginalLateStatusMutationBoundaryReached"]=true;
            var raw=File.ReadAllBytes(recordPath);
            if(GmSessionRunRecordCodec.Decode(raw)!=original)throw new IOException("Original Running record changed before the holder.");
            using(var holder=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                bool sharing=false;
                try{using var independent=new FileStream(recordPath,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);}
                catch(IOException error) when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){sharing=true;}
                if(!sharing)throw new IOException("Physical original record holder was not established.");
                File.WriteAllText(held,"actual original record held");
                lateStatus.Continue(); // The real post-admission status checks now encounter this holder.
                await Task.Delay(TimeSpan.FromSeconds(13),token);
                if(child.HasExited||File.Exists(markerPath))
                    throw new IOException("Original helper refused or published while original Main record remained busy.");
                holder.Position=0;var current=new byte[raw.Length];holder.ReadExactly(current);
                if(holder.ReadByte()!=-1||!current.SequenceEqual(raw))throw new IOException("Original held Running bytes changed.");
                evidence["OriginalActiveRecordHeldAfterReady"]=true;
            }
            await child.WaitForExitAsync(token);
            if(child.ExitCode!=0)throw new IOException("Original active helper failed after record release.");
            using var body=JsonDocument.Parse(await stdout.WaitAsync(token));
            var x=body.RootElement;
            var grant=JsonSerializer.Deserialize<MainOperationClose>(x.GetProperty("originalClose"),MainOperationReader.Json)
                ??throw new IOException("Original grant missing.");
            var close=JsonSerializer.Deserialize<MainOperationClose>(x.GetProperty("terminalClose"),MainOperationReader.Json)
                ??throw new IOException("Original close missing.");
            var active=ReadOriginalReadyActive(x.GetProperty("managedDiagnostic").GetString()!,
                Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable));
            if(x.GetProperty("bodyInvocations").GetInt32()!=1 || !x.GetProperty("closeObserved").GetBoolean() ||
                grant.Identity!=original.Identity||active.Identity!=grant.Identity||active.PinId!=grant.PinId||
                active.CloseId!=grant.CloseId||active.OperationId!=grant.OperationId||
                close!=(grant with{Outcome=MainOperationOutcome.Completed,ClosingFailed=false})||
                !raw.SequenceEqual(File.ReadAllBytes(recordPath))||
                await File.ReadAllTextAsync(markerPath,token)!="original-ready-once\n")
                throw new IOException("Original active record wait did not retain one append and same original close.");
            evidence["OneOriginalActiveRecordAppendAndClose"]=true;
            evidence["OriginalActiveRecordClose"]=close;
        }
        finally
        {
            lateStatus.Continue();
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if(!child.HasExited){child.Kill(entireProcessTree:true);await child.WaitForExitAsync(cleanup.Token);}
            await File.WriteAllTextAsync(Path.Combine(output,"active-record.stdout.json"),await stdout.WaitAsync(cleanup.Token),cleanup.Token);
            await File.WriteAllTextAsync(Path.Combine(output,"active-record.stderr.log"),await stderr.WaitAsync(cleanup.Token),cleanup.Token);
        }
    }
}
