using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Services.GmRuntime;

// A cooperating script uses this one retained process/connection for its whole
// operation. It is not a general writer, journal, launcher or cold recovery API.
internal static partial class GmMainParticipatingControl
{
    private const int FrameLimit = 4 * 1024 * 1024;
    private sealed class Command
    {
        [JsonRequired] public long Sequence { get; set; }
        public string? Action { get; set; }
        public string? Path { get; set; }
        public string? Bytes { get; set; }
        public string? Transfer { get; set; }
        public bool DigestProgress { get; set; }
        public bool ContentionProgress { get; set; }
        public long Length { get; set; }
        public long Offset { get; set; }
        public string? Hash { get; set; }
        public MainOperationOutcome? Outcome { get; set; }
    }

    internal static async Task<int?> TryRunAsync(string[] args)
    {
        if (!args.Contains("--gm-main-operation", StringComparer.Ordinal)) return null;
        try
        {
            var idleHeartbeat = OperatingSystem.IsLinux() && args.Length == 4 && args[3] == "--idle-heartbeat";
            var idleObserve = OperatingSystem.IsLinux() && args.Length == 4 && args[3] == "--idle-observe";
            var repairWait=args.Length==4 && args[3]=="--repair-wait";
            var readyWait=args.Length==4 && (args[3]=="--ready-wait" || repairWait);
            var stopExpectation=args.Length==4 && args[3]=="--stop-expectation";
            if ((!idleHeartbeat && !idleObserve && !readyWait && !stopExpectation && args.Length != 3) || args[0] != "--gm-main-operation" || args[1] != "--root" || !Directory.Exists(args[2]))
                throw new InvalidDataException("Participating control requires an existing explicit root.");
            // The foreground PowerShell caller owns Ctrl+C and sends the actual
            // immutable close. Keep this retained connection alive for that close;
            // stdin loss still follows the ordinary Unresolved path below.
            using var earlyCancellation = new CancellationTokenSource();
            using var foregroundInterrupt = OperatingSystem.IsLinux()
                ? PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
                {
                    context.Cancel = true;
                    // Only the no-frame admission path observes this token.
                    // After IPC begins the caller still supplies the actual close.
                    earlyCancellation.Cancel();
                })
                : null;
            var output = Console.OpenStandardOutput();
            var publishPreSendWait = MainOperationReader.CreatePreAdmissionWaitPulse(output);
            if(stopExpectation)
            {
                // Read-only standalone binding: no FileSystemManager setup,
                // participating connection, command or owner publication.
                var identity=await GmSessionRunPersistence.ReadOriginalStopExpectationAsync(args[2],earlyCancellation.Token,publishPreSendWait);
                await MainOperationReader.WriteAsync(output,new {ok=true,state="original-stop-expectation",sequence=0,identity},earlyCancellation.Token);
                return 0;
            }
            var files = new FileSystemManager(args[2], NullLogger<FileSystemManager>.Instance);
            using var repairParticipation = repairWait ? files.BeginBrowserRepairParticipation() : null;
            if (idleObserve)
                return await RunIdleObservationAsync(files, output, publishPreSendWait,earlyCancellation.Token);
            Func<Task>? generationWait=idleHeartbeat?null:readyWait
                ? MainOperationReader.CreateCurrentGenerationWaitPulse(output) : (static()=>Task.CompletedTask);
            return await RunAsync(files, Console.OpenStandardInput(), output, idleHeartbeat, publishPreSendWait,
                earlyCancellation.Token,generationWait,recordWaitNegotiated:readyWait);
        }
        catch (Exception failure)
        {
            // Fixed diagnostic: no source data, credentials or uncontrolled exception text.
            var phase=failure.Data["ParticipatingAdmissionPhase"] is "original-connection" or "read-record" or "read-endpoint" ? (string)failure.Data["ParticipatingAdmissionPhase"]! : "local-admission";
            var site=new System.Diagnostics.StackTrace(failure).GetFrames()?.Select(f=>f.GetMethod()?.DeclaringType?.Name+"."+f.GetMethod()?.Name)
                .Select(n=>n?.Contains("AcquireAsync",StringComparison.Ordinal)==true?"AcquireAsync":n?.Contains("Validate",StringComparison.Ordinal)==true?"Validate":n?.Contains("ReadBounded",StringComparison.Ordinal)==true?"ReadBounded":n?.Contains("GmSessionRunPersistence.Read",StringComparison.Ordinal)==true?"Read":null)
                .FirstOrDefault(n=>n!=null)??"unspecified";
            Console.Error.WriteLine($"Original participating operation refused or continuation unconfirmed ({failure.GetType().Name}; {phase}; {site}).");
            return 2;
        }
    }

    internal static async Task<int> RunAsync(FileSystemManager files, Stream input, Stream output, bool idleHeartbeat = false, Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default,
        Func<Task>? onCurrentGenerationWait=null,bool recordWaitNegotiated=false)
    {
        var diagnosticNonce=MainOperationFailureDiagnostic.ReadNonce();
        MainOperationClose? originalProjection=null;
        var reader = new MainOperationReader(input);
        using var originalReaderLifetime=new CancellationTokenSource();
        Task<Command?>? pendingBeforeReady=null;
        async Task ValidateCompletedBeforeReadyInput()
        {
            if(pendingBeforeReady?.IsCompleted!=true)return;
            var command=await pendingBeforeReady;
            if(command==null)throw new IOException("Participating caller ended before original Ready.");
            if(command.Sequence!=1 || command.Action!="close" || command.Outcome!=MainOperationOutcome.Cancelled)
                throw new InvalidDataException("Only the original queued cancellation may precede Ready.");
        }
        async Task WaitForCurrentGeneration()
        {
            // One read may start while the exact Active admission waits. A
            // queued close stays on this original reader; no body is executed
            // and no second frame is read until Ready is actually written.
            pendingBeforeReady ??= reader.ReadAsync<Command>(originalReaderLifetime.Token,FrameLimit);
            await ValidateCompletedBeforeReadyInput();
            await onCurrentGenerationWait!();
        }
        FileSystemManager.ParticipatingRecordWait MakeRecordWait(Func<Task> observe,Action validate) =>
            new(()=>observe().GetAwaiter().GetResult(),validate);
        using var recordWaitScope=recordWaitNegotiated?files.BeginParticipatingRecordWaitScope():null;
        if(recordWaitScope!=null&&onCurrentGenerationWait!=null)
        {
            // This phase may also run under original generation bootstrap.
            // A peer/pipe abort must never become retryable rolled-back IO.
            async Task ObserveReadyRecordWait()
            {
                try {await WaitForCurrentGeneration();}
                catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
                {throw new InvalidDataException("Original readiness record wait lost its caller.",error);}
            }
            void ValidateReadyRecordWait()
            {
                try {ValidateCompletedBeforeReadyInput().GetAwaiter().GetResult();}
                catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
                {throw new InvalidDataException("Original readiness record wait lost its caller.",error);}
            }
            recordWaitScope.Current=MakeRecordWait(ObserveReadyRecordWait,ValidateReadyRecordWait);
        }
        using var daemon = new DaemonExchange
        {
            // Intermediate digest DATA observation only; the final reply is
            // still sent once by the original command owner below.
            WriteDigestProgressAsync = (command, digestBytes) =>
                MainOperationReader.WriteAsync(output,
                    new { sequence = command.Sequence, transfer = command.Transfer, digestBytes }, CancellationToken.None)
        };
        var explicitClose = false;
        var bodyEntered = false;
        Func<Task>? originalCloseWait=null;
        bool closeProgressTransportLost=false;
        long sequence = 0;
        MainOperationOutcome outcome = MainOperationOutcome.Completed;
        var publicationUncertain = false;
        MainOperationClose? terminalClose = null;
        var closeObserved = false;
        var remoteAdmission = false;
        var localScopeCompleted = false;
        var closeReplyAttempted = false;
        async Task ReplyCloseAsync(bool continuationFailed)
        {
            closeReplyAttempted = true;
            if(closeProgressTransportLost)throw new InvalidDataException("Original close progress transport was lost.");
            await MainOperationReader.WriteAsync(output,
                new { ok = closeObserved || localScopeCompleted, state = closeObserved || localScopeCompleted ? "closed-observed" : "close-unconfirmed", sequence,
                    completionKind = remoteAdmission ? "original-main" : "local", localScopeCompleted, effectiveOutcome = outcome,
                    terminalClose, closeObserved, continuationFailed }, CancellationToken.None);
        }
        try
        {
            await SessionOperationContext.RunParticipatingCurrentSessionAsync(files, async () =>
            {
                try
                {
                bodyEntered = true;
                await ValidateCompletedBeforeReadyInput();
                originalProjection=files.DescribeMainOperationClose(MainOperationOutcome.Completed,false);
                MainOperationFailureDiagnostic.Mark(diagnosticNonce,files.BasePath,"helper-before-ready",close:originalProjection);
                await MainOperationReader.WriteAsync(output, new { ok = true, state = "active", sequence, originalClose = originalProjection }, CancellationToken.None);
                MainOperationFailureDiagnostic.Mark(diagnosticNonce,files.BasePath,"helper-ready-written",close:originalProjection);
                if(recordWaitScope!=null)recordWaitScope.Current=null; // no command has been read
                while (true)
                {
                    var command = await (pendingBeforeReady??reader.ReadAsync<Command>(CancellationToken.None, FrameLimit))
                        ?? throw new IOException("Participating caller lost before terminal close.");
                    pendingBeforeReady=null;
                    if (command.Sequence != checked(sequence + 1)) throw new InvalidDataException("Unexpected control sequence.");
                    sequence = command.Sequence;
                    if (command.Action == "close")
                    {
                        if (command.Outcome == null || !Enum.IsDefined(command.Outcome.Value)) throw new InvalidDataException("Missing close outcome.");
                        outcome = publicationUncertain ? MainOperationOutcome.Uncertain : command.Outcome.Value; explicitClose = true;
                        if(command.ContentionProgress)
                        {
                            var pulse=MainOperationReader.CreateCommandSharingWaitPulse(output,sequence,"close");
                            void ValidateCloseWait()
                            {
                                if(pendingBeforeReady?.IsCompleted!=true)return;
                                closeProgressTransportLost=true;
                                throw new InvalidDataException("Original close caller ended before settlement.");
                            }
                            originalCloseWait=async()=>{
                                // The close was received once and its outcome is
                                // frozen. A lost response never authorizes a
                                // second close or repetition of the mutation.
                                pendingBeforeReady ??= reader.ReadAsync<Command>(originalReaderLifetime.Token,FrameLimit);
                                ValidateCloseWait();
                                try {await pulse();}
                                catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
                                {
                                    closeProgressTransportLost=true;
                                    throw new InvalidDataException("Original close progress transport failed.",error);
                                }
                                ValidateCloseWait();
                            };
                            if(recordWaitScope!=null)recordWaitScope.Current=MakeRecordWait(originalCloseWait,ValidateCloseWait);
                        }
                        return 0;
                    }
                    var result = new CommandResult();
                    var blockedByPriorUncertainty = publicationUncertain;
                    var invalidPendingCommand=false;
                    if (!blockedByPriorUncertainty)
                    {
                        try {
                                Func<Task>? observe=null;
                                Action? validateWait=null;
                                if(command.ContentionProgress && command.Action is "write" or "append" or "delete" or "directory" or "daemon-request-end")
                                {
                                    var pulse=MainOperationReader.CreateCommandSharingWaitPulse(output,sequence,command.Action);
                                    validateWait=()=>{
                                        if(pendingBeforeReady?.IsCompleted!=true)return;
                                        invalidPendingCommand=true;
                                        // A transport/peer abort is NOT an ordinary transient file
                                        // IOException eligible for a new publication attempt.
                                        throw new InvalidDataException("Participating caller ended or pipelined before original command settled.");
                                    };
                                    observe=async()=>{
                                        // One original reader across this command and the next loop.
                                        pendingBeforeReady ??= reader.ReadAsync<Command>(originalReaderLifetime.Token,FrameLimit);
                                        validateWait();
                                        try { await pulse(); }
                                        catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
                                        {
                                            invalidPendingCommand=true;
                                            throw new InvalidDataException("Original command progress transport failed.",error);
                                        }
                                        validateWait();
                                    };
                                }
                                if(recordWaitScope!=null&&observe!=null&&validateWait!=null)
                                    recordWaitScope.Current=MakeRecordWait(observe,validateWait);
                                if(command.Action?.StartsWith("daemon-",StringComparison.Ordinal)==true)
                                    result.Fields=await daemon.HandleAsync(files,command,result,observe,validateWait);
                                else
                                {
                                    if(daemon.HasPending)throw new InvalidDataException("A daemon exchange is incomplete.");
                                    await MutateAsync(files, command, result,observe,validateWait);
                                }
                        }
                        catch (Exception failure) { result.Failure = failure;
                            MainOperationFailureDiagnostic.Report(diagnosticNonce,"command",null,failure,projection:originalProjection,sequence:sequence,action:command.Action,owner:originalProjection?.Identity);
                        }
                        finally{if(recordWaitScope!=null)recordWaitScope.Current=null;}
                        publicationUncertain = result.Publication?.Disposition == TrustedLocalPublicationDisposition.Uncertain;
                    }
                    if(invalidPendingCommand)
                    {
                        if(publicationUncertain)outcome=MainOperationOutcome.Uncertain;
                        throw new IOException("Original caller left its command or sent an early second command.",result.Failure);
                    }
                    // Capture belongs to this command, not the whole body. A valid
                    // uncertain reply retains this connection for its original close.
                    var committed = result.Publication?.Disposition == TrustedLocalPublicationDisposition.Committed;
                    var fields=result.Fields??new Dictionary<string,object?>();
                    fields["ok"]=!blockedByPriorUncertainty&&result.Failure==null;
                    fields["sequence"]=sequence;
                    fields["publicationDisposition"]=result.Publication?.Disposition.ToString();
                    fields["cleanupPending"]=committed&&result.Publication?.Failure!=null;
                    fields["commandFollowUpRequired"]=committed&&result.Failure!=null;
                    fields["blockedByPriorUncertainty"]=blockedByPriorUncertainty;
                    fields["daemonReadRefused"]=result.ReadRefused;
                    if (!blockedByPriorUncertainty && result.Publication == null && result.InitialOwnerContention is { } owner &&
                        originalProjection?.Identity.GenerationId == owner.Generation)
                        fields["initialOwnerContention"] = new { actionId = owner.ActionId, generation = owner.Generation,
                            phase = owner.Phase, memberPath = "input/turn_request.json" };
                    if (!blockedByPriorUncertainty && result.Publication == null && result.TerminalProcessingRefusal is { } handoff &&
                        originalProjection?.Identity.GenerationId == handoff.Generation)
                        fields["terminalProcessingHandoff"] = handoff.MemberPath is { } path
                            ? (object)new { actionId = handoff.ActionId, generation = handoff.Generation, memberPath = path }
                            : new { actionId = handoff.ActionId, generation = handoff.Generation, scope = "post-dispatch-snapshot" };
                    await MainOperationReader.WriteAsync(output,fields,CancellationToken.None);
                }
                }
                finally { if (!explicitClose) files.MarkMainOperationUnresolved(); }
            }, () => outcome, (close, observed, remote) => { terminalClose = close; closeObserved = observed; remoteAdmission = remote; },
                beforeCurrentGeneration: diagnosticNonce==null ? null : _ => { MainOperationFailureDiagnostic.Mark(diagnosticNonce,files.BasePath,"canonical-current-generation-lease-acquired"); return Task.CompletedTask; },
                idleDaemonBootstrap: idleHeartbeat,onPreSendWait:onPreSendWait,earlyCancellation:earlyCancellation,
                onCurrentGenerationWait:onCurrentGenerationWait==null?null:WaitForCurrentGeneration,
                getOriginalFinalizationWait:()=>originalCloseWait);
            // Successful return includes actual bound finalization and scoped
            // disposal. A guarded local scope does not invent a remote receipt.
            localScopeCompleted = !remoteAdmission;
            await ReplyCloseAsync(false);
            return 0;
        }
        catch (IdleDaemonBootstrapBusyException failure) when (
            idleHeartbeat && sequence == 0 && originalProjection is null &&
            remoteAdmission && closeObserved && terminalClose is { Outcome: MainOperationOutcome.Cancelled, ClosingFailed: false } &&
            !failure.Data.Contains("MainOperationCloseFailure"))
        {
            // A completed original cancellation, never a usable Ready context.
            await MainOperationReader.WriteAsync(output, new { ok = false, state = "idle-deferred",
                sequence, terminalClose, closeObserved }, CancellationToken.None);
            return 0;
        }
        catch(Exception failure)
        {
            MainOperationFailureDiagnostic.Report(diagnosticNonce,"participating-body-or-finalization",null,failure,close:terminalClose,projection:originalProjection,sequence:sequence,owner:originalProjection?.Identity);
            // The browser preflight can defer this NEW observation. There was
            // no ready grant/command, and any original remote pin has already
            // closed successfully. Never use this for an admitted read, a
            // failed/unconfirmed close, or any other admission refusal.
            if (OperatingSystem.IsLinux() && !bodyEntered && sequence == 0 &&
                files.IsOriginalBrowserPhaseRefusal(failure) &&
                !failure.Data.Contains("MainOperationCloseFailure") &&
                !failure.Data.Contains("SessionFinalizationFailure") &&
                (remoteAdmission ? closeObserved && terminalClose is { ClosingFailed: false, Outcome: MainOperationOutcome.Failed } : terminalClose == null))
            {
                await MainOperationReader.WriteAsync(output,
                    new { ok = false, state = "browser-phase-deferred", sequence }, CancellationToken.None);
                return 0;
            }
            // SessionOperationContext marks transport loss below before finalization.
            // A reply loss after explicit close cannot reverse an owner receipt.
            if (!explicitClose) files.MarkMainOperationUnresolved();
            else if (terminalClose != null && !closeReplyAttempted)
            {
                // Actual attempted close and ACK remain separate even when bound
                // finalization failed. Never reconstruct them from the active grant.
                try { await ReplyCloseAsync(true); } catch { /* retain the original failure */ }
            }
            throw;
        }
        finally
        {
            if(recordWaitScope!=null)recordWaitScope.Current=null;
            if(pendingBeforeReady!=null)
            {
                originalReaderLifetime.Cancel();
                // No second reader is started. The CLI owns stdin; its original
                // process/pipe retirement ends an unresponsive abandoned read.
                try {await pendingBeforeReady.WaitAsync(TimeSpan.FromSeconds(2));}
                catch(Exception error) when(error is IOException or OperationCanceledException or TimeoutException or InvalidDataException or ObjectDisposedException or System.Text.Json.JsonException){}
            }
        }
    }

    private sealed class CommandResult
    {
        internal TrustedLocalPublicationOutcome? Publication;
        internal Exception? Failure;
        internal bool ReadRefused;
        internal (string ActionId, string Generation, string Phase)? InitialOwnerContention;
        internal (string ActionId, string Generation, string? MemberPath)? TerminalProcessingRefusal;
        internal Dictionary<string,object?>? Fields;
    }

    private static async Task MutateAsync(FileSystemManager files, Command command, CommandResult result,Func<Task>? onOriginalSharing=null,Action? validateOriginalWait=null)
    {
        var path = NormalizeControlPath(command.Path);
        if (command.Action == "write-active-daemon-status")
        {
            if (!OperatingSystem.IsLinux() || path != FileSystemManager.DaemonStatusRelativePath)
                throw new InvalidDataException("Optional daemon diagnostic requires its exact active status member.");
            await PublishActiveDaemonDiagnosticAsync(files, command, result);
            return;
        }
        await using var lease = await files.AcquireCanonicalWriteLeaseAsync(onOriginalCommandSharing:onOriginalSharing,validateOriginalCommandWait:validateOriginalWait);
        validateOriginalWait?.Invoke();
        files.EnsureWorkerGeneralMutationAllowed(lease);
        switch (command.Action)
        {
            case "directory":
                using (PhysicalFileAuthority.EnsureStableDirectory(files.BasePath, files.ResolvePath(path), "participating control")) { }
                break;
            case "write":
                result.Publication = await files.PublishOrdinaryFileWithOutcomeAsync(lease, path, Convert.FromBase64String(command.Bytes ?? throw new InvalidDataException()));
                break;
            case "append":
                result.Publication = await files.AppendOrdinaryFileWithOutcomeAsync(lease, path, new System.Text.UTF8Encoding(false, true).GetString(
                    Convert.FromBase64String(command.Bytes ?? throw new InvalidDataException())));
                break;
            case "delete": result.Publication = await files.PublishOrdinaryFileWithOutcomeAsync(lease, path, null); break;
            default: throw new InvalidDataException("Unknown participating mutation.");
        }
        if (result.Publication != null) files.RequireCommittedLocalPublication(result.Publication);
    }

    private static async Task PublishActiveDaemonDiagnosticAsync(FileSystemManager files, Command command, CommandResult result)
    {
        var bytes = Convert.FromBase64String(command.Bytes ?? throw new InvalidDataException());
        FileSystemManager.CanonicalWriteLease lease;
        try { lease = await files.AcquireIdleDaemonBootstrapLeaseAsync(); }
        catch (IdleDaemonBootstrapBusyException)
        {
            result.Fields = new() { ["daemonStatusDeferred"] = true };
            return;
        }
        await using (lease)
        {
            result.Publication = await LinuxDaemonInstanceGuard.PublishActiveDiagnosticAsync(files, lease, bytes);
            result.Fields = new() { ["daemonStatusDeferred"] = result.Publication == null };
            if (result.Publication is { } published)
            {
                files.RequireCommittedLocalPublication(published);
                if (published.Failure != null)
                    throw new IOException("Committed daemon diagnostic requires journal cleanup.", published.Failure);
            }
        }
    }

    private static string NormalizeControlPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || Path.IsPathRooted(path) ||
            path.Split('/').Any(s => s is "" or "." or "..")) throw new InvalidDataException("Invalid participating path.");
        if (path is "input" or "ready" or "output" or "game_state/control" ||
            path.StartsWith("game_state/control/", StringComparison.Ordinal) || path.StartsWith("input/", StringComparison.Ordinal) ||
            path.StartsWith("ready/", StringComparison.Ordinal) || path.StartsWith("output/", StringComparison.Ordinal)) return path;
        throw new InvalidDataException("Path is outside participating control scope.");
    }
}
