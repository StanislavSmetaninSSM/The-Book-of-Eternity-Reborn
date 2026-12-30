namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    /// <summary>
    /// Observes one named operation without changing its authority or execution flow.
    /// </summary>
    /// <param name="name">
    /// The literal method or section name recorded by this caller.
    /// </param>
    /// <returns>
    /// An idempotent timing scope when observation is enabled; otherwise, <see langword="null"/>.
    /// </returns>
    internal IDisposable? MeasureOperation(string name)
    {
        if (_hooks?.OperationTimingObserver is { } observer) return new OperationTimer(observer, name);
        if (_hooks?.PassiveOperationTimings is { } passive) return passive.Measure(name);
#if DEBUG
        // Only a small closed set of named joint stages is eligible. In
        // particular, ordinary per-file timers do not read the environment or
        // emit diagnostics. This is the actual local debug fixture's stderr.
        if (IsJointDiagnosticTimingName(name))
            return TryMeasureJointDiagnosticOperation(name,
                Environment.GetEnvironmentVariable("BOE_TEST_JOINT_STAGE_NONCE"), Console.Error.WriteLine);
        if (IsConsoleStartupDiagnosticTimingName(name))
            return TryMeasureConsoleStartupDiagnosticOperation(name,
                Environment.GetEnvironmentVariable("BOE_TEST_CONSOLE_STARTUP_NONCE"), Console.Error.WriteLine);
#endif
        return null;
    }

#if DEBUG
    private static bool IsJointDiagnosticTimingName(string name) =>
        name.StartsWith("MortalJointAudit.", StringComparison.Ordinal) ||
        name.StartsWith("JointCompletion.", StringComparison.Ordinal) ||
        name is "GameEngine.PublishCurrentMortalJointRepairAsync" or
            "GameEngine.InspectOrdinaryMortalJointRepairAsync" or "GameEngine.Intake.ValidateCurrentAsync" or
            "GameEngine.ReadCurrentJointRejectedCaptureAsync" or "GameEngine.CaptureCurrentHotCustodyAsync" or
            "GameEngine.CreateJointRepairPreparationAsync" or "GameEngine.ReserveMortalJointRepairPublicationAsync" or
            "GameEngine.GetOrBuildPreparedValidatedAsync" or "GameEngine.GetOrBuildEffectValidatedAsync" or
            "GameEngine.GetOrBuildFinalValidatedAsync" or "GameEngine.CreateJointRepairAnchors" or
            "GameEngine.CreateMechanicalAdmissionAsync" or "GameEngine.CreateJointRepairCommonBaselineAsync" or
            "GameEngine.CreateJointRepairResourcePublicationAsync" or "GameEngine.CaptureMortalJointProgressionSourceAsync" or
            "GameEngine.CreateJointRepairCommonPlanAsync" or "GameEngine.PrevalidateJointRepairPublicationTransactionAsync" or
            "GameEngine.NormalizeAndValidateJointRepairAsync" or "GameEngine.ReadJointCompletedWitnessAsync" or
            // The actual fresh completion owner can outlive the external test's
            // child deadline. Record its coarse existing boundaries, never
            // per-member/rollback reads (nor an open-ended prefix).
            "JointStory.TryReconcileMortalJointStoryTurnAsync" or "JointStory.InitialInspectionLease" or
            "JointStory.InspectCurrentAsync" or "JointStory.ReadCompletionState" or
            "JointStory.ReadOriginalProgressionPhaseAsync" or "JointStory.ReadExistingStoryAsync" or
            "JointStory.ValidateAcceptedTurnOutcomeWithRepairLoopAsync" or "JointStory.AcceptedOutcomeCheckpoint" or
            "JointStory.FinalMaterializationLeaseAndCleanup" or "JointStory.ReadAppliedProgressionPhaseAsync" or
            "JointStory.VerifyProjectionBeforeStoryAsync" or "JointStory.AppendStoryAsync" or
            "JointStory.ValidateStoryProofAsync" or "JointStory.ValidateAppliedProgressionAsync" or
            "JointStory.VerifyProjectionAfterStoryAsync" or "JointStory.CleanupEligibleTerminalAsync" or
            "JointCleanup.ResolveInitialRecovery" or "JointCleanup.ReadAppliedPhaseAsync" or
            "JointCleanup.ReadStoryAsync" or "JointCleanup.VerifyProjectionAsync" or
            "JointCleanup.VerifyTerminalSignalAsync" or "JointCleanup.VerifyDestructiveOriginal" or
            "JointCleanup.PlanCohortAndProtocolEvidence" or "JointCleanup.CaptureMembersAsync" or
            "JointCleanup.PlanRetainedCohort" or "JointCleanup.CaptureRetainedAsync" or
            "JointCleanup.ReadGeneration" or "JointCleanup.RefreshReadOnlyStateAsync" or
            "JointCleanup.ReadResponseAsync" or "JointCleanup.VerifyBeforeImagesAsync" or
            "JointCleanup.BeforePublish.ValidateAppliedAsync" or "JointCleanup.BeforePublish.ValidateStoryAsync" or
            "JointCleanup.PublishLocalFilesAsync" or "JointCleanup.PreparedNamespaceAsync" or
            "JointCleanup.PreparedNamespace.VerifyOwner" or "JointCleanup.PreparedNamespace.ValidateAppliedAsync" or
            "JointCleanup.PreparedNamespace.ValidateStoryAsync" or "JointCleanup.PreparedNamespace.VerifyImagesAsync" or
            "JointCleanup.ClassifyCommittedPublication" or "JointCleanup.ReconcileCommittedGeneration" or
            "JointCleanup.VerifyAfterImagesAsync" or "JointCleanup.PruneEmptySnapshotStructure";

    private static bool IsConsoleStartupDiagnosticTimingName(string name) => name is
        "ConsoleStartup.ClassifyRecovery" or "ConsoleStartup.Bootstrap" or
        "ConsoleStartup.BootstrapBody" or "ConsoleStartup.BootstrapGenerationConfirmation" or
        "ConsoleStartup.BootstrapOwnerCompletion" or "ConsoleStartup.InitialRuntimeSettings" or
        "ConsoleStartup.Health" or "ConsoleStartup.RefreshGameState" or "ConsoleStartup.HealthSettings" or
        "ConsoleStartup.SettingsOpen" or "ConsoleStartup.SettingsTryAccept" or "ConsoleStartup.SettingsSave" or
        "ConsoleStartup.SettingsPrepare" or "ConsoleStartup.HealthCore" or
        "ConsoleStartup.AfterlifeNotification" or "ConsoleStartup.ReturnGuard" or
        "ConsoleStartup.GuardianRequest" or "ConsoleStartup.QteHealth" or
        "ConsoleStartup.ProgressionSchedule" or "TrustedPublication.Commit.PublishAndRebind" or
        "TrustedPublication.Commit.Cleanup";

    private static IDisposable? TryMeasureConsoleStartupDiagnosticOperation(string name, string? nonce, Action<string> emit)
    {
        if (!IsConsoleStartupDiagnosticTimingName(name) || !Guid.TryParseExact(nonce, "N", out var parsed) ||
            parsed.ToString("N") != nonce) return null;
        return new OperationTimer((operation, boundary, elapsed) => emit(System.Text.Json.JsonSerializer.Serialize(new
        {
            kind = "boe-console-startup-timing", nonce, pid = Environment.ProcessId,
            operation, boundary, elapsedMs = elapsed.TotalMilliseconds,
            monotonicTimestamp = System.Diagnostics.Stopwatch.GetTimestamp()
        })), name);
    }

    internal static IDisposable? TryMeasureJointDiagnosticOperation(string name, string? nonce, Action<string> emit)
    {
        if (!IsJointDiagnosticTimingName(name) || !Guid.TryParseExact(nonce, "N", out var parsed) ||
            parsed.ToString("N") != nonce) return null;
        return new OperationTimer((operation, boundary, elapsed) => emit(System.Text.Json.JsonSerializer.Serialize(new
        {
            kind = "boe-joint-stage-timing", nonce, pid = Environment.ProcessId,
            operation, boundary, elapsedMs = elapsed.TotalMilliseconds,
            monotonicTimestamp = System.Diagnostics.Stopwatch.GetTimestamp()
        })), name);
    }
