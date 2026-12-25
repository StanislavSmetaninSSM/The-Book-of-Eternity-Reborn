using System.Text.Json;
using System.Diagnostics;
using System.Text;
using BookOfEternityClient.Core;
namespace BookOfEternityClient.Services.GmRuntime;

// Observational DATA only. Never used for admission, retirement, retry or cleanup.
internal static class MainOperationFailureDiagnostic
{
    internal sealed record Observation(string Nonce,string Stage,DateTimeOffset CapturedAtUtc,long CaptureMonotonicTimestamp,GmSessionRunIdentity? OriginalOwner,MainOperationReply? OriginalPin,
        MainOperationClose? OriginalCloseProjection,MainOperationClose? TerminalClose,bool? Closing,long? Sequence,string? Action,
        string ExceptionType,string? Message,string? StackText,string? ExceptionText,
        bool CaptureComplete,string? CaptureFailure,
        string Consistency="Caller-supplied immutable observations; timestamp is DATA capture entry before text extraction, not event or authority time");
    // Per-acquisition immutable DATA, never a registry or an authority token.
    internal sealed record PhysicalLeaseContext(string Nonce, long Occurrence, string Root,
        string Purpose, MainOperationReply? OriginalPin, string Route, string? Directory);
    internal sealed record PhysicalLeaseObservation(string Nonce, long Occurrence, string Root,
        string Purpose, MainOperationReply? OriginalPin, string Stage, int Attempt,
        int ProcessId, DateTimeOffset CapturedAtUtc, long CaptureMonotonicTimestamp);
    private static long _physicalOccurrence;
    private static long _markerOccurrence;
    internal const string PhysicalRouteVariable = "BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE";
    internal const string PhysicalDirectoryVariable = "BOE_TEST_CANONICAL_LEASE_TRACE_DIR";

