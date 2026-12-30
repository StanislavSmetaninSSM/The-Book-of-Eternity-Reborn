using System.Runtime.ExceptionServices;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Core;

internal class SessionReplacedException : Exception
{
    internal SessionReplacedException(
        string message,
        string expectedGeneration,
        string? actualGeneration,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ExpectedGeneration = expectedGeneration;
        ActualGeneration = actualGeneration;
    }

    internal string ExpectedGeneration { get; }
    internal string? ActualGeneration { get; }
}

internal static class SessionOperationContext
{
    private static readonly AsyncLocal<Frame?> CurrentFrame = new();

    internal static async Task RunBoundAsync(
        FileSystemManager fileSystem,
        string expectedGeneration,
        Func<Task> operation)
    {
        await RunBoundAsync<object?>(
            fileSystem,
            expectedGeneration,
            async () =>
            {
                await operation();
                return null;
            });
    }

    internal static async Task<T> RunBoundAsync<T>(
        FileSystemManager fileSystem,
        string expectedGeneration,
        Func<Task<T>> operation)
    {
        return await RunBoundCoreAsync(
            fileSystem,
            expectedGeneration,
            operation,
            writeLease: null);
    }

    internal static async Task<T> RunBoundAsync<T>(
        FileSystemManager fileSystem,
        string expectedGeneration,
        FileSystemManager.CanonicalWriteLease writeLease,
        Func<Task<T>> operation,
        Func<MainOperationOutcome>? establishedOutcome = null)
    {
        ArgumentNullException.ThrowIfNull(writeLease);
        return await RunBoundCoreAsync(
            fileSystem,
            expectedGeneration,
            operation,
            writeLease,
            establishedOutcome);
    }

