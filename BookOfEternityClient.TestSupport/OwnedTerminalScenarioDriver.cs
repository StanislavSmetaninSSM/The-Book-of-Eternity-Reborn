using System.Text;
using System.Reflection;
using System.IO.Pipes;
using System.Text.Json;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;

namespace BookOfEternityClient.Tests;

// Each invocation is a fresh process beneath the unchanged independent guardian.
internal static partial class OwnedTerminalScenarioDriver
{
    internal static async Task<int> RunAsync(string mode, string package, string output)
    {
        if(mode.StartsWith("terminal-inherited-control-", StringComparison.Ordinal)) return await RunInheritedControlAsync(mode, package, output);
        if(mode is "production-main-daemon-stop" or "production-main-daemon-coordinated-stop")return await RunTypedIdleDaemonStopAsync(mode,output);
        if(mode=="production-main-local-remote-consumer")return await GmLocalRemoteConsumerScenario.RunScenarioAsync(output);
        if(mode is "production-main-local-remote-consumer-held-ready" or "production-main-local-remote-consumer-held-idle")return await GmLocalRemoteConsumerScenario.RunScenarioAsync(output,heldReady:mode.EndsWith("-ready",StringComparison.Ordinal));
        if(mode=="production-main-contender-restart")return await GmBridgeContenderRestartScenario.RunAsync(output);
        if(mode is "production-main-ready-worker-ledger-overlap" or "production-main-ready-worker-ledger-cancel" or
            "production-main-ready-worker-ledger-stress-overlap" or "production-main-ready-worker-ledger-stress-cancel")
            return await ProductionReadyWorkerLedgerScenario.RunAsync(output,cancelBeforeReady:mode.EndsWith("-cancel",StringComparison.Ordinal),
                stress:mode.Contains("-stress-",StringComparison.Ordinal));
        if(mode is "production-main-stop-pin-drain-wait" or "production-main-stop-pin-drain-loss")
            return await ProductionReadyWorkerLedgerScenario.RunAsync(output,stress:true,stopDrainMode:mode.EndsWith("-loss",StringComparison.Ordinal)?"loss":"release");
        if(mode.StartsWith("production-main-",StringComparison.Ordinal))return await RunBridgeAsync(mode,package,output);
        if (mode is "terminal-fence" or "terminal-bridge" or "terminal-uncertain" or "terminal-authority-loss" or "terminal-partial-start" or "terminal-root-exit-admission") return await RunBridgeAsync(mode, package, output);
        var result = new Dictionary<string, object?>();
        IOwnedTerminalSession? session = null;
        try
        {
            if(mode=="terminal-environment")
            {
                var start=new System.Diagnostics.ProcessStartInfo("/bin/sh"){UseShellExecute=false,WorkingDirectory=output};
                start.ArgumentList.Add("-c");start.ArgumentList.Add("printf '%s\\n' \"$BOE_OWN_TERMINAL_SENTINEL\"; read own_input");
                start.Environment["BOE_OWN_TERMINAL_SENTINEL"]="own-frozen-Ж";
                var owner=await NativeLineageOwner.PrepareTerminalAsync(start,GmWorkerNativePackage.Validate(package),Guid.NewGuid().ToString("N"),80,25,CancellationToken.None);
                session=new LinuxOwnedTerminalSession(owner);await owner.ReleaseTerminalAsync(CancellationToken.None);
                using var bound=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var bytes=new byte[1024];var observed=new StringBuilder();
                while(!observed.ToString().Contains('\n')){var n=await session.OutputReader.ReadAsync(bytes,bound.Token);if(n==0)throw new EndOfStreamException();observed.Append(Encoding.UTF8.GetString(bytes,0,n));}
                result["ActualEnvironment"]=observed.ToString();
                var proof=await session.StopAndObserveAsync(bound.Token);result["StopState"]=proof.State.ToString();
                while(await session.OutputReader.ReadAsync(bytes,bound.Token)!=0){}
                await session.DisposeAsync();session=null;
                if(!observed.ToString().Contains("own-frozen-Ж",StringComparison.Ordinal))throw new InvalidOperationException("Causal RED: terminal owner dropped the original host environment.");
                result["Success"]=true;return 0;
            }
            session = await OwnedTerminalSessionFactory.StartNeutralAsync(NeutralTerminalLaunch.Create(package,output), CancellationToken.None,
                mode == "terminal-gated-fds" ? pid => {
                    var descriptors=Directory.GetFiles($"/proc/{pid}/fd").Select(Path.GetFileName).ToArray();
                    result["HeldRootHasNoHelperChannels"] = !descriptors.Any(d=>d is "0" or "1" or "2");
                    if(descriptors.Any(d=>d is "0" or "1" or "2")) throw new InvalidOperationException("Gated terminal root still inherits helper control/status stdio.");
                } : null);
            if (mode == "terminal-inherited") {
                if (session is not LinuxOwnedTerminalSession { UsesInheritedBootstrap: true })
                    throw new InvalidOperationException("Inherited bootstrap was not exercised.");
                result["InheritedBootstrap"] = true;
            }
            var text = new StringBuilder();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var decoder = Encoding.UTF8.GetDecoder();
            async Task Until(string marker)
            {
                var buffer = new byte[4096];
                var chars = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
                while (!text.ToString().Contains(marker, StringComparison.Ordinal))
                {
                    var n = await session.OutputReader.ReadAsync(buffer, deadline.Token);
                    if (n == 0) throw new EndOfStreamException("Fixture output ended before required observation.");
                    var count = decoder.GetChars(buffer, 0, n, chars, 0, false); text.Append(chars, 0, count);
                }
            }
            async Task Write(string value) => await session.InputWriter.WriteAsync(Encoding.UTF8.GetBytes(value), deadline.Token);
            await Until("TTY_READY owned=1");
            await Write("one Ж😀\n"); await Until("RESULT1:one Ж😀");
            await Write("two\n"); await Until("RESULT2:two"); result["TwoInputs"] = true;
            await session.ResizeAsync(new(93, 31), deadline.Token); await Until("RESIZE 31x93"); result["Resize"] = true;
            await Write("canonical\n"); await Until("CANONICAL_READY");
            await Write("\u0004"); await Until("CANONICAL_EOF");
            result["EofStillAlive"] = !session.RootExited.IsCompleted;
            if (mode == "terminal-descendants") { await Write("descendants\n"); await Until("DESCENDANTS_READY"); }
            if (mode == "terminal-root-first") { await Write("root-exit\n"); await Until("DESCENDANTS_READY"); await session.RootExited.WaitAsync(deadline.Token); }
            // This finite direct child belongs to the outer driver/guardian, outside the
            // original supervisor's lineage. Scoped stop must leave it untouched.
            using var sentinel=mode is "terminal-descendants" or "terminal-root-first" ? System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/sleep","1.2") {UseShellExecute=false}) : null;
            TerminalStopEvidence stop;
            try { stop=await session.StopAndObserveAsync(deadline.Token); if(sentinel!=null) {
                if(sentinel.HasExited)throw new InvalidOperationException("Original scoped stop disturbed unrelated own sentinel.");
                result["UnrelatedOwnSentinelSurvived"]=true;
            } }
            finally { if(sentinel!=null)await sentinel.WaitForExitAsync().WaitAsync(deadline.Token); }
            result["StopState"] = stop.State.ToString();
            if (mode == "terminal-retirement") {
                var owner=typeof(LinuxOwnedTerminalSession).GetField("_owner", BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(session)!;
                var dispose=session.DisposeAsync().AsTask(); await Task.Delay(50);
                if(dispose.IsCompletedSuccessfully || (bool)owner.GetType().GetField("_disposed",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!)
                    throw new InvalidOperationException("Native owner released before actual PTY EOF/operation settlement.");
                result["OwnerHeldBeforeEof"]=true;
                while(await session.OutputReader.ReadAsync(new byte[1024],deadline.Token)!=0) { }
                await dispose.WaitAsync(deadline.Token); session=null; return 0;
            }
            if (mode == "terminal-late-fault") {
                var owner=typeof(LinuxOwnedTerminalSession).GetField("_owner",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(session)!;
                owner.GetType().GetMethod("ReportTerminalFault", BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(owner,["controlled-late-io-fault"]);
                var late=await session.StopAndObserveAsync(CancellationToken.None);
                if(late.State!=BookOfEternityClient.Services.GmWorkers.GmWorkerStopState.Uncertain) throw new InvalidOperationException("Cached positive stop hid later original I/O uncertainty.");
                result["LateFaultUncertain"]=true; return 0;
            }
            while (await session.OutputReader.ReadAsync(new byte[1024], deadline.Token) != 0) { }
            await session.DisposeAsync(); session = null;
            result["Transcript"] = text.ToString();
            return 0;
        }
        catch (Exception ex)
        {
            result["Failure"] = ex.GetType().Name + ": " + ex.Message;
            if(ex is OwnedTerminalStartException partial) try { result["PartialOwnerCleanup"]=await partial.Owner.StopAndObserveAsync(CancellationToken.None); } catch { }
            if (session != null) try { result["Cleanup"] = await session.StopAndObserveAsync(CancellationToken.None); } catch { }
            return 1;
        }
        finally { await File.WriteAllTextAsync(Path.Combine(output, "scenario.json"), JsonSerializer.Serialize(result)); }
    }
    internal static Task<int> RunSystemdBridgeAsync(string package,string folder,SystemdControlledFixture fixture)=>RunBridgeAsync("terminal-bridge",package,folder,fixture);
    private static async Task<int> RunBridgeAsync(string mode, string package, string folder,SystemdControlledFixture? systemd=null)
    {
        var result = new Dictionary<string, object?>(); object? host = null; Task? server = null;
        using var journal = mode is "terminal-fence" or "terminal-bridge" ? new NamedTerminalFixtureJournal(folder, mode) : null;
        using var serverCancellation = new CancellationTokenSource();
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var repo = mode.StartsWith("production-main-",StringComparison.Ordinal)?folder:TestRepoPaths.RepoRoot;
        var bridgeAssembly=mode.StartsWith("production-main-",StringComparison.Ordinal)?Path.Combine(folder,"ship/BookOfEternityGMBridge/BookOfEternityGMBridge.dll"):Path.Combine(repo,"BookOfEternityGMBridge/bin",configuration,"net8.0/BookOfEternityGMBridge.dll");
        var type = Assembly.LoadFrom(bridgeAssembly)
            .GetType("BookOfEternityGMBridge.BridgeHost", true)!;
        var pipe = "neutral-" + Guid.NewGuid().ToString("N");
        var usePublishedRelayTransport=mode is "production-main-consumers" or "production-main-relay-reusable" or "production-main-relay-consumer-error" or "production-main-relay-multiline" or "production-main-relay-reviewer" or "production-main-relay-reviewer-reply-loss" or "production-main-relay-reviewer-settings";
        object? Invoke(string name, params object?[] args) => type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.Invoke(host, args);
        IOwnedTerminalSession? declaredOriginal=null;
        DeclaredBridgeFixtureAdmission? declaredAdmission=null;
        string? preparedGeneration=null;
        var declaredRoot=Path.GetFullPath(Path.Combine(folder,"root"));
        var declaredRecord=Path.Combine(declaredRoot,".boe_runtime/gm-runs/main.json");
        var declaredGeneration=Path.Combine(declaredRoot,".boe_runtime/session-generation/current.json");
        var declaredStatus=Path.Combine(declaredRoot,"game_session/game_state/control/gm_bridge_status.json");
        async Task<JsonElement> Rpc(object request)
        {
            var requestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n");
            string? command = null;
            {
                using var requestDocument = JsonDocument.Parse(requestBytes);
                if (requestDocument.RootElement.ValueKind == JsonValueKind.Object &&
                    requestDocument.RootElement.TryGetProperty("command", out var commandElement) &&
                    commandElement.ValueKind == JsonValueKind.String)
                    command = commandElement.GetString();
            }
            var timingName = "NativeTerminalFixture.Rpc." + command;
            using var total = journal?.Measure(timingName);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(usePublishedRelayTransport?18:mode=="production-main-driver-held-pin"?12:3));
            if(mode=="production-main-console-continue-pty")
            {
                var original=declaredOriginal ?? throw new InvalidOperationException("Original owner was not captured.");
                var admission=declaredAdmission ?? throw new InvalidOperationException("Original admission was not captured.");
                var statusJson=admission.BeforeConnect(File.ReadAllText(declaredStatus),File.ReadAllText(declaredGeneration),
                    File.ReadAllBytes(declaredRecord),original.RootExited.IsCompleted,original.AuthorityLost.IsCompleted);
                using var requested=JsonDocument.Parse(requestBytes);
                var shutdown=requested.RootElement.GetProperty("command").GetString()=="shutdown";
                var responseJson=await BridgeTransportConnector.RequestAsync(statusJson,requested.RootElement.GetRawText(),3000,deadline.Token);
                using var responseDocument=JsonDocument.Parse(responseJson);
                admission.CheckReply(responseDocument.RootElement,shutdown);
                journal?.Record("rpc_response",new {Command=command,Response=responseDocument.RootElement});
                if(!result.TryGetValue("DeclaredRpcResponses",out var rows))result["DeclaredRpcResponses"]=rows=new List<object>();
                ((List<object>)rows!).Add(new {Command=command,Response=responseDocument.RootElement.Clone()});
                return responseDocument.RootElement.Clone();
            }
            if(usePublishedRelayTransport)
            {
                var files=(BookOfEternityClient.Core.FileSystemManager)type.GetField("_neutralFiles",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                var status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",deadline.Token)
                    ??throw new IOException("Original relay transport status is absent.");
                var endpoint=BridgeTransportConnector.DecodeStatus(status);
                var main=(GmSessionRunCoordinator)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                using var observed=JsonDocument.Parse(status);
                if(observed.RootElement.GetProperty("terminalRunId").GetString()!=main.Identity.RunId)
                    throw new IOException("Relay transport status does not describe the original owner.");
                result["ActualTransportEndpoint"]=endpoint;
                var relayResponse=await BridgeTransportConnector.RequestAsync(status,JsonSerializer.Serialize(request),18000,deadline.Token);
                using var decoded=JsonDocument.Parse(relayResponse);
                return decoded.RootElement.Clone();
            }
            using var peer = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
            using (journal?.Measure(timingName + ".Connect")) await peer.ConnectAsync(deadline.Token);
            using (journal?.Measure(timingName + ".Write"))
            {
                await peer.WriteAsync(requestBytes, deadline.Token);
                await peer.FlushAsync(deadline.Token);
            }
            using var reader = new StreamReader(peer, Encoding.UTF8, leaveOpen: true);
            string? response;
            using (journal?.Measure(timingName + ".Read")) response = await reader.ReadLineAsync(deadline.Token);
            using var doc = JsonDocument.Parse(response ?? throw new EndOfStreamException());
            journal?.Record("rpc_response", new { Command = command, Response = doc.RootElement });
            return doc.RootElement.Clone();
        }
        try
        {
            NeutralTerminalLaunch? launch=null;
            var production=mode.StartsWith("production-main-",StringComparison.Ordinal);
            if(production) {
                type=Assembly.LoadFrom(Path.Combine(folder,"ship/BookOfEternityGMBridge/BookOfEternityGMBridge.dll")).GetType("BookOfEternityGMBridge.BridgeHost",true)!;
                host=Activator.CreateInstance(type,[Path.Combine(folder,"root/game_session"),pipe]);
            } else {
                await File.WriteAllTextAsync(Path.Combine(folder, "config.json"), JsonSerializer.Serialize(new { GmCliInputProfile = new {
                    IdleMarker="NEUTRAL READY", PromptPrefix="> ", WorkingMarker="NEUTRAL WORKING", ObservationTimeoutMilliseconds=1500 } }));
                launch=NeutralTerminalLaunch.Create(package,folder);
                host = Activator.CreateInstance(type, [launch.Scratch, pipe]);
                if(systemd==null)Invoke("ConfigureNeutral",launch);else Invoke("ConfigureSystemdControlled",launch,systemd);
            }
            if(mode.StartsWith("production-main-config-recovery-",StringComparison.Ordinal)) {
                if(mode.EndsWith("-held",StringComparison.Ordinal))
                    await RunStartupConfigHeldAsync(folder,host!,type,result);
                else
                    await RunStartupConfigRecoveryAsync(mode.EndsWith("unknown",StringComparison.Ordinal),folder,host!,type,result);
                result["Success"]=true;return 0;
            }
            if(mode=="terminal-partial-start")File.SetUnixFileMode(Path.Combine(package,"neutral-cli"),UnixFileMode.UserRead|UnixFileMode.UserWrite);
            if(mode=="production-main-console-continue-pty")preparedGeneration=File.ReadAllText(declaredGeneration);
            try { using (journal?.Measure("NativeTerminalFixture.StartShell")) await (Task)Invoke("StartShellAsync")!; }
            catch(OwnedTerminalStartException ex) when(mode=="terminal-partial-start") {
                result["PartialExceptionOriginal"]=ReferenceEquals(ex.Owner,type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host));
            }
            if(mode=="terminal-fence") {
                var record=Path.Combine(Directory.GetParent(launch!.Scratch)!.FullName,".boe_runtime/gm-runs/main.json");
                if(!File.Exists(record))throw new InvalidOperationException("Causal RED: actual released terminal has no durable main record.");
                var run=BookOfEternityClient.Services.GmRuntime.GmSessionRunRecordCodec.Decode(File.ReadAllBytes(record));
                var original=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                if(run.Disposition!=GmSessionRunDisposition.Running || run.Identity.RunId!=original.Identity.RunId)
                    throw new InvalidOperationException("Actual released terminal is not bound to durable Running identity.");
                result["DurableOriginalRunning"]=true;
            }
            if(mode=="production-main-console-continue-pty")
            {
                // Existing owner field access, moved before first RPC only for this mode.
                declaredOriginal=(IOwnedTerminalSession)type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                declaredAdmission=new(declaredRoot,pipe,declaredOriginal.Identity,
                    preparedGeneration!,File.ReadAllBytes(declaredRecord));
            }
            server = (Task)Invoke("RunServerLoopAsync", serverCancellation.Token)!;
            if(mode=="terminal-partial-start") {
                var status=await Rpc(new {command="status"});
                if(!status.GetProperty("status").GetProperty("terminalUncertain").GetBoolean())throw new InvalidOperationException("Partial original owner not visible as Uncertain.");
                if((await Rpc(new {command="addText",text="must-not-write"})).GetProperty("ok").GetBoolean())throw new InvalidOperationException("Partial owner admitted manual input.");
                result["PartialOwnerRetained"]=type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!=null;
                return 0;
            }
            using (journal?.Measure("NativeTerminalFixture.Readiness")) {
                for (var i=0;i<100;i++) {
                    var status=(await Rpc(new { command="status" })).GetProperty("status");
                    var observedReady = status.GetProperty("ready").GetBoolean();
                    journal?.Record("readiness_observation", new { Ready = observedReady });
                    if (observedReady) break;
                    await Task.Delay(10);
                }
            }
            // HTTP admission is checked against observed idle output, never a
            // readiness override. Existing scenarios retain their own controls.
            JsonElement ready;
            using (journal?.Measure("NativeTerminalFixture.SetReady"))
                ready = mode=="production-main-relay-http-reads"
                    ? await Rpc(new { command="status" })
                    : await Rpc(new { command="setReady", ready=true });
            result["Ready"] = ready;
            if (!ready.GetProperty("ok").GetBoolean()) throw new InvalidOperationException("Actual session output did not produce a reliable idle view.");
            if(mode.StartsWith("production-main-early-exit",StringComparison.Ordinal))
                return await RunEarlyExitAsync(mode,type,host!,folder,result,Rpc);
            if(mode=="production-main-driver-held-pin") {
                await RunHeldDriverPinAsync(folder,host!,type,Rpc,result);result["Success"]=true;return 0;
            }
            var binding = ready.GetProperty("status").GetProperty("inputBindingId").GetString(); result["Binding"] = binding;
            object Prompt(string command, string id, string text) => new { command, operationId=id, operationKind="turn", operationRevision="neutral-1", inputBindingId=binding, text, appendEnter=true };
            string? Disposition(JsonElement r) => r.GetProperty("promptDelivery").GetProperty("disposition").GetString();
            void Require(bool condition, string failure) { if (!condition) throw new InvalidOperationException(failure); }
            async Task Idle() {
                for (var i=0;i<150;i++) { if ((await Rpc(new { command="status" })).GetProperty("status").GetProperty("ready").GetBoolean()) return; await Task.Delay(10); }
                throw new TimeoutException("Actual view did not return to empty idle.");
            }
            if(production) {
                await using var competing=await GmWorkerRunLedger.OpenCoordinatorAsync(new(Path.Combine(folder,"root")));
                Require(competing==null,"Disabled helpers lost the retained original worker inventory.");
                result["OriginalWorkerInventoryRetained"]=true;
            }
            var originalSession=(object?)declaredOriginal ?? type.GetField("_pty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            if(mode.StartsWith("production-main-relay-",StringComparison.Ordinal)) {
                if(mode=="production-main-relay-http-reads") {
                    Require(ready.GetProperty("status").GetProperty("ready").GetBoolean(),"Original relay did not become ready from its own output.");
                    await RunOriginalOwnerHttpReadsAsync(folder,host!,type,Rpc,result);result["Success"]=true;return 0;
                }
                if(mode=="production-main-relay-reviewer-settings")await RunActiveRelaySettingsAsync(folder,Rpc,result);
                else if(mode is "production-main-relay-reviewer" or "production-main-relay-reviewer-reply-loss")await RunDetachedReviewerAsync(folder,Rpc,result,mode.EndsWith("-reply-loss",StringComparison.Ordinal));
                else await RunReusableRelayAsync(mode,folder,host!,type,Rpc,result);result["Success"]=true;return 0;
            }
            if(mode=="production-main-console-pending-availability") {
                await RunPendingAvailabilityAsync(folder,host!,type,Rpc,(IOwnedTerminalSession)originalSession,result);
                result["Success"]=true;return 0;
            }
            if(mode is "production-main-console-continue" or "production-main-console-continue-pty") {
                await RunActualConsoleContinueAsync(folder,host!,type,Rpc,(IOwnedTerminalSession)originalSession,result,mode=="production-main-console-continue-pty");
                result["Success"]=true;return 0;
            }
            if(mode=="production-main-console-runtime") {
                await RunConsoleRuntimeAsync(folder,host!,type,Rpc,(IOwnedTerminalSession)originalSession,result);
                result["Success"]=true;return 0;
            }
            if(mode.StartsWith("production-main-load-",StringComparison.Ordinal)) {
                await RunProductionLoadAsync(mode,folder,host,type,Rpc,(IOwnedTerminalSession)originalSession,result);
                result["Success"]=true; return 0;
            }
            if(mode=="terminal-root-exit-admission") {
                Require((await Rpc(new {command="addText",text="root-exit\r"})).GetProperty("ok").GetBoolean(),"Controlled root-exit command refused.");
                await ((IOwnedTerminalSession)originalSession).RootExited.WaitAsync(TimeSpan.FromSeconds(2));
                // No RunAsync polling loop: exact original exit itself must close admission.
                Require(!(await Rpc(new {command="setReady",ready=true})).GetProperty("ok").GetBoolean(),"Completed original root exit borrowed old reliable view.");
                Require(Disposition(await Rpc(Prompt("dispatchPrompt","after-exit","must-not-write")))=="not-written","Root exit admitted automatic input.");
                Require(!(await Rpc(new {command="addText",text="must-not-write"})).GetProperty("ok").GetBoolean(),"Root exit admitted manual input.");
                Require(!(await Rpc(new {command="resize",columns=93,rows=31})).GetProperty("ok").GetBoolean(),"Root exit admitted resize.");
                Require(ReferenceEquals(originalSession,type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)),"Root exit dropped original owned descendants.");
                result["RootExitAdmissionClosed"]=true;return 0;
            }
            if(mode=="terminal-authority-loss") {
                var owner=(BookOfEternityClient.Services.GmWorkers.NativeLineageOwner)typeof(LinuxOwnedTerminalSession).GetField("_owner",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(originalSession)!;
                var supervisor=(System.Diagnostics.Process)owner.GetType().GetField("_supervisor",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(owner)!;
                supervisor.StandardOutput.Close();
                // Closing the actual status reader withdraws this owner, while root/master still live.
                for(var i=0;i<100 && owner.Uncertainty==null;i++)await Task.Delay(10);
                Require(owner.Uncertainty!=null,"Actual status close did not retire its observer.");
                Require(!((IOwnedTerminalSession)originalSession).RootExited.IsCompleted,"Loss negative requires live root.");
                Require(!(await Rpc(new {command="setReady",ready=true})).GetProperty("ok").GetBoolean(),"Old view accepted after original authority loss.");
                Require(Disposition(await Rpc(Prompt("dispatchPrompt","lost","must-not-write")))=="not-written","Dispatch admitted after authority loss.");
                Require(!(await Rpc(new {command="addText",text="must-not-write"})).GetProperty("ok").GetBoolean(),"Manual writer admitted after original authority loss.");
                Require(ReferenceEquals(originalSession,type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)),"Authority loss removed original session.");
                result["LiveAuthorityLossBlocked"]=true;return 0;
            }
            if (mode is "terminal-uncertain" or "production-main-uncertain") {
                var owner=typeof(LinuxOwnedTerminalSession).GetField("_owner", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(originalSession)!;
                await (Task)owner.GetType().GetMethod("SendControlAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, ['U'])!;
                try { await (Task)Invoke("StopShellAsync")!; throw new InvalidOperationException("Uncertain original owner was accepted."); }
                catch (TimeoutException) { }
                Require(ReferenceEquals(originalSession,type.GetField("_pty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)),"Original Uncertain owner lost.");
                Require(!(await Rpc(new { command="setReady", ready=true })).GetProperty("ok").GetBoolean(),"Uncertain owner became ready.");
                if(production) {
                    var retained=(GmSessionRunCoordinator)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                    var retainedIdentity=retained.Identity;
                    result["UncertainOriginalMainIdentity"]=retainedIdentity;
                    Require(retained.RetainsAuthority && retained.IsUncertain && retained.AdmissionClosed && retained.Record!.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain,"Scoped stop failure reopened logical main authority.");
                    result["InitialUncertainDurableDisposition"]=retained.Record.Disposition.ToString();
                    // Failure can arrive after BeginStop published Stopping. The
                    // same original cleanup may settle metadata; no input replay.
                    try { await (Task)Invoke("StopShellAsync")!; throw new InvalidOperationException("Uncertain original owner was accepted on cleanup settlement."); }
                    catch(TimeoutException) { }
                    Require(retained.RetainsAuthority && retained.IsUncertain && retained.Record.Disposition==GmSessionRunDisposition.Uncertain,"Original cleanup failed to retain durable Uncertain.");
                    Require(retained.Identity==retainedIdentity && ReferenceEquals(originalSession,type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)),"Uncertain settlement changed its original identity or terminal.");
                    result["SettledUncertainDurableDisposition"]=retained.Record.Disposition.ToString();
                    await using var excluded=await GmWorkerRunLedger.OpenCoordinatorAsync(new(Path.Combine(folder,"root")));
                    Require(excluded==null,"Uncertain main released original worker inventory.");
                    result["LogicalUncertainOriginalInventoryRetained"]=true;
                }
                result["UncertainRetained"]=true; result["Success"]=true; return 0;
            }
            if(mode=="production-main-consumers") {
                var root=Path.Combine(folder,"root");
                var consumerMain=(GmSessionRunCoordinator)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
                async Task Execute(string exe,string[] args,string name) {
                    var start=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.Combine(folder,"ship")};
                    foreach(var arg in args)start.ArgumentList.Add(arg);
                    using var child=System.Diagnostics.Process.Start(start)!;child.StandardInput.Close();
                    var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
                    var elapsed=System.Diagnostics.Stopwatch.StartNew();
                    try {await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(name=="actual-daemon-consumers"?50:8));}
                    catch (TimeoutException) {
                        if(!child.HasExited)child.Kill();
                        await child.WaitForExitAsync();
                        await File.WriteAllTextAsync(Path.Combine(folder,name+".log"),(await stdout)+"\n"+(await stderr));
                        result[name+"ElapsedSeconds"]=elapsed.Elapsed.TotalSeconds;
                        throw;
                    }
                    var output=await stdout;var error=await stderr;
                    result[name+"ElapsedSeconds"]=elapsed.Elapsed.TotalSeconds;
                    await File.WriteAllTextAsync(Path.Combine(folder,name+".log"),output+"\n"+error);
                    Require(child.ExitCode==0,"Real "+name+" failed: "+output+error);
                    Require(!((IOwnedTerminalSession)originalSession).RootExited.IsCompleted,"Consumer ended original configured CLI.");
                }
                var script=Path.Combine(folder,"console-input.json");
                await File.WriteAllTextAsync(script,"{\"steps\":[{\"kind\":\"key\",\"key\":\"Up\"},{\"kind\":\"key\",\"key\":\"Enter\"}]}");
                await Execute("dotnet",[Path.Combine(folder,"ship/BookOfEternityClient/BookOfEternityClient.dll"),root,"--plain-output","--e2e-script",script,"--e2e-artifacts",Path.Combine(folder,"console-observations")],"actual-console-health");
                var pins=(System.Collections.IDictionary)typeof(GmSessionRunCoordinator).GetField("_remotePins",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(consumerMain)!;
                Require(pins.Count>=2,"Actual console bootstrap/health did not use original remote pins.");
                foreach(var p in pins.Values)Require((MainOperationState)p!.GetType().GetField("State",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(p)! == MainOperationState.ClosedObserved,"Console pin did not reach ClosedObserved.");
                result["RealConsoleBootstrapAndHealthClosedObserved"]=pins.Count;
                await Execute("pwsh",["-NoProfile","-File",Path.Combine(folder,"ship/BookOfEternityClient/m1-consumers.ps1"),"-SessionPath",Path.Combine(root,"game_session"),"-EvidencePath",Path.Combine(folder,"consumer-boundaries.json")],"actual-daemon-consumers");
                using var observations=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(folder,"consumer-boundaries.json")));
                var initialConnections=observations.RootElement.GetProperty("connections");
                var dispatchConnections=observations.RootElement.GetProperty("dispatchConnections");
                Require(initialConnections.GetArrayLength()==5 && dispatchConnections.GetArrayLength()==4,"Unexpected actual fixture operation count.");
                var pinIds=new HashSet<string>(StringComparer.Ordinal);
                var closeIds=new HashSet<string>(StringComparer.Ordinal);
                var operationIds=new HashSet<string>(StringComparer.Ordinal);
                result["RetainedOriginalPinCount"]=pins.Count;
                foreach(var item in initialConnections.EnumerateArray().Concat(dispatchConnections.EnumerateArray())) {
                    var close=JsonSerializer.Deserialize<MainOperationClose>(item.GetProperty("close"),MainOperationReader.Json)!;
                    var receipt=consumerMain.QueryRemoteOperation(close);
                    Require(GmSessionRunValidation.IdentityMatches(close.Identity,consumerMain.Identity) && receipt.Ok &&
                        receipt.State==MainOperationState.ClosedObserved && close.Outcome==MainOperationOutcome.Completed && !close.ClosingFailed &&
                        pinIds.Add(close.PinId) && closeIds.Add(close.CloseId) && operationIds.Add(close.OperationId),
                        "Consumer receipt failed identity/completion/uniqueness or retained close: "+receipt.State+" "+receipt.Error);
                }
                await Idle();
                var loadedConfig=JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(root,"game_session/config.json")));
                using(loadedConfig) {
                    var settings=JsonSerializer.Deserialize<BookOfEternityClient.Configuration.GameSettings>(loadedConfig.RootElement,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
                    Require(settings.GmCliLaunchCommand==ready.GetProperty("status").GetProperty("cliLaunchCommand").GetString() && settings.GmBridgeShellWorkingDirectory==ready.GetProperty("status").GetProperty("shellWorkingDirectory").GetString(),"Consumer changed configured command/model/arguments/cwd.");
                }
                result["InstalledConsumerWorkingDirectory"]=Path.Combine(folder,"ship");
                result["ConfiguredCommandModelArgumentsCwdPreservedAfterConsumers"]=true;
                result["ActualDaemonTurnQteRepairBootstrapStatusPins"]=5;
                result["ActualDaemonDispatchPins"]=4;
                Require(ReferenceEquals(originalSession,type.GetField("_pty",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)),"Real consumers switched original terminal.");
                var stop=await Rpc(new {command="shutdown",rootKey=consumerMain.Identity.RootKey,expectedMainIdentity=consumerMain.Identity});
                Require(stop.GetProperty("ok").GetBoolean(),"Consumer original scoped stop unconfirmed.");
                result["Success"]=true;return 0;
            }
            var first=await Rpc(Prompt("dispatchPrompt","first","one Ж😀"));
            Require(Disposition(first)=="submission-observed","First original T042 submission not observed: "+first); await Idle();
            Require(Disposition(await Rpc(Prompt("dispatchPrompt","first","one Ж😀")))=="submission-observed","Retained duplicate changed outcome.");
            var second=await Rpc(Prompt("dispatchPrompt","second","two"));
            Require(Disposition(second)=="submission-observed","Second original T042 submission not observed: "+second); await Idle();
            Require(ReferenceEquals(originalSession,type.GetField("_pty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)),"Two prompts used another process/session.");
            result["TwoDispatchesOneSession"]=true;
            await Rpc(new { command="addText", text="draft" });
            Require(Disposition(await Rpc(Prompt("dispatchPrompt","draft","automatic")))=="not-written","Manual draft was overwritten.");
            Require(!(await Rpc(new { command="setReady", ready=true })).GetProperty("ok").GetBoolean(),"Nonempty draft was accepted as idle.");
            await Rpc(new { command="addText", text="\u007f\u007f\u007f\u007f\u007f" }); await Task.Delay(50);
            Require((await Rpc(new { command="setReady", ready=true })).GetProperty("ok").GetBoolean(),"Explicit manual backspace did not restore idle.");
            result["DraftPreserved"]=true;
            var gate=(SemaphoreSlim)type.GetField("_promptGate",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!;
            async Task Admitted() { for(var i=0;i<100;i++) { if((int)type.GetField("_admittedPrompts",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host)!>0)return;await Task.Delay(5); } throw new TimeoutException("Queued operation not admitted."); }
            await gate.WaitAsync();
            try {
                var queued=Rpc(Prompt("dispatchPrompt","cancel","cancelled")); await Admitted();
                await Rpc(Prompt("cancelPrompt","cancel","cancelled"));
                Require(Disposition(await queued)=="queued-cancelled","Real pipe cancel reached another operation."); result["CancelledViaPipe"]=true;
            } finally { gate.Release(); }
            await gate.WaitAsync();
            Task<JsonElement>? manual=null;
            try {
                var queued=Rpc(Prompt("dispatchPrompt","takeover","automatic")); await Admitted();
                manual=Rpc(new { command="addText",text="m" });
                Require(Disposition(await queued)=="queued-cancelled","Real pipe manual takeover failed."); result["TakeoverViaPipe"]=true;
            } finally { gate.Release(); }
            await manual!;
            for(var i=0;i<100;i++) { var view=(await Rpc(new {command="diagnostics"})).GetProperty("diagnostics").GetProperty("visibleScreenText").GetString();if(view?.Contains("> m",StringComparison.Ordinal)==true)break;await Task.Delay(5); }
            Require(!(await Rpc(new { command="setReady", ready=true })).GetProperty("ok").GetBoolean(),"Manual takeover draft was discarded.");
            await Rpc(new { command="resize", columns=93, rows=31 });
            result["ActualResizeViaPipe"]=true;
            var main=(GmSessionRunCoordinator?)type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host);
            var stopped=production?await Rpc(new {command="shutdown",rootKey=main!.Identity.RootKey,expectedMainIdentity=main.Identity}):await Rpc(new {command="stopTerminal"});
            var proof=stopped.GetProperty("status").GetProperty("terminalStop");
            Require(proof.GetProperty("state").GetString()=="stopped-within-scope" && proof.GetProperty("cleanupComplete").GetBoolean() && !stopped.GetProperty("status").GetProperty("terminalOwnerRetained").GetBoolean(),"Real scoped-stop RPC did not retire its original owner.");
            result["ScopedStopViaPipe"]=true; result["Success"]=true;
            return 0;
        }
        catch (Exception ex) {
            result["Failure"] = ex.ToString();
            journal?.Record("primary_failure", result);
            return 1;
        }
        finally {
            journal?.Record("before_cleanup", result);
            if (host != null) {
                try {
                    var original=type.GetField("_mainRun",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(host) as GmSessionRunCoordinator;
                    using (journal?.Measure("NativeTerminalFixture.Cleanup.StopShell")) await (Task)Invoke("StopShellAsync")!;
                    result["ScopedRetired"] = type.GetField("_pty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host) == null;
                    if(mode.StartsWith("production-main-config-recovery-",StringComparison.Ordinal) && original!=null) {
                        result["OriginalConfigRunStopped"]=original.Record?.Disposition==GmSessionRunDisposition.Stopped && !original.RetainsAuthority;
                        if(!(bool)result["OriginalConfigRunStopped"]!)throw new InvalidOperationException("Original config-run coordinator was not fully retired.");
                    }
                }
                catch (Exception ex) { result["CleanupFailure"] = ex.ToString(); journal?.Record("cleanup_failure", result); }
            }
            using (journal?.Measure("NativeTerminalFixture.Cleanup.CancelServer")) await serverCancellation.CancelAsync();
            if (server != null) { using (journal?.Measure("NativeTerminalFixture.Cleanup.JoinServer")) await server; }
            if (host is IDisposable disposable) { using (journal?.Measure("NativeTerminalFixture.Cleanup.DisposeHost")) disposable.Dispose(); }
            await File.WriteAllTextAsync(Path.Combine(folder, "scenario.json"), JsonSerializer.Serialize(result));
            journal?.Complete();
        }
    }

}
