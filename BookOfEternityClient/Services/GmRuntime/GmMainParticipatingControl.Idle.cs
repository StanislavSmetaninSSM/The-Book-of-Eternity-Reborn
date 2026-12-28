using System.Globalization;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services.GmRuntime;

internal static partial class GmMainParticipatingControl
{
    // This fixed preflight neither dispatches a request nor owns a writable
    // scope in PowerShell. Its response becomes usable only after disposal and
    // closure of the same Main admission. No lease spans an IPC exchange.
    internal static async Task<int> RunIdleObservationAsync(FileSystemManager files, Stream output, Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default)
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException();

        // The fixed observer is also an original participating caller.
        // Once its own Active grant exists, a supported exact Main record
        // constructor hold must not turn into an unknown lost reply. Reuse
        // the existing per-flow retained record wait; it rechecks the same
        // original owner on every retry and never repeats observation DATA
        // or a recovery operation. Only the actual launcher needs pulses.
        using var recordWaitScope=files.BeginParticipatingRecordWaitScope();
        var pulse=onPreSendWait==null?null:MainOperationReader.CreateCurrentGenerationWaitPulse(output);
        recordWaitScope.Current=new FileSystemManager.ParticipatingRecordWait(
            ()=>{
                try{pulse?.Invoke().GetAwaiter().GetResult();}
                catch(Exception failure) when(failure is IOException or OperationCanceledException or ObjectDisposedException)
                {throw new InvalidDataException("Original idle record wait lost its reply caller.",failure);}
            },static()=>{});
        IdleObservation? observation = null;
        var outcome = MainOperationOutcome.Failed;
        bool remote, closeObserved;
        MainOperationClose? terminalClose;
        await using (var main = files.BeginParticipatingMainAdmission(captureStagedDaemonIdleSelection:true))
        {
            try { await main.AcquireAsync(deferBrowserIntentSharing: true, onPreSendWait:onPreSendWait,earlyCancellation:earlyCancellation); }
            catch (Exception failure) when (!main.Acquired && !main.OwnsRemote &&
                (files.IsPreEffectBrowserPhaseRefusal(failure, initialOnly: true) ||
                 failure is TrustedLocalFilePublication.BrowserIntentProbeBusyException or GmSessionRunPersistence.MetadataPublicationBusy or
                     GmSessionRunPersistence.MainRecordOpenBusy or GmMainOperationClient.PreSendStatusBusy))
            {
                await MainOperationReader.WriteAsync(output, new
                { ok = true, state = "idle-deferred-before-admission" }, CancellationToken.None);
                return 0;
            }
            try
            {
                FileSystemManager.CanonicalWriteLease? lease;
                try { lease = await files.AcquireStagedOrOptionalDaemonObservationAsync(main,pulse,earlyCancellation); }
                catch (Exception failure) when (files.IsPreEffectBrowserPhaseRefusal(failure)) { lease = null; }
                await using (lease)
                {
                    if (lease != null)
                    {
                        var generation = files.ReadExistingSessionGeneration(lease)
                            ?? throw new InvalidDataException("Idle observation requires an existing generation.");
                        var scope = new GmHelperCanonicalScope(files, lease, canWrite: false);
                        var pendingKind = scope.Kind("input/turn_request.json");
                        const string status = "game_state/control/gm_daemon_status.json";
                        var statusExists = scope.Kind(status) != TrustedLocalNamespaceKind.Missing;
                        string? turnKey = null;
                        if (pendingKind == TrustedLocalNamespaceKind.File)
                        {
                            var bytes = await scope.ReadAsync("input/turn_request.json")
                                ?? throw new IOException("Idle observation lost its pending request.");
                            turnKey = TryProjectIdleTurnKey(bytes);
                        }

                        if (!files.IsCurrentSessionGeneration(lease, generation))
                            throw new IOException("Idle observation generation changed.");
                        files.VerifyCurrentSessionOperation(lease);
                        observation = new(generation, pendingKind != TrustedLocalNamespaceKind.Missing,
                            turnKey, statusExists);
                    }
                }
                // Reaching this assignment also proves physical lease disposal.
                outcome = observation == null ? MainOperationOutcome.Cancelled : MainOperationOutcome.Completed;
            }
            catch (Exception failure)
            {
                // Acquisition can surface retained publication recovery errors.
                var terminalOutcome = failure is CoordinatedStatePublicationUncertainException
                    ? MainOperationOutcome.Uncertain : MainOperationOutcome.Failed;
                try { await main.CompleteAsync(terminalOutcome, closingFailed: false); }
                catch (Exception close) { failure.Data["MainOperationCloseFailure"] = close; }
                throw;
            }

            var expectedClose = main.DescribeClose(outcome, closingFailed: false);
            await main.CompleteAsync(outcome, closingFailed: false);
            remote = main.WasRemote;
            terminalClose = main.TerminalClose;
            closeObserved = main.CloseObserved;
            if (remote && (!closeObserved || !main.OwnsRemote || expectedClose == null ||
                terminalClose != expectedClose ||
                (observation != null && terminalClose.Identity.GenerationId != observation.Generation)))
                throw new IOException("Original idle observation close is unconfirmed.");
        }