    /// <summary>
    /// Runs an operation within its generation binding and closes that binding while preserving typed storage outcomes.
    /// </summary>
    /// <typeparam name="T">
    /// The operation's result type.
    /// </typeparam>
    /// <param name="fileSystem">
    /// The manager whose canonical root and finalization lease establish the binding.
    /// </param>
    /// <param name="expectedGeneration">
    /// The nonempty generation that must remain current throughout the operation.
    /// </param>
    /// <param name="operation">
    /// The action to execute within the active binding.
    /// </param>
    /// <param name="writeLease">
    /// An existing caller-owned lease, or null to acquire a separate finalization lease before closing.
    /// </param>
    /// <returns>
    /// The completed operation result. Established session replacement takes precedence over a storage failure;
    /// ordinary closing failures retain the original typed storage outcome and a separate diagnostic.
    /// </returns>
    private static async Task<T> RunBoundCoreAsync<T>(FileSystemManager fileSystem,string expectedGeneration,Func<Task<T>> operation,FileSystemManager.CanonicalWriteLease? writeLease,Func<MainOperationOutcome>? capturedOutcome=null,CancellationToken admissionCancellation=default,Func<Func<Task>?>? getOriginalFinalizationWait=null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);ArgumentNullException.ThrowIfNull(operation);
        if(string.IsNullOrWhiteSpace(expectedGeneration))throw new ArgumentException("A session operation requires a generation.",nameof(expectedGeneration));
        await using var main=fileSystem.BeginParticipatingMainAdmission();await main.AcquireAsync(admissionCancellation);
        Exception? failure=null;T? result=default;
        try {result=await RunBoundBodyAsync(fileSystem,expectedGeneration,operation,writeLease,capturedOutcome,getOriginalFinalizationWait);}
        catch(Exception e){failure=e;throw;}
        finally {
            var outcome=failure==null?(capturedOutcome?.Invoke()??MainOperationOutcome.Completed):OutcomeFor(failure,capturedOutcome?.Invoke());
            try {await main.CompleteAsync(outcome,HasClosingFailure(failure));}
            catch(Exception close) when(failure!=null){failure.Data["MainOperationCloseFailure"]=close;}
            catch(Exception close){throw new MainOperationContinuationException<T>(result!,outcome,main.DescribeClose(outcome,false),close);}
        }
        return result!;
    }

    internal static Task<T> RunParticipatingCurrentSessionAsync<T>(FileSystemManager files,Func<Task<T>> operation,Func<MainOperationOutcome>? establishedOutcome=null,Action<MainOperationClose?,bool,bool>? observeOriginalClose=null,Func<FileSystemManager.CanonicalWriteLease,Task>? beforeCurrentGeneration=null, bool idleDaemonBootstrap=false,Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default,
        Func<Task>? onCurrentGenerationWait=null,Func<Func<Task>?>? getOriginalFinalizationWait=null) =>
        RunParticipatingSessionAsync(files, operation, null, establishedOutcome, observeOriginalClose, default, beforeCurrentGeneration, idleDaemonBootstrap, onPreSendWait, earlyCancellation,onCurrentGenerationWait,getOriginalFinalizationWait);

    // Dedicated Init-bound callers never bootstrap or adopt a later generation.
    internal static Task<T> RunParticipatingExpectedSessionAsync<T>(FileSystemManager files,string expectedGeneration,Func<Task<T>> operation,Func<MainOperationOutcome>? establishedOutcome=null,Action<MainOperationClose?,bool,bool>? observeOriginalClose=null,CancellationToken admissionCancellation=default,Func<Task>? onPreSendWait=null,
        Func<Func<Task>?>? getOriginalFinalizationWait=null)
    {
        if (!Guid.TryParseExact(expectedGeneration, "N", out var parsed) || parsed.ToString("N") != expectedGeneration)
            throw new InvalidDataException("An exact existing helper generation is required.");
        return RunParticipatingSessionAsync(files, operation, expectedGeneration, establishedOutcome, observeOriginalClose, admissionCancellation, null, false, onPreSendWait,
            getOriginalFinalizationWait:getOriginalFinalizationWait);
    }

    private static async Task<T> RunParticipatingSessionAsync<T>(FileSystemManager files,Func<Task<T>> operation,string? initializedGeneration,Func<MainOperationOutcome>? establishedOutcome,Action<MainOperationClose?,bool,bool>? observeOriginalClose,CancellationToken admissionCancellation,Func<FileSystemManager.CanonicalWriteLease,Task>? beforeCurrentGeneration, bool idleDaemonBootstrap,Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default,Func<Task>? onCurrentGenerationWait=null,Func<Func<Task>?>? getOriginalFinalizationWait=null)
    {
        // Only the explicitly marked independent GET root may defer a late
        // before-effect refusal. An unbound bootstrap stops being eligible
        // as soon as its physical lease has returned, before it may mutate.
        // A formerly waited root instead proves its exact generation before
        // entering the original endpoint. Neither route replays that body.
        if(initializedGeneration!=null || beforeCurrentGeneration!=null ||
           idleDaemonBootstrap || onPreSendWait!=null || onCurrentGenerationWait!=null ||
           getOriginalFinalizationWait!=null || observeOriginalClose!=null ||
           TryGetExpectedGeneration(files.BasePath,out _) || !files.CanDeferBrowserReadRoot())
            return await RunParticipatingSessionOnceAsync(files,operation,initializedGeneration,establishedOutcome,
                observeOriginalClose,admissionCancellation,beforeCurrentGeneration,idleDaemonBootstrap,
                onPreSendWait,earlyCancellation,onCurrentGenerationWait,getOriginalFinalizationWait);

        while(true)
        {
            bool preEffect=true, closed=false, remotelyOwned=false, remoteCloseObserved=false;
            MainOperationClose? close=null;
            try
            {
                return await RunParticipatingSessionOnceAsync(files,operation,null,establishedOutcome,
                    (terminal,observed,remote)=>{close=terminal;remoteCloseObserved=observed;remotelyOwned=remote;closed=true;},
                    admissionCancellation,null,false,earlyCancellation:earlyCancellation,
                    revokeReadDeferral:()=>preEffect=false);
            }
            catch(Exception failure) when(preEffect && closed &&
                files.ObservePreEffectBrowserPhaseRefusal(failure) is { } original &&
                !failure.Data.Contains("MainOperationCloseFailure") &&
                !failure.Data.Contains("SessionFinalizationFailure") &&
                (!remotelyOwned || (remoteCloseObserved && close is {
                    Outcome:MainOperationOutcome.Failed,ClosingFailed:false} &&
                    close.Identity.GenerationId==original.Generation)))
            {
                // The entire original admission has unwound and its exact
                // remote Failed terminal close (if any) was observed. Backoff
                // owns no Main/physical scope, and re-admission binds G1.
                await files.DeferClosedBrowserReadAdmissionAsync(failure);
            }
        }
    }

    private static async Task<T> RunParticipatingSessionOnceAsync<T>(FileSystemManager files,Func<Task<T>> operation,string? initializedGeneration,Func<MainOperationOutcome>? establishedOutcome,Action<MainOperationClose?,bool,bool>? observeOriginalClose,CancellationToken admissionCancellation,Func<FileSystemManager.CanonicalWriteLease,Task>? beforeCurrentGeneration, bool idleDaemonBootstrap,Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default,Func<Task>? onCurrentGenerationWait=null,Func<Func<Task>?>? getOriginalFinalizationWait=null,Action? revokeReadDeferral=null)
    {
        ArgumentNullException.ThrowIfNull(files);ArgumentNullException.ThrowIfNull(operation);
        // Existing DEBUG diagnostic channel only; no progress/authority or
        // access attempt is created by observing an actual Ready boundary.
        var readyDiagnostic=onCurrentGenerationWait!=null?MainOperationFailureDiagnostic.ReadNonce():null;
        void ObserveReadyBoundary(string stage)=>MainOperationFailureDiagnostic.Mark(readyDiagnostic,files.BasePath,stage);
        ObserveReadyBoundary("ready-main-acquire-enter");
        await using var main=files.BeginParticipatingMainAdmission();await main.AcquireAsync(admissionCancellation,onPreSendWait:onPreSendWait,earlyCancellation:earlyCancellation);
        ObserveReadyBoundary("ready-main-acquire-return");
        Exception? failure=null;T? result=default;MainOperationOutcome outcome=MainOperationOutcome.Completed;
        try {
            string generation;
            var needsWaitedPreBodyProof=false;
            if(initializedGeneration != null) generation=initializedGeneration;
            else if(TryGetExpectedGeneration(files.BasePath,out generation)) { }
            else if(files.WaitedBrowserReadGeneration is { } waitedGeneration)
            {
                generation=waitedGeneration; // bind G1 before any bootstrap/recovery
                needsWaitedPreBodyProof=true;
            }
            else {
                async Task WaitForOriginalCurrentGeneration()
                {
                    // This is a retained Active (or local guard) admission, not
                    // a new pre-send observation and not a second command.
                    main.Validate(null);
                    await onCurrentGenerationWait!();
                }
                ObserveReadyBoundary("ready-generation-lease-enter");
                var lease=idleDaemonBootstrap ? await files.AcquireIdleDaemonBootstrapLeaseAsync() :
                    onCurrentGenerationWait==null ? await files.AcquireCanonicalWriteLeaseAsync() :
                    await files.AcquireParticipatingBootstrapWaitLeaseAsync(WaitForOriginalCurrentGeneration,admissionCancellation);
                revokeReadDeferral?.Invoke();
                ObserveReadyBoundary("ready-generation-lease-return");
                CoordinatedStatePublicationUncertainException? uncertainty=null;
                try {
                    // A caller may only veto bootstrap under this same admitted
                    // lease. No claimed generation is returned or installed.
                    if(beforeCurrentGeneration != null) await beforeCurrentGeneration(lease);
                    ObserveReadyBoundary("ready-generation-read-enter");
                    generation=files.GetOrCreateSessionGeneration(lease);
                    ObserveReadyBoundary("ready-generation-read-return");
                }
                catch(CoordinatedStatePublicationUncertainException publicationFailure){uncertainty=publicationFailure;throw;}
                finally {
                    ObserveReadyBoundary("ready-generation-release-enter");
                    await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(files,lease,false,uncertainty);
                    ObserveReadyBoundary("ready-generation-release-return");
                }
            }
            files.RequireWaitedBrowserReadGeneration(generation);
            ObserveReadyBoundary("ready-bound-core-enter");
            result=await RunBoundCoreAsync(files,generation,async()=> {
                if(needsWaitedPreBodyProof)
                    await files.VerifyCurrentSessionOperationAsync();
                revokeReadDeferral?.Invoke();
                ObserveReadyBoundary("ready-original-body-enter");
                var value=await operation();
                // Freeze the callback's established decision once, before any
                // actual finalization or close can fail. Later reads use this value.
                outcome=establishedOutcome?.Invoke()??MainOperationOutcome.Completed;
                return value;
            },null,()=>outcome,admissionCancellation,getOriginalFinalizationWait);
        } catch(Exception e){failure=e;outcome=establishedOutcome?.Invoke()??outcome;throw;}
        finally {
            outcome=failure==null?outcome:OutcomeFor(failure,outcome);
            try {await main.CompleteAsync(outcome,HasClosingFailure(failure));}
            catch(Exception close) when(failure!=null){failure.Data["MainOperationCloseFailure"]=close;}
            catch(Exception close){throw new MainOperationContinuationException<T>(result!,outcome,main.DescribeClose(outcome,false),close);}
            finally { observeOriginalClose?.Invoke(main.TerminalClose,main.CloseObserved,main.WasRemote); }
        }
        return result!;
    }

    // Bootstrap itself admits existing config and atomically publishes config +
    // generation. Acquiring its original main pin must not invent generation first.
    internal static async Task<string> RunParticipatingBootstrapAsync(FileSystemManager files,Func<Task<string>> bootstrap)
    {
        ArgumentNullException.ThrowIfNull(files);ArgumentNullException.ThrowIfNull(bootstrap);
        await using var main=files.BeginParticipatingMainAdmission();await main.AcquireAsync();
        Exception? failure=null;string? result=null;
        try {
            result=await bootstrap();
            using (files.MeasureOperation("ConsoleStartup.BootstrapGenerationConfirmation"))
                result=await RunBoundCoreAsync(files,result,()=>Task.FromResult(result!),null);
        } catch(Exception e){failure=e;throw;}
        finally {
            var outcome=OutcomeFor(failure);
            try
            {
                using var timing = files.MeasureOperation("ConsoleStartup.BootstrapOwnerCompletion");
                await main.CompleteAsync(outcome,HasClosingFailure(failure));
            }
            catch(Exception close) when(failure!=null){failure.Data["MainOperationCloseFailure"]=close;}
            catch(Exception close){throw new MainOperationContinuationException<string>(result!,outcome,main.DescribeClose(outcome,false),close);}
        }
        return result!;
    }

    // A supplied decision is captured by the original callback, never inferred
    // from an exception, status/PID or storage JSON. Later authority loss cannot
    // relabel an already established browser decision when closing its main pin.
    private static MainOperationOutcome OutcomeFor(Exception? failure, MainOperationOutcome? captured=null)=>
        failure is IMainOperationContinuationFailure known?known.EstablishedOutcome:
        captured is { } decision && decision!=MainOperationOutcome.Completed?decision:
        failure is OperationCanceledException?MainOperationOutcome.Cancelled:
        failure!=null?MainOperationOutcome.Failed:MainOperationOutcome.Completed;
    private static bool HasClosingFailure(Exception? failure)=>failure?.Data.Contains("SessionFinalizationFailure")==true;

    internal static Task RunParticipatingCurrentSessionAsync(FileSystemManager files,Func<Task> operation)=>
        RunParticipatingCurrentSessionAsync<object?>(files,async()=>{await operation();return null;});

    private static async Task<T> RunBoundBodyAsync<T>(
        FileSystemManager fileSystem,
        string expectedGeneration,
        Func<Task<T>> operation,
        FileSystemManager.CanonicalWriteLease? writeLease,
        Func<MainOperationOutcome>? capturedOutcome,
        Func<Func<Task>?>? getOriginalFinalizationWait)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(operation);
        var normalizedRoot = NormalizeRoot(fileSystem.BasePath);
        if (string.IsNullOrWhiteSpace(expectedGeneration))
            throw new ArgumentException("A session operation requires a generation.", nameof(expectedGeneration));

        var existing = FindBinding(normalizedRoot);
        if (existing != null)
        {
            if (!string.Equals(
                    existing.ExpectedGeneration,
                    expectedGeneration,
                    StringComparison.Ordinal))
            {
                throw existing.MarkReplaced(
                    expectedGeneration,
                    "A nested session operation attempted to adopt a different generation.");
            }

            return await RunWithinBindingAsync(
                existing,
                fileSystem,
                operation,
                writeLease);
        }

        var state = new BindingState(normalizedRoot, expectedGeneration);
        var previous = CurrentFrame.Value;
        CurrentFrame.Value = new Frame(state, previous);
        Exception? operationFailure = null;
        T? establishedResult=default;
        bool established=false;
        try
        {
            establishedResult=await RunWithinBindingAsync(
                state,
                fileSystem,
                operation,
                writeLease,
                verifyAfterOperation: writeLease != null);
            established=true;
            return establishedResult;
        }
        catch (Exception failure)
        {
            // RunWithinBindingAsync has already applied replacement precedence.
            operationFailure = failure;
            throw;
        }
        finally
        {
            if (writeLease != null)
            {
                state.Close();
                CurrentFrame.Value = previous;
            }
            else
            {
                fileSystem.BeginMainOperationClosing();
                state.BeginClosing();
                try
                {
                    await fileSystem.InvokeSessionOperationClosingHookAsync();
                    var originalFinalizationWait=getOriginalFinalizationWait?.Invoke();
                    await using var finalizationLease = await fileSystem.AcquireOriginalBoundFinalizationLeaseAsync(
                        state.ExpectedGeneration,originalFinalizationWait);
                    if (!fileSystem.IsCurrentSessionGeneration(
                            finalizationLease,
                            state.ExpectedGeneration))
                    {
                        throw state.MarkReplaced(
                            actualGeneration: null,
                            "The game session was replaced before the bound operation could close.");
                    }

                    state.Close();
                }
                catch (Exception closingFailure) when (operationFailure != null)
                {
                    // The read-only finalization lease still acquires, checks
                    // generation without recovery, and disposes normally. Retain
                    // replacement even if disposal masked its check exception.
                    var replacement = closingFailure as SessionReplacedException ??
                        operationFailure as SessionReplacedException ??
                        state.GetEstablishedReplacement(operationFailure);
                    var retained = (Exception?)replacement ?? operationFailure;
                    if (replacement != null && FindStorageDecisionFailure(operationFailure) is { } storageFailure)
                        replacement.Data["SessionOperationFailure"] = storageFailure;
                    if (!ReferenceEquals(retained, closingFailure))
                        retained.Data["SessionFinalizationFailure"] = closingFailure;
                    ExceptionDispatchInfo.Capture(retained).Throw();
                    throw;
                }
                catch (Exception closingFailure)
                {
                    closingFailure.Data["SessionFinalizationFailure"] = true;
                    if(established && closingFailure is not SessionReplacedException) {
                        var outcome=capturedOutcome?.Invoke()??MainOperationOutcome.Completed;
                        var retained=new MainOperationContinuationException<T>(establishedResult!,outcome,
                            fileSystem.DescribeMainOperationClose(outcome,true),closingFailure);
                        retained.Data["SessionFinalizationFailure"]=closingFailure;
                        throw retained;
                    }
                    if(established)closingFailure.Data["EstablishedOperationResult"]=establishedResult;
                    throw;
                }
                finally
                {
                    state.Close();
                    CurrentFrame.Value = previous;
                }
            }
        }
    }

    /// <summary>
    /// Locates a typed storage decision retained directly or within a session-replacement diagnostic chain.
    /// </summary>
    /// <param name="failure">
    /// The operation failure to inspect, or null when the operation did not fail.
    /// </param>
    /// <returns>
    /// The original uncertain or committed-save failure, or null when the chain contains no such decision.
    /// </returns>
    private static Exception? FindStorageDecisionFailure(Exception? failure)
    {
        for (var current = failure; current != null; current = current.InnerException)
        {
            if (current is CoordinatedStatePublicationUncertainException or CommittedSaveContinuationException)
                return current;
            if (current.Data["SessionOperationFailure"] is Exception recorded &&
                recorded is CoordinatedStatePublicationUncertainException or CommittedSaveContinuationException)
                return recorded;
        }
        return null;
    }

    internal static bool TryGetExpectedGeneration(
        string canonicalRoot,
        out string expectedGeneration)
    {
        var state = FindBinding(NormalizeRoot(canonicalRoot));
        if (state == null)
        {
            expectedGeneration = string.Empty;
            return false;
        }

        state.ThrowIfInvalid();
        expectedGeneration = state.ExpectedGeneration;
        return true;
    }

    internal static SessionReplacedException MarkReplaced(
        string canonicalRoot,
        string? actualGeneration,
        string message)
    {
        var state = FindBinding(NormalizeRoot(canonicalRoot));
        if (state == null)
        {
            return new SessionReplacedException(
                message,
                expectedGeneration: string.Empty,
                actualGeneration);
        }

        return state.MarkReplaced(actualGeneration, message);
    }

    // An original consumer has already established that canonical continuation is blocked.
    // Retain this only on its existing binding: the same-lease generation check and
    // mandatory read-only finalization still run; no ordinary admission is added after return.
    internal static void BlockPostOperationReadmission(FileSystemManager fileSystem) =>
        FindBinding(NormalizeRoot(fileSystem.BasePath))?.BlockPostOperationReadmission();

    private static async Task<T> RunWithinBindingAsync<T>(
        BindingState state,
        FileSystemManager fileSystem,
        Func<Task<T>> operation,
        FileSystemManager.CanonicalWriteLease? writeLease = null,
        bool verifyAfterOperation = true)
    {
        state.ThrowIfInvalid();
        try
        {
            var result = await operation();
            if (verifyAfterOperation && writeLease != null)
                fileSystem.VerifyCurrentSessionOperation(writeLease);
            else if (verifyAfterOperation && !state.PostOperationReadmissionBlocked)
                await fileSystem.VerifyCurrentSessionOperationAsync();
            state.ThrowIfInvalid();
            return result;
        }
        catch (SessionReplacedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            state.ThrowIfInvalid(ex);
            throw;
        }
    }

    private static BindingState? FindBinding(string normalizedRoot)
    {
        for (var frame = CurrentFrame.Value; frame != null; frame = frame.Parent)
        {
            if (RootsEqual(frame.State.NormalizedRoot, normalizedRoot))
                return frame.State;
        }

        return null;
    }

    private static string NormalizeRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("Canonical root is required.", nameof(root));

        return CanonicalRootIdentityInterner.NormalizeRootKey(
            Path.GetFullPath(root), OperatingSystem.IsWindows());
    }

    private static bool RootsEqual(string left, string right) =>
        string.Equals(
            left,
            right,
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);

    private sealed record Frame(BindingState State, Frame? Parent);

    private sealed class BindingState
    {
        private readonly object _sync = new();
        private bool _closing;
        private bool _closed;
        private bool _replaced;
        private bool _postOperationReadmissionBlocked;
        private string? _actualGeneration;
        private string? _replacementMessage;

        internal BindingState(string normalizedRoot, string expectedGeneration)
        {
            NormalizedRoot = normalizedRoot;
            ExpectedGeneration = expectedGeneration;
        }

        internal string NormalizedRoot { get; }
        internal string ExpectedGeneration { get; }

        internal bool PostOperationReadmissionBlocked
        {
            get { lock (_sync) return _postOperationReadmissionBlocked; }
        }

        internal void BlockPostOperationReadmission()
        {
            lock (_sync) _postOperationReadmissionBlocked = true;
        }

        internal SessionReplacedException MarkReplaced(
            string? actualGeneration,
            string message)
        {
            lock (_sync)
            {
                _replaced = true;
                _actualGeneration ??= actualGeneration;
                _replacementMessage ??= message;
                return BuildException();
            }
        }

        internal void ThrowIfInvalid(Exception? innerException = null)
        {
            lock (_sync)
            {
                if (!_replaced && !_closing && !_closed)
                    return;

                throw BuildException(innerException);
            }
        }

        /// <summary>
        /// Returns only an established replacement, independently of the binding's normal closing or closed state.
        /// </summary>
        /// <param name="innerException">
        /// The earlier operation failure to retain as the replacement cause, or null when no cause is available.
        /// </param>
        /// <returns>
        /// A replacement failure when generation replacement was recorded, or null otherwise.
        /// </returns>
        internal SessionReplacedException? GetEstablishedReplacement(Exception? innerException)
        {
            lock (_sync)
                return _replaced ? BuildException(innerException) : null;
        }

        internal void BeginClosing()
        {
            lock (_sync)
                _closing = true;
        }

        internal void Close()
        {
            lock (_sync)
                _closed = true;
        }

        private SessionReplacedException BuildException(Exception? innerException = null)
        {
            var message = _replacementMessage ??
                          "The bound game-session operation is no longer active.";
            return new SessionReplacedException(
                message,
                ExpectedGeneration,
                _actualGeneration,
                innerException);
        }
    }
}