    // Raw-value DATA seam also distinguishes an explicit empty path from absence.
    internal static string? PhysicalRoute(string? route, string? directory)
    {
        try
        {
            if (route == "stderr") return directory == null ? route : null;
            if (route != "external" || string.IsNullOrEmpty(directory) ||
                !Path.IsPathFullyQualified(directory) ||
                directory != Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))) return null;
            return route;
        }
        catch { return null; }
    }


    internal static PhysicalLeaseContext? BeginPhysicalLease(string? nonce, string root,
        string purpose, MainOperationReply? pin)
    {
        try
        {
            var rawRoute = Environment.GetEnvironmentVariable(PhysicalRouteVariable);
            var directory = Environment.GetEnvironmentVariable(PhysicalDirectoryVariable);
            var route = PhysicalRoute(rawRoute, directory);
            if (route == null) return null;
            if (!Guid.TryParseExact(nonce, "N", out _) || nonce != ReadNonce() ||
                !GmSessionRunValidation.IsRootKey(root) || string.IsNullOrWhiteSpace(purpose)) return null;
            if (pin != null)
            {
                GmSessionRunValidation.ValidateIdentity(pin.Identity);
                if (!pin.Ok || pin.State is null || !Enum.IsDefined(pin.State.Value) ||
                    !GmSessionRunValidation.IsId(pin.PinId, false) ||
                    !GmSessionRunValidation.IsId(pin.CloseId, false) ||
                    !GmSessionRunValidation.IsId(pin.OperationId, false) || pin.Error != null ||
                    !GmSessionRunValidation.AdmissionRootMatches(pin.Identity!.RootKey, root, pin.Identity.Backend)) return null;
            }
            return new(nonce!, Interlocked.Increment(ref _physicalOccurrence), root, purpose, pin, route, directory);
        }
        catch { return null; }
    }

    internal static PhysicalLeaseObservation? CapturePhysical(PhysicalLeaseContext? context, string stage, int attempt)
    {
        if (context == null) return null;
        try
        {
            // Capture immediately at the physical transition, before nonce lookup/serialization/sink.
            var utc = DateTimeOffset.UtcNow;
            var monotonic = Stopwatch.GetTimestamp();
            if (context.Nonce != ReadNonce() ||
                context.Route != Environment.GetEnvironmentVariable(PhysicalRouteVariable) ||
                context.Directory != Environment.GetEnvironmentVariable(PhysicalDirectoryVariable) || attempt < 1 || stage is not
                ("physical-opened" or "lease-granted" or "physical-dispose-completed" or "contention-exhausted")) return null;
            return new(context.Nonce, context.Occurrence, context.Root, context.Purpose, context.OriginalPin,
                stage, attempt, Environment.ProcessId, utc, monotonic);
        }
        catch { return null; }
    }

    internal static void WritePhysical(PhysicalLeaseObservation? observation, TextWriter sink, string? currentNonce)
    {
        try
        {
            if (observation == null || observation.Nonce != currentNonce ||
                !Guid.TryParseExact(currentNonce, "N", out _)) return;
            sink.WriteLine("BOE_CANONICAL_LEASE_OBSERVATION " + JsonSerializer.Serialize(observation));
        }
        catch { /* Synchronous stderr can block; only exception/policy noninterference is promised. */ }
    }

    internal static void ReportPhysical(PhysicalLeaseContext? context, string stage, int attempt)
    {
        if (context == null) return;
        try
        {
            var observation = CapturePhysical(context, stage, attempt);
            if (observation == null) return;
            if (context.Route == "stderr") WritePhysical(observation, Console.Error, ReadNonce());
            else if (context.Route == "external") WritePhysicalExternal(context, observation);
        }
        catch { /* Observation cannot replace acquisition/disposal results. */ }
    }

    private static bool PrivatePhysicalPath(string path)
    {
        // No platform privacy guess. External routing is currently Linux-qualified only (special-entry classifier).
        if (!OperatingSystem.IsLinux()) return false;
        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(path) & others) == 0;
    }

    private static void WritePhysicalExternal(PhysicalLeaseContext context, PhysicalLeaseObservation observation)
        => WriteExternal(context.Nonce, context.Root, context.Route, context.Directory,
            $"{observation.ProcessId}-{observation.Occurrence}-{observation.Stage}.json",
            writer => WritePhysical(observation, writer, ReadNonce()));

    private static void WriteExternal(string nonce, string canonicalRoot, string route, string? traceDirectory,
        string filename, Action<TextWriter> write)
    {
        // Fresh ordinary namespace checks, never a retained authority/handle or canonical read.
        // The transition's timestamp was captured before this synchronous, potentially blocking IO.
        try
        {
            if (route != Environment.GetEnvironmentVariable(PhysicalRouteVariable) ||
                traceDirectory != Environment.GetEnvironmentVariable(PhysicalDirectoryVariable) ||
                nonce != ReadNonce() || PhysicalRoute(route, traceDirectory) != "external") return;
            var directory = traceDirectory!;
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(canonicalRoot));
            if (root == Path.GetPathRoot(root)) return; // No path is external to the filesystem root.
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (directory.Equals(root, comparison) || directory.StartsWith(root + Path.DirectorySeparatorChar, comparison) ||
                root.StartsWith(directory + Path.DirectorySeparatorChar, comparison)) return;
            var scope = new TrustedLocalFileScope([directory]);
            scope.ValidateDirectory(directory, false); // Constructor alone allows a missing root.
            if (!PrivatePhysicalPath(directory)) return;
            var marker = scope.ValidateFile(Path.Combine(directory, "owner-nonce"), false);
            if (!PrivatePhysicalPath(marker)) return;
            using (var source = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (source.Length != 32) return;
                Span<byte> bytes = stackalloc byte[32];
                source.ReadExactly(bytes);
                if (Encoding.ASCII.GetString(bytes) != nonce) return;
            }
            scope.ValidateDirectory(directory, false);
            scope.ValidateFile(marker, false);
            if (!PrivatePhysicalPath(directory) || !PrivatePhysicalPath(marker)) return;
            // No payload-derived path components: PID/occurrence and previously closed stage set only.
            var path = scope.ValidateFile(Path.Combine(directory, filename));
            if (!OperatingSystem.IsLinux()) return;
            using var stream = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
            scope.ValidateFile(path, false);
            if (!PrivatePhysicalPath(path)) return;
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            write(writer);
            // Disposal closes even on serialization/flush failure. Partial/colliding files remain UNKNOWN.
        }
        catch { /* No fallback, overwrite, retry, deletion or effect on the original lease outcome. */ }
    }
    internal static string? ReadNonce()
    {
#if DEBUG
        try {var value=Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable);
            return Guid.TryParseExact(value,"N",out _)?value:null;} catch {return null;}
#else
        return null;
