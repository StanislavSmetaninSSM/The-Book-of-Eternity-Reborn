namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // An existing wait context, not authority or cached evidence. Physical
    // acquisition can supply its actual lease even before ambient activation.
    private readonly record struct BrowserOriginalEvidenceWait(
        CanonicalWriteLease? Lease, CancellationToken Cancellation, Func<Task>? Pulse);

    private FileStream OpenOriginalBrowserEvidenceFile(TrustedLocalFileScope scope, string path,
        out Action? requireWaitedCompletion, BrowserOriginalEvidenceWait? context = null)
    {
        requireWaitedCompletion = null;
        var contention = new OrdinaryContentionWait();
        var original = new OrdinaryContentionWait.OriginalRead();
        var lease = context?.Lease;
        var cancellation = context?.Cancellation ?? CancellationToken.None;
        var (validatePhysical, physicalPulse) = CaptureOriginalPhysicalReadWait(lease);
        var browser = CurrentBrowserOriginalScope();
        var captured = MainAdmissions.Value;
        while (captured != null && (captured.Closed || !captured.Acquired ||
                                    captured.RootIdentity != CanonicalRootAuthorityIdentity))
            captured = captured.Parent;
        // No admitted owner may be inferred for an initial pre-send proof.
        // Its existing cancellation/progress context still applies, and the
        // caller retains the fresh whole-tuple admission and later held proof.
        var recordScope = lease == null && context?.Pulse == null ? OriginalParticipatingRecordWaitScope : null;
        var recordWait = recordScope?.Current;
        var effectivePulse = physicalPulse ?? context?.Pulse ?? (recordWait == null ? null : () =>
        {
            recordWait.ObserveSharing();
            return Task.CompletedTask;
        });
        Action? pulse = effectivePulse == null ? null : () => effectivePulse().GetAwaiter().GetResult();
        void ValidateWaitOwner()
        {
            cancellation.ThrowIfCancellationRequested();
            if (lease != null) validatePhysical();
            else if (captured != null)
            {
                var current = MainAdmissions.Value;
                while (current != null && !ReferenceEquals(current, captured)) current = current.Parent;
                if (current == null || captured.Closed || !captured.Acquired)
                    throw BrowserOriginalMainCondition.Invalid();
                // This is the already admitted Main access, never another
                // generation-dependent whole snapshot proof.
                captured.Validate(null);
            }
            if (browser != null)
            {
                if (!ReferenceEquals(browser, CurrentBrowserOriginalScope()) || captured == null)
                    throw BrowserOriginalMainCondition.Invalid();
                browser.ValidateOwner(captured);
            }
            if (recordWait != null)
            {
                if (recordScope is not { Active: true } || !ReferenceEquals(recordScope.Current, recordWait))
                    throw BrowserOriginalMainCondition.Invalid();
                recordWait.ValidateAfterSharing();
            }
        }

        var waited = false;
        string admitted = path;
        TrustedLocalFileScope.OriginalReadIdentity? observed = null;
        var stream = contention.OpenFile(
            () => new FileStream(admitted, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete),
            validateBeforeOpen: () =>
            {
                if (waited) ValidateWaitOwner();
                admitted = original.Observe(scope, path, out observed);
                // Identity observation permits absence; this reader required
                // an existing file when it entered the original constructor.
                if (observed == null) admitted = scope.ValidateFile(admitted, false);
            },
            token: cancellation,
            onSharing: () =>
            {
                original.MarkBusy(observed);
                waited = true;
                ValidateWaitOwner();
                pulse?.Invoke();
            },
            keepAlive: pulse == null ? null : () => { pulse(); ValidateWaitOwner(); });
        try
        {
            original.VerifyOpened(scope, path, stream);
            if (waited)
            {
                ValidateWaitOwner();
                // A long read/hash or verification callback must not publish
                // a result for a name replaced after this original was opened.
                requireWaitedCompletion = () =>
                {
                    original.VerifyOpened(scope, path, stream);
                    ValidateWaitOwner();
                };
            }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}