#endif

    /// <summary>
    /// Emits diagnostic boundaries without transferring authority or replacing operation failures.
    /// </summary>
    private sealed class OperationTimer : IDisposable
    {
        private readonly Action<string, string, TimeSpan> _observer;
        private readonly string _name;
        private readonly long _started;
        private int _closed;

        /// <summary>
        /// Records begin before starting the measured interval.
        /// </summary>
        /// <param name="observer">
        /// Passive diagnostic receiver; its exceptions are ignored.
        /// </param>
        /// <param name="name">
        /// The literal operation name retained unchanged in both boundaries.
        /// </param>
        internal OperationTimer(Action<string, string, TimeSpan> observer, string name)
        {
            _observer = observer;
            _name = name;
            Notify("begin", TimeSpan.Zero);
            _started = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        /// <summary>
        /// Records inclusive elapsed time once, including exception unwinding when used in a using scope.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0) return;
            Notify("end", System.Diagnostics.Stopwatch.GetElapsedTime(_started));
        }

        /// <summary>
        /// Isolates observer failures from the operation being measured.
        /// </summary>
        /// <param name="boundary">
        /// The begin or end boundary name.
        /// </param>
        /// <param name="elapsed">
        /// Zero at begin, or monotonic elapsed time captured before notifying the end.
        /// </param>
        private void Notify(string boundary, TimeSpan elapsed)
        {
            using var diagnostic = SuppressValidationReuse();
            try { _observer(_name, boundary, elapsed); }
            catch (Exception) { /* Optional observation must not change the measured operation. */ }
        }
    }
}