        await MainOperationReader.WriteAsync(output, new
        {
            ok = true,
            state = observation == null ? "idle-deferred" : "idle-observed",
            completionKind = remote ? "original-main" : "local",
            localScopeCompleted = !remote,
            closeObserved,
            terminalClose,
            observation
        }, CancellationToken.None);
        return 0;
    }

    private sealed record IdleObservation(string Generation, bool HasPending, string? TurnKey, bool StatusExists);

    // Only known ordinary prompt identities can suppress a poll. Anything
    // malformed or outside the simple typed shape takes the original path,
    // which applies the existing parser and validates the signed context.
    private static string? TryProjectIdleTurnKey(byte[] bytes)
    {
        try
        {
            var offset = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
            using var document = JsonDocument.Parse(bytes.AsMemory(offset));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            string? sessionId = null, requestId = null;
            int? turnNumber = null;
            foreach (var entry in document.RootElement.EnumerateObject())
            {
                if (entry.Name.Equals("sessionId", StringComparison.OrdinalIgnoreCase))
                {
                    // A new session begins with a GUID, but GameLoop also
                    // restores exact saved session identities as strings. The
                    // advisory delimiter key must preserve those identities
                    // rather than forcing a valid restored turn into the
                    // unkeyed observer route. This is not admission authority.
                    if (!entry.NameEquals("sessionId") || sessionId != null ||
                        entry.Value.ValueKind != JsonValueKind.String) return null;
                    var value = entry.Value.GetString();
                    if (string.IsNullOrWhiteSpace(value) || value != value.Trim() ||
                        value.Contains('|') || value.Any(char.IsControl)) return null;
                    sessionId = value;
                }
                else if (entry.Name.Equals("requestId", StringComparison.OrdinalIgnoreCase))
                {
                    if (!entry.NameEquals("requestId") || requestId != null ||
                        entry.Value.ValueKind != JsonValueKind.String ||
                        !Guid.TryParse(entry.Value.GetString(), out _)) return null;
                    requestId = entry.Value.GetString();
                }
                else if (entry.Name.Equals("turnNumber", StringComparison.OrdinalIgnoreCase))
                {
                    if (!entry.NameEquals("turnNumber") || turnNumber != null || entry.Value.ValueKind != JsonValueKind.Number ||
                        !entry.Value.TryGetInt32(out var number) || number <= 0) return null;
                    turnNumber = number;
                }
            }
            return sessionId == null || requestId == null || turnNumber == null
                ? null : sessionId + "|" + requestId + "|" + turnNumber.Value.ToString(CultureInfo.InvariantCulture);
        }
        catch (JsonException) { return null; }
    }
}