#endif
    }
    internal static Observation? Capture(string? capturedNonce,string? currentNonce,string stage,
        MainOperationReply? pin,Exception failure,MainOperationClose? close=null,bool? closing=null,
        long? sequence=null,string? action=null,GmSessionRunIdentity? owner=null,MainOperationClose? projection=null)
    {
        var capturedAt=DateTimeOffset.UtcNow;var monotonic=Stopwatch.GetTimestamp();
        if(capturedNonce!=currentNonce || !Guid.TryParseExact(capturedNonce,"N",out _))return null;
        string? message=null,stack=null,text=null,captureFailure=null;
        try {message=failure.Message;}catch(Exception error){captureFailure=error.GetType().FullName;}
        try {stack=failure.StackTrace;}catch(Exception error){captureFailure??=error.GetType().FullName;}
        try {text=failure.ToString();}catch(Exception error){captureFailure??=error.GetType().FullName;}
        return new(capturedNonce!,stage,capturedAt,monotonic,owner,pin,projection,close,closing,sequence,action,
            failure.GetType().FullName!,message,stack,text,captureFailure==null,captureFailure);
    }
    internal static void Report(string? nonce,string stage,MainOperationReply? pin,Exception failure,
        MainOperationClose? close=null,bool? closing=null,long? sequence=null,string? action=null,GmSessionRunIdentity? owner=null,MainOperationClose? projection=null)
    {
        try {Write(Capture(nonce,ReadNonce(),stage,pin,failure,close,closing,sequence,action,owner,projection),Console.Error,ReadNonce());}
        catch { /* Observation must not replace the original failure. */ }
    }
    internal static void Mark(string? nonce, string root, string stage, MainOperationReply? pin=null, MainOperationClose? close=null)
    {
        try
        {
            var utc = DateTime.UtcNow;
            var monotonic = Stopwatch.GetTimestamp();
            if (nonce == null || nonce != ReadNonce() || !GmSessionRunValidation.IsRootKey(root) || stage is not
                ("active-received" or "helper-before-ready" or "helper-ready-written" or "canonical-current-generation-lease-acquired" or
                 "main-record-busy-observer-absent" or "main-record-busy-observer-present" or
                 "ready-main-acquire-enter" or
                 "ready-main-acquire-return" or
                 "ready-generation-lease-enter" or
                 "ready-generation-lease-return" or
                 "ready-generation-read-enter" or
                 "ready-generation-read-return" or
                 "ready-generation-release-enter" or
                 "ready-generation-release-return" or
                 "ready-bound-core-enter" or
                 "ready-original-body-enter" or
                 "ready-canonical-physical-opened" or
                 "ready-canonical-before-recovery-check-enter" or
                 "ready-canonical-before-recovery-check-return" or
                 "ready-canonical-local-recovery-enter" or
                 "ready-canonical-local-recovery-return" or
                 "ready-canonical-browser-recovery-enter" or
                 "ready-canonical-browser-recovery-return" or
                 "ready-canonical-after-recovery-check-enter" or
                 "ready-canonical-after-recovery-check-return" or
                 "ready-canonical-console-evidence-return")) return;
            var rawRoute = Environment.GetEnvironmentVariable(PhysicalRouteVariable);
            var directory = Environment.GetEnvironmentVariable(PhysicalDirectoryVariable);
            // Preserve the established nonce-only diagnostic contract only when both options are absent.
            var route = rawRoute == null && directory == null ? "stderr" : PhysicalRoute(rawRoute, directory);
            if (route == null) return;
            var occurrence = Interlocked.Increment(ref _markerOccurrence);
            var pid = Environment.ProcessId;
            var observation = new { Nonce=nonce, Stage=stage, ProcessId=pid, ObservedAtUtc=utc,
                OriginalPin=pin, OriginalClose=close, Root=root, Occurrence=occurrence, CaptureMonotonicTimestamp=monotonic };
            void Emit(TextWriter writer)
            {
                if (nonce != ReadNonce() || rawRoute != Environment.GetEnvironmentVariable(PhysicalRouteVariable) ||
                    directory != Environment.GetEnvironmentVariable(PhysicalDirectoryVariable)) return;
                writer.WriteLine("BOE_MAIN_OPERATION_MARKER " + JsonSerializer.Serialize(observation));
            }
            if (route == "stderr") Emit(Console.Error);
            else WriteExternal(nonce, root, route, directory, $"{pid}-marker-{occurrence}-{stage}.json", Emit);
        }
        catch { /* Healthy observation cannot replace the operation or fall back into the UI. */ }
    }
    internal static void Write(Observation? observation,TextWriter sink,string? currentNonce)
    {
        if(observation==null || observation.Nonce!=currentNonce || !Guid.TryParseExact(currentNonce,"N",out _))return;
        try {sink.WriteLine("BOE_MAIN_OPERATION_FAILURE "+JsonSerializer.Serialize(observation));}
        catch { /* Diagnostic sink cannot change original failure handling. */ }
    }
}
