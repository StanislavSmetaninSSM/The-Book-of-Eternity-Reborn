using System.Reflection;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class MainOperationScenarioDriver
{
    internal static async Task<int> RunAsync(string mode,string package,string folder)
    {
        if(mode=="terminal-main-operation-child") {
            var files=new FileSystemManager(package,NullLogger<FileSystemManager>.Instance);
            var record=GmSessionRunRecordCodec.Decode(File.ReadAllBytes(Path.Combine(package,".boe_runtime/gm-runs/main.json")));
            try {await SessionOperationContext.RunBoundAsync(files,record.Identity.GenerationId,()=>files.WriteFileAtomicAsync("game_state/control/f2-child.txt","two 🌌 inputs"));return 0;}
            catch(Exception e){await File.WriteAllTextAsync(Path.Combine(folder,"client-failure.json"),JsonSerializer.Serialize(new{Failure=e.ToString()}));return 1;}
        }
        var result=new Dictionary<string,object?> { ["Mode"]=mode }; object? host=null; Type? type=null; Task? server=null; Task<int>? running=null;
        GmSessionRunCoordinator? outcomeOwner=null;
        using var control=new CancellationTokenSource();
        async Task Call(string name){try{await (Task)type!.GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,null)!;}catch(TargetInvocationException e){throw e.InnerException!;}}
        try {
            var launch=NeutralTerminalLaunch.Create(package,folder);var root=Directory.GetParent(launch.Scratch)!.FullName;
            new FileSystemManager(root,NullLogger<FileSystemManager>.Instance).EnsureDirectoryStructure();
            var repo=TestRepo();var configuration=new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
            type=Assembly.LoadFrom(Path.Combine(repo,"BookOfEternityGMBridge/bin",configuration,"net8.0/BookOfEternityGMBridge.dll")).GetType("BookOfEternityGMBridge.BridgeHost",true)!;
            var pipeName="f2-"+Guid.NewGuid().ToString("N");host=Activator.CreateInstance(type,[launch.Scratch,pipeName]);
            type.GetMethod("ConfigureNeutral",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,[launch]);
            if(mode=="terminal-main-operation-status-admission") {
                type.GetMethod("WriteStatusFile",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,null);
                if(File.Exists(Path.Combine(launch.Scratch,"game_state/control/gm_bridge_status.json")))throw new InvalidOperationException("Canonical status published before original admission.");
                result["Success"]=true;return 0;
            }
            var declaredSnapshot = mode=="terminal-main-operation-helper-snapshot-stopping";
            var generationPath=Path.Combine(root,".boe_runtime/session-generation/current.json");
            var recordPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            string? preparedGeneration=null;
            if(declaredSnapshot) {
                var preparedFiles=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                await using(var lease=await preparedFiles.AcquireCanonicalWriteLeaseAsync())
                    preparedFiles.GetOrCreateSessionGeneration(lease);
                preparedGeneration=File.ReadAllText(generationPath);
            }
            if(mode=="terminal-main-operation-shutdown") {
                running=(Task<int>)type.GetMethod("RunAsync")!.Invoke(host,null)!;
                for(var i=0;i<200 && type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host) is not GmSessionRunCoordinator {Record.Disposition:GmSessionRunDisposition.Running};i++)await Task.Delay(5);
            } else await Call("StartShellAsync");
            if (mode is "terminal-main-operation-status-fault" or "terminal-main-operation-status-stall") {
                var terminal=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                var statusOwner=(GmSessionRunCoordinator)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                type.GetField("BeforeStatusPublication",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<Task>)(async()=>{
                    entered.TrySetResult();await release.Task;
                    if(mode.EndsWith("fault",StringComparison.Ordinal))throw new IOException("Controlled status failure.");
                }));
                type.GetMethod("WriteStatusFile",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,null);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
                Task? stopping=null;
                try {
                    if(mode.EndsWith("fault",StringComparison.Ordinal)) {
                        release.TrySetResult();
                        try {await (Task)type.GetField("_statusPublisher",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;}catch(IOException){}
                        try {await Call("StopShellAsync");}catch(Exception){}
                        if(!terminal.RootExited.IsCompleted || !statusOwner.IsUncertain || statusOwner.Record?.Disposition!=GmSessionRunDisposition.Uncertain)
                            throw new InvalidOperationException("Status fault bypassed durable refusal and independent original physical stop.");
                    } else {
                        stopping=Call("StopShellAsync");await Task.Delay(150);
                        var input=type.GetField("_inputLifetime",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                        if(!statusOwner.AdmissionClosed || !(bool)input.GetType().GetField("Revoked")!.GetValue(input)! || statusOwner.Record?.Disposition!=GmSessionRunDisposition.Stopping)
                            throw new InvalidOperationException("Stalled status publisher left new admissions/input open before drain.");
                        release.TrySetResult();await stopping.WaitAsync(TimeSpan.FromSeconds(3));
                        if(statusOwner.Record?.Disposition!=GmSessionRunDisposition.Stopped)throw new InvalidOperationException("Revoked queued status did not settle without new writes.");
                    }
                    result["Success"]=true;return 0;
                } finally {
                    release.TrySetResult();if(stopping!=null)try{await stopping.WaitAsync(TimeSpan.FromSeconds(3));}catch{}
                    // Independent physical cleanup is not a logical Stopped claim.
                    await terminal.StopAndObserveAsync(CancellationToken.None);result["IndependentPhysicalCleanup"]=true;
                }
            }
            if(running==null)server=(Task)type.GetMethod("RunServerLoopAsync",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,[control.Token])!;
            // Exercise the original listener's advertised descriptor rather than
            // assuming its logical pipe name is an actual named-pipe endpoint.
            var status=type.GetMethod("SnapshotStatus",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(host,null)!;
            var endpoint=status.GetType().GetProperty("TransportEndpoint")!.GetValue(status) as BridgeTransportEndpoint
                ?? throw new IOException("Actual original listener endpoint absent.");
            result["ActualEndpoint"]=endpoint;
            if(mode.StartsWith("terminal-main-operation-expected-run-",StringComparison.Ordinal) ||
                mode.StartsWith("terminal-main-operation-expected-client-",StringComparison.Ordinal))
            {
                var actualClient = mode.StartsWith("terminal-main-operation-expected-client-",StringComparison.Ordinal);
                var prefix = actualClient ? "terminal-main-operation-expected-client-" : "terminal-main-operation-expected-run-";
                await VerifyOriginalRunExpectationAsync(mode[prefix.Length..], root, endpoint, host!, type, result, actualClient);
                await Call("StopShellAsync");
                result["OriginalStopped"] = GmSessionRunRecordCodec.Decode(File.ReadAllBytes(Path.Combine(root,".boe_runtime/gm-runs/main.json"))).Disposition == GmSessionRunDisposition.Stopped;
                if(!(bool)result["OriginalStopped"]!)throw new InvalidOperationException("Original owner did not stop after expectation control.");
                if(!(bool)result["ExpectationMatchedBehavior"]!)throw new InvalidOperationException("Original main pipe minted a grant for a different expected run identity.");
                result["Success"] = true;
                return 0;
            }
            async Task<JsonElement> Rpc(object message) {
                using var bounded=new CancellationTokenSource(TimeSpan.FromSeconds(7));
                using var request=await BridgeTransportConnector.ConnectAsync(endpoint,bounded.Token);
                await request.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message)+"\n"),bounded.Token);
                using var input=new StreamReader(request,Encoding.UTF8);using var response=JsonDocument.Parse((await input.ReadLineAsync(bounded.Token))!);return response.RootElement.Clone();
            }
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            GmSessionRunIdentity? declaredIdentity=null;
            async Task<Stream> OpenRetainedStreamAsync() {
                if(declaredSnapshot) {
                    var original=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                    var recordBytes=File.ReadAllBytes(recordPath);
                    var admission=new DeclaredBridgeFixtureAdmission(root,pipeName,original.Identity,preparedGeneration!,recordBytes);
                    var declaredStatusJson=admission.BeforeConnect(File.ReadAllText(Path.Combine(launch.Scratch,"game_state/control/gm_bridge_status.json")),
                        File.ReadAllText(generationPath),File.ReadAllBytes(recordPath),original.RootExited.IsCompleted,original.AuthorityLost.IsCompleted);
                    declaredIdentity=GmSessionRunRecordCodec.Decode(recordBytes).Identity;
                    using var statusDocument=JsonDocument.Parse(declaredStatusJson);
                    var declaredEndpoint=BridgeTransportConnector.DecodeStatus(statusDocument.RootElement);
                    result["DeclaredEndpoint"]=statusDocument.RootElement.Clone();
                    result["DeclaredOriginalIdentity"]=declaredIdentity;
                    return await BridgeTransportConnector.ConnectAsync(declaredEndpoint,timeout.Token);
                }
                return await BridgeTransportConnector.ConnectAsync(endpoint,timeout.Token);
            }
            using var pipe=await OpenRetainedStreamAsync();
            var operation=Guid.NewGuid().ToString("N");
            object begin=declaredSnapshot
                ? new{command="beginMainOperation",rootKey=root,operationId=operation,expectedMainIdentity=declaredIdentity}
                : new{command="beginMainOperation",rootKey=root,operationId=operation};
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(begin)+"\n"),timeout.Token);
            using var reader=new StreamReader(pipe,Encoding.UTF8,false,1024,true);
            using var reply=JsonDocument.Parse((await reader.ReadLineAsync(timeout.Token))!);
            result["BeginResponse"]=reply.RootElement.Clone();
            if(!reply.RootElement.GetProperty("ok").GetBoolean())throw new InvalidOperationException("Actual original owner pipe did not grant a retained main operation.");
            var grant=reply.RootElement;
            MainOperationReply? declaredGrant=null;
            if(declaredSnapshot) {
                declaredGrant=grant.Deserialize<MainOperationReply>(MainOperationReader.Json);
                DeclaredBridgeFixtureAdmission.RequireMainGrant(declaredGrant,declaredIdentity!,operation);
            }
            object Frame(string command)=>new{command,pinId=grant.GetProperty("pinId").GetString(),closeId=grant.GetProperty("closeId").GetString(),operationId=operation,identity=grant.GetProperty("identity")};
            var owner=(GmSessionRunCoordinator)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
            if(mode.StartsWith("terminal-main-operation-outcome-",StringComparison.Ordinal))outcomeOwner=owner;
            if(mode=="terminal-main-operation-activation-exit") {
                var terminal=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                await terminal.StopAndObserveAsync(CancellationToken.None);
            }
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Frame("activateMainOperation"))+"\n"),timeout.Token);
            var activationLine=await reader.ReadLineAsync(timeout.Token);
            if(mode=="terminal-main-operation-activation-exit") {
                if(activationLine!=null)throw new InvalidOperationException("Dead original terminal granted Active after peer wait.");
                if(!owner.IsUncertain)throw new InvalidOperationException("Lost prepared grant did not retain Unresolved owner.");
                result["Success"]=true;return 0;
            }
            using var activated=JsonDocument.Parse(activationLine!);
            if(!activated.RootElement.GetProperty("ok").GetBoolean())throw new InvalidOperationException("Original grant did not activate.");
            if(declaredSnapshot) DeclaredBridgeFixtureAdmission.RequireMainTransition(activated.RootElement.Deserialize<MainOperationReply>(MainOperationReader.Json),declaredGrant!,MainOperationState.Active);
            Task<JsonElement>? shutdown=null;
            if(mode=="terminal-main-operation-shutdown") {
                shutdown=Rpc(new{command="shutdown",rootKey=root,expectedMainIdentity=owner.Identity});
                for(var i=0;i<200;i++) {
                    var observed=GmSessionRunRecordCodec.Decode(File.ReadAllBytes(Path.Combine(root,".boe_runtime/gm-runs/main.json"))).Disposition;
                    if(observed==GmSessionRunDisposition.Stopping)break;
                    if(observed==GmSessionRunDisposition.Uncertain)throw new InvalidOperationException("Shutdown lost retained connection before durable Stopping and original closing.");
                    await Task.Delay(5);
                }
            }
            var close=new {pinId=grant.GetProperty("pinId").GetString(),closeId=grant.GetProperty("closeId").GetString(),operationId=operation,identity=grant.GetProperty("identity"),outcome=0,closingFailed=false};
            if(mode=="terminal-main-operation-omitted-close") {
                var incomplete=new{pinId=grant.GetProperty("pinId").GetString(),closeId=grant.GetProperty("closeId").GetString(),operationId=operation,identity=grant.GetProperty("identity")};
                await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{command="closeMainOperation",close=incomplete})+"\n"),timeout.Token);
                if(await reader.ReadLineAsync(timeout.Token)!=null)throw new InvalidOperationException("Incomplete terminal close frame retired original pin.");
                if(!owner.IsUncertain)throw new InvalidOperationException("Incomplete close lost original unresolved pin.");
                result["Success"]=true;return 0;
            }
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{command="closeMainOperation",close})+"\n"),timeout.Token);
            using var closed=JsonDocument.Parse((await reader.ReadLineAsync(timeout.Token))!);
            if(closed.RootElement.GetProperty("state").GetInt32()!=3)throw new InvalidOperationException("Actual immutable close receipt not observed.");
            if(declaredSnapshot) DeclaredBridgeFixtureAdmission.RequireMainTransition(closed.RootElement.Deserialize<MainOperationReply>(MainOperationReader.Json),declaredGrant!,MainOperationState.ClosedObserved);
            if(mode.StartsWith("terminal-main-operation-outcome-",StringComparison.Ordinal))
                await ParticipatingControlOutcomeScenario.RunAsync(mode["terminal-main-operation-outcome-".Length..],root,folder,host!,type,owner,result);
            if(mode=="terminal-main-operation-query") {
                using var query=await BridgeTransportConnector.ConnectAsync(endpoint,timeout.Token);
                await query.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{command="mainOperationStatus",mainOperationClose=close})+"\n"),timeout.Token);
                var known=await new MainOperationReader(query).ReadAsync<MainOperationReply>(timeout.Token);
                if(known?.State!=MainOperationState.ClosedObserved)throw new InvalidOperationException("Original typed close lookup has incompatible encoding.");
            }
            if(shutdown!=null) {
                if(!(await shutdown).GetProperty("ok").GetBoolean())throw new InvalidOperationException("Actual shutdown did not settle original closing.");
                await running!.WaitAsync(TimeSpan.FromSeconds(3));
            }
            if(mode is "terminal-main-operation-explicit-failed-finalization" or "terminal-main-operation-explicit-cancelled-finalization") {
                MainOperationClose? receipt=null;
                type.GetField("BeforeMainCloseReply",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<MainOperationClose,Task>)(close=>{receipt=close;return Task.CompletedTask;}));
                var intended=mode.Contains("cancelled",StringComparison.Ordinal)?MainOperationOutcome.Cancelled:MainOperationOutcome.Failed;
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{SessionOperationClosingAsync=()=>throw new IOException("Controlled explicit-close finalization failure.")});
                using var input=new MemoryStream(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{sequence=1,action="close",outcome=intended})+"\n"));
                using var output=new MemoryStream();Exception? failed=null;
                try {await GmMainParticipatingControl.RunAsync(files,input,output);}catch(Exception e){failed=e;}
                if(failed?.Data["EstablishedOperationResult"] is not int n || n!=0 || failed.Data["EstablishedOperationOutcome"] is not MainOperationOutcome retained || retained!=intended || receipt?.Outcome!=intended || !receipt.ClosingFailed)
                    throw new InvalidOperationException("Explicit adapter close outcome lost before actual finalization receipt.");
                result["EstablishedResult"]=n;result["EstablishedOutcome"]=retained;result["ActualFinalizationFailed"]=true;
            }
            if(mode=="terminal-main-operation-successful-finalization") {
                MainOperationClose? receipt=null;
                type.GetField("BeforeMainCloseReply",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<MainOperationClose,Task>)(close=>{receipt=close;return Task.CompletedTask;}));
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{SessionOperationClosingAsync=()=>throw new IOException("Controlled finalization failure after value.")});
                Exception? failed=null;
                try {await SessionOperationContext.RunBoundAsync(files,owner.Identity.GenerationId,()=>Task.FromResult(42));}catch(Exception e){failed=e;}
                if(failed?.Data["EstablishedOperationResult"] is not int n || n!=42 || receipt?.Outcome!=MainOperationOutcome.Completed || !receipt.ClosingFailed)
                    throw new InvalidOperationException("Successful callback result/outcome lost at actual finalization.");
                result["EstablishedResult"]=n;result["ActualFinalizationFailed"]=true;
            }
            if(mode=="terminal-main-operation-shutdown-identity") {
                var rejected=await Rpc(new{command="shutdown",rootKey=root+"-wrong",expectedMainIdentity=owner.Identity with{RootKey=root+"-wrong",RunId=Guid.NewGuid().ToString("N")}});
                var terminal=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                if(rejected.GetProperty("ok").GetBoolean() || owner.AdmissionClosed || terminal.RootExited.IsCompleted)
                    throw new InvalidOperationException("Mismatched status endpoint performed stop before original identity validation.");
                result["WrongEndpointRefusedBeforeStop"]=true;
            }
            if(mode.StartsWith("terminal-main-operation-helper-",StringComparison.Ordinal) && mode!="terminal-main-operation-helper-oversized") {
                if(mode.EndsWith("reply-loss",StringComparison.Ordinal))type.GetField("BeforeMainCloseReply",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<MainOperationClose,Task>)(_=>throw new IOException("Controlled helper close reply loss.")));
                var start=new System.Diagnostics.ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true};
                foreach(var arg in new[]{"-NoProfile","-NonInteractive","-File",Path.Combine(repo,"tests/fixtures/GmMainOperation/live.ps1"),"-RepoRoot",repo,"-SessionPath",launch.Scratch,"-Scenario",mode})start.ArgumentList.Add(arg);
                if(declaredSnapshot) {
                    var physicalNonce=Guid.NewGuid().ToString("N");
                    start.Environment[GmSessionRunCoordinator.StopDiagnosticNonceVariable]=physicalNonce;
                    start.Environment["BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE"]="stderr";
                    start.Environment.Remove("BOE_TEST_CANONICAL_LEASE_TRACE_DIR");
                    result["PhysicalObservationNonce"]=physicalNonce;
                }
                using var child=System.Diagnostics.Process.Start(start)!;var errors=child.StandardError.ReadToEndAsync();Task? stopping=null;string output;
                try {
                    if(mode.EndsWith("stopping",StringComparison.Ordinal)) {
                        if(await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4))!="original-active")throw new InvalidOperationException("Helper did not enter original controlled scope.");
                        stopping=Call("StopShellAsync");
                        for(var i=0;i<200 && owner.Record?.Disposition!=GmSessionRunDisposition.Stopping;i++)await Task.Delay(5);
                        if(owner.Record?.Disposition!=GmSessionRunDisposition.Stopping)throw new InvalidOperationException("Stop did not durably revoke live helper before drain.");
                        child.StandardInput.WriteLine("continue");child.StandardInput.Flush();
                    }
                    output=await child.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(7));await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(7));
                } finally {if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}}
                if(child.ExitCode!=0)throw new InvalidOperationException("Actual controlled helper failed: "+await errors);
                if(stopping!=null)await stopping.WaitAsync(TimeSpan.FromSeconds(3));result["HelperOutput"]=output;
                if(declaredSnapshot) result["HelperStderr"]=await errors;
                if(mode.EndsWith("caught-loss",StringComparison.Ordinal)) {
                    for(var i=0;i<200 && !owner.IsUncertain;i++)await Task.Delay(5);
                    if(!owner.IsUncertain || !owner.RetainsAuthority)throw new InvalidOperationException("Pre-receipt loss did not retain original Unresolved owner.");
                    result["UnresolvedRetained"]=true;result["Success"]=true;return 0;
                }
            }
            if(mode=="terminal-main-operation-close-reply-loss") {
                MainOperationClose? receipt=null;
                type.GetField("BeforeMainCloseReply",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<MainOperationClose,Task>)(close=>{receipt=close;throw new IOException("Controlled reply loss after receipt.");}));
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                Exception? failed=null;
                try {await SessionOperationContext.RunBoundAsync(files,owner.Identity.GenerationId,()=>Task.FromResult(42));}
                catch(Exception failure){failed=failure;}
                if(failed?.Data["EstablishedOperationResult"] is not int established || established!=42 || receipt?.Outcome!=MainOperationOutcome.Completed || owner.IsUncertain)
                    throw new InvalidOperationException("Established result or owner receipt was discarded after close reply loss.");
                result["EstablishedResult"]=established;result["ReplyLostAfterReceipt"]=true;
            }
            if(mode=="terminal-main-operation-escaped-borrow") {
                var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);Task? child=null;
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                var borrowed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{BeforeMainBorrowRetainAsync=async()=>{entered.TrySetResult();await release.Task;}});
                int countBefore=0,countAfter=0;
                int Count()=>((System.Collections.IDictionary)typeof(GmSessionRunCoordinator).GetField("_remotePins",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!).Count;
                try {
                    await SessionOperationContext.RunBoundAsync(files,owner.Identity.GenerationId,async()=>{
                        child=Task.Run(async()=>{
                            try {await using var lease=await borrowed.AcquireCanonicalWriteLeaseAsync();}catch(IOException){}
                            countBefore=Count();
                            try {await SessionOperationContext.RunParticipatingCurrentSessionAsync(files,()=>Task.FromResult(123));}catch(Exception){}
                            countAfter=Count();
                        });
                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));return 42;
                    });
                } finally {release.TrySetResult();if(child!=null)await child.WaitAsync(TimeSpan.FromSeconds(2));}
                if(countBefore!=countAfter)throw new InvalidOperationException("Escaped child minted another original pin from a closed ancestor.");
                result["EscapedContinuationDidNotRemint"]=true;
            }
            if(mode=="terminal-main-operation-retain-race") {
                var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var opened=false;Task? child=null;
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
                var borrowed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{
                    BeforeMainBorrowRetainAsync=async()=>{entered.TrySetResult();await release.Task;},AfterCanonicalWriteLockOpenedAsync=()=>{opened=true;return Task.CompletedTask;}});
                try {
                    await SessionOperationContext.RunBoundAsync(files,owner.Identity.GenerationId,async()=>{
                        child=Task.Run(async()=>{try{await using var lease=await borrowed.AcquireCanonicalWriteLeaseAsync();}catch(IOException){} });
                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));return 42;
                    });
                } finally {release.TrySetResult();if(child!=null)await child.WaitAsync(TimeSpan.FromSeconds(2));}
                if(opened)throw new InvalidOperationException("Delayed borrower opened an actual canonical lease after original close receipt.");
            }
            if(mode is "terminal-main-operation-cancel-closing" or "terminal-main-operation-failed-clean-closing") {
                MainOperationClose? observed=null;type.GetField("BeforeMainCloseReply",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(host,(Func<MainOperationClose,Task>)(close=>{observed=close;return Task.CompletedTask;}));
                var cancel=mode.EndsWith("cancel-closing",StringComparison.Ordinal);
                var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{SessionOperationClosingAsync=cancel?()=>throw new IOException("Controlled closing failure."):null});
                Exception? escaped=null;
                try {await SessionOperationContext.RunBoundAsync<int>(files,owner.Identity.GenerationId,()=>cancel?Task.FromException<int>(new OperationCanceledException("Established cancellation.")):Task.FromException<int>(new InvalidOperationException("Established operation failure.")));}
                catch(Exception failure){escaped=failure;}
                if(observed?.Outcome!=(cancel?MainOperationOutcome.Cancelled:MainOperationOutcome.Failed) || observed.ClosingFailed!=cancel ||
                    (cancel && escaped is not OperationCanceledException) || (!cancel && escaped is not InvalidOperationException))
                    throw new InvalidOperationException("Established outcome/actual closing diagnostic was not retained in immutable terminal frame.");
            }
            if(mode=="terminal-main-operation-helper-oversized") {
                var start=new System.Diagnostics.ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
                foreach(var arg in new[]{"-NoProfile","-NonInteractive","-File",Path.Combine(repo,"tests/fixtures/GmMainOperation/oversized.ps1"),"-RepoRoot",repo,"-SessionPath",launch.Scratch})start.ArgumentList.Add(arg);
                using var child=System.Diagnostics.Process.Start(start)!;var output=child.StandardOutput.ReadToEndAsync();var errors=child.StandardError.ReadToEndAsync();
                try{await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}finally{if(!child.HasExited){child.Kill();await child.WaitForExitAsync();}}
                if(child.ExitCode!=0)throw new InvalidOperationException("Original oversized helper could not close after zero effects: "+await errors);
                if(File.Exists(Path.Combine(launch.Scratch,"game_state/control/oversized.txt")))throw new InvalidOperationException("Oversized unsent helper created canonical bytes.");
                result["HelperOutput"]=await output;
            }
            if(mode=="terminal-main-operation-client-positive") {
                var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!,"dotnet")){UseShellExecute=false};
                foreach(var arg in new[]{typeof(MainOperationScenarioDriver).Assembly.Location,"terminal-main-operation-child",root,folder})start.ArgumentList.Add(arg);
                using var child=System.Diagnostics.Process.Start(start)!;await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                if(child.ExitCode!=0 || File.ReadAllText(new FileSystemManager(root,NullLogger<FileSystemManager>.Instance).ResolvePath("game_state/control/f2-child.txt"))!="two 🌌 inputs")throw new InvalidOperationException("Separate real client did not retain participating admission through actual finalization.");
            }
            await Call("StopShellAsync");
            if(GmSessionRunRecordCodec.Decode(File.ReadAllBytes(Path.Combine(root,".boe_runtime/gm-runs/main.json"))).Disposition!=GmSessionRunDisposition.Stopped)throw new InvalidOperationException("Closed original pin prevented durable scoped stop.");
            if(mode.StartsWith("terminal-main-operation-outcome-",StringComparison.Ordinal)) {
                result["OriginalOutcomeOwnerRetired"]=owner.Record?.Disposition==GmSessionRunDisposition.Stopped && !owner.RetainsAuthority;
                if(!(bool)result["OriginalOutcomeOwnerRetired"]!)throw new InvalidOperationException("Original control owner was not actually retired.");
            }
            result["ClosedObserved"]=true;result["DurableStopped"]=true;
            if(mode=="terminal-main-operation-outcome-control")
                await ParticipatingControlOutcomeScenario.RunStoppedLocalAsync(root,folder,result);
            result["Success"]=true;return 0;
        } catch(Exception e){result["Failure"]=e.ToString();return 1;}
        finally {
            if(running!=null)try{await running.WaitAsync(TimeSpan.FromSeconds(8));}catch(Exception e){result["ShutdownFailure"]=e.ToString();}
            if(host!=null && running==null){try{await Call("StopShellAsync");result["CleanupAttempted"]=true;}catch(Exception e){result["CleanupFailure"]=e.ToString();}}
            if(outcomeOwner!=null) {
                result["FinalOriginalOutcomeOwnerStopped"]=outcomeOwner.Record?.Disposition==GmSessionRunDisposition.Stopped;
                result["FinalOriginalOutcomeOwnerRetainsAuthority"]=outcomeOwner.RetainsAuthority;
                if(outcomeOwner.Record?.Disposition!=GmSessionRunDisposition.Stopped || outcomeOwner.RetainsAuthority)
                    result["CleanupFailure"]="Original outcome owner was not stopped/retired after actual final cleanup.";
            }
            await control.CancelAsync();if(server!=null)try{await server;}catch{}
            if(host is IDisposable disposable)try{disposable.Dispose();}catch(Exception e){result["DisposeFailure"]=e.ToString();}
            await File.WriteAllTextAsync(Path.Combine(folder,"scenario.json"),JsonSerializer.Serialize(result));
        }
    }
    private static string TestRepo(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d!=null){if(File.Exists(Path.Combine(d.FullName,"AGENTS.md")))return d.FullName;d=d.Parent;}throw new InvalidOperationException();}
}
