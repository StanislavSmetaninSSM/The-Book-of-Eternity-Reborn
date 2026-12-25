using System.Diagnostics;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using System.Text.Json;

namespace BookOfEternityGMBridge;

internal sealed partial class BridgeHost
{
    internal Func<Task>? BeforeStatusPublication;
    private sealed class InitialStatusOwnerRetiredException()
        : IOException("Original terminal retired before first status publication.");

    private sealed record StatusPublication(GmSessionRunCoordinator Owner, byte[] Bytes);
    private StatusPublication? _pendingStatus;
    private TaskCompletionSource _firstStatus = SettledStatus();
    internal Task FirstStatusPublication => _firstStatus.Task;
    private Task _statusPublisher = Task.CompletedTask;
    private bool _statusSealed = true;
    private bool _statusActuallyPublished;
    private static readonly TimeSpan SteadyStatusHeartbeatInterval=TimeSpan.FromSeconds(2);
    private byte[]? _lastQueuedStatusSemantic;
    private long _lastPublishedStatusTick;
    private bool _statusPublicationInFlight;
    private bool _statusRetryDue;
    private OrdinaryContentionWait _establishedStatusContention=new();
    private long _statusRetryStarted;
    private TimeSpan _statusRetryDelay;
    private bool StatusRetryPermitted(long now)=>!_statusRetryDue||
        System.Diagnostics.Stopwatch.GetElapsedTime(_statusRetryStarted,now)>=_statusRetryDelay;
    // Caller holds _sync. A deferred diagnostic had no publication effect.
    // Freeze latest DATA while waiting, but never keep its pin or physical
    // lease through the next-open interval.
    private void BackoffEstablishedStatus()
    {
        _statusRetryDue=true;
        _statusRetryStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        _statusRetryDelay=_establishedStatusContention.NextDelay();
    }
    private void ResetStatusBackoff()
    {
        _statusRetryDue=false;
        _statusRetryStarted=0;
        _statusRetryDelay=TimeSpan.Zero;
        _establishedStatusContention=new();
    }
    private SemaphoreSlim? _statusSignal;
    private TaskCompletionSource _statusSettlement = SettledStatus();
    private static TaskCompletionSource SettledStatus()
    {
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        settled.SetResult(); return settled;
    }

    private void OpenOriginalStatusPublication(Func<Task>? onFirstStatusSharing=null)
    {
        lock (_sync)
        {
            if (!_statusPublisher.IsCompleted || _pendingStatus != null) throw new InvalidOperationException("Original status publication remains retained.");
            _statusSealed = false;
            _statusActuallyPublished = false;
            _lastQueuedStatusSemantic = null;
            _lastPublishedStatusTick = 0;
            _statusPublicationInFlight = false;
            ResetStatusBackoff();
            _firstStatus = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _statusSettlement = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var signal = new SemaphoreSlim(0, 1);
            _statusSignal = signal;
            _statusPublisher = Task.Run(() => PublishOriginalStatusAsync(signal,onFirstStatusSharing));
        }
    }

    private void QueueOriginalStatusPublication(bool periodic=false)
    {
        lock (_sync)
        {
            _status.UpdatedAtUtc = DateTimeOffset.UtcNow.ToString("O");
            // Serialization freezes the complete nested collections under _sync.
            // The captured owner can never be redirected to a later epoch.
            if (_statusSealed || _mainRun is not { AdmissionClosed: false, IsUncertain: false } owner) return;
            var now=System.Diagnostics.Stopwatch.GetTimestamp();
            // Only unchanged periodic DATA may coalesce; explicit requests,
            // first publication and changed semantic status are never delayed.
            // This is not cached authority: owner checks and all actual
            // publication/lease validation remain on their existing path.
            var semantic=JsonSerializer.SerializeToUtf8Bytes(_status with {UpdatedAtUtc=string.Empty},JsonOpts);
            // Coalesce identical established periodic DATA in every status,
            // even while the same publication is in flight or queued. A slow
            // writer must not create its own endless queue during either idle
            // readiness or active work and crowd out ordinary admission.
            // Measure the quiet interval from successful publication, not
            // enqueue time. Changed and explicit observations retain priority;
            // a confirmed no-write deferral must still wake at its backoff.
            if (periodic && _statusActuallyPublished &&
                !_statusRetryDue && _lastQueuedStatusSemantic!=null &&
                semantic.AsSpan().SequenceEqual(_lastQueuedStatusSemantic) &&
                (_statusPublicationInFlight || _pendingStatus!=null ||
                 System.Diagnostics.Stopwatch.GetElapsedTime(_lastPublishedStatusTick,now)<SteadyStatusHeartbeatInterval))
                return;
            _pendingStatus = new(owner, JsonSerializer.SerializeToUtf8Bytes(_status, JsonOpts));
            _lastQueuedStatusSemantic=semantic;
            if (StatusRetryPermitted(now) && _statusSignal!.CurrentCount == 0) _statusSignal.Release();
        }
    }

    private async Task PublishOriginalStatusAsync(SemaphoreSlim signal,Func<Task>? onFirstStatusSharing)
    {
        GmSessionRunCoordinator? originalPublicationOwner=null;
        try
        {
            while (true)
            {
                await signal.WaitAsync();
                StatusPublication? publication;
                lock (_sync)
                {
                    if (_statusSealed)
                    {
                        _pendingStatus=null;
                        _firstStatus.TrySetCanceled(_cts.Token);
                        return;
                    }
                    // A queued signal may have predated the last confirmed
                    // no-write deferral. Do not reopen the occupied resource
                    // until the original backoff interval has elapsed.
                    if(!StatusRetryPermitted(System.Diagnostics.Stopwatch.GetTimestamp()))continue;
                    publication = _pendingStatus; _pendingStatus = null;
                    if (publication == null) continue;
                    _statusPublicationInFlight = true;
                }
                originalPublicationOwner=publication.Owner;
                bool mayDefer;
                lock (_sync) mayDefer = _statusActuallyPublished;
                try
                {
                bool published;
                var contention=new OrdinaryContentionWait();
                while (true)
                {
                    if (!mayDefer)
                    {
                        lock (_sync)
                        {
                            if (_statusSealed || _inputClosed || _cts.IsCancellationRequested)
                            {
                                _firstStatus.TrySetCanceled(_cts.Token);
                                return;
                            }
                        }
                    }
                    var logicalRefusal=false;
                    try
                    {
                        published = await publication.Owner.RunStatusPublicationAsync(async () =>
                        {
                            if (BeforeStatusPublication != null) await BeforeStatusPublication();
                            if (mayDefer) return await _neutralFiles!.TryPublishGmBridgeStatusAsync(publication.Bytes);
                            lock (_sync) if (_statusSealed || _inputClosed || _cts.IsCancellationRequested) return false;
                            return await _neutralFiles!.TryPublishInitialGmBridgeStatusAsync(publication.Bytes);
                        });
                    }
                    catch (Exception failure) when (!mayDefer && _neutralFiles!.IsPreEffectBrowserPhaseRefusal(failure))
                    {
                        logicalRefusal=true;
                        published = false; // A logical refusal is neither readiness nor proof of a live lock holder.
                    }
                    if (mayDefer || published) break;

                    // Exact no-write from the original acquisition. Give up this
                    // operation/pin between attempts and keep startup pending.
                    if(!logicalRefusal && onFirstStatusSharing!=null)await onFirstStatusSharing();
                    await contention.WaitAsync(keepAlive:logicalRefusal?null:onFirstStatusSharing);
                }
                StatusBackpressureDecision? deferredDecision = null;
                lock (_sync)
                {
                    if (!ReferenceEquals(_mainRun, publication.Owner))
                        throw new InvalidOperationException("Original status publication owner changed.");
                    if (published)
                    {
                        _statusActuallyPublished=true;
                        _lastPublishedStatusTick=System.Diagnostics.Stopwatch.GetTimestamp();
                        ResetStatusBackoff();
                    }
                    else
                    {
                        BackoffEstablishedStatus();
                        var decision = DecideStatusBackpressure(_statusActuallyPublished, _statusSealed, _pendingStatus != null);
                        if (decision == StatusBackpressureDecision.Refuse)
                            throw new InvalidOperationException("Initial status publication cannot be deferred.");
                        deferredDecision = decision;
                        if (decision == StatusBackpressureDecision.RestoreRefused) _pendingStatus = publication;
                        // No self-signal: best-effort status waits for the next real Queue or Seal.
                    }
                }
                // DATA only, after original operation unwind and outside the bridge lock.
                publication.Owner.ReportStatusPublicationData(publication.Bytes, published,
                    mayDefer, deferredDecision?.ToString());
                if (published) _firstStatus.TrySetResult();
                }
                catch (Exception failure) when (mayDefer && _neutralFiles!.IsOriginalBrowserPhaseRefusal(failure))
                {
                    // The original browser phase refused before this diagnostic
                    // write. Its real pin/lease has closed; a later snapshot can
                    // publish under the same owner after the phase advances.
                    lock (_sync) BackoffEstablishedStatus();
                }
                catch (Exception failure) when (publication.Owner.IsOriginalRootExitRefusal(failure) ||
                    (GmSessionRunPersistence.IsAdmissionRefusal(failure) && publication.Owner.AdmissionClosed && !publication.Owner.IsUncertain))
                {
                    // Revoked before publication; all actual lease disposals completed.
                    // This snapshot grants no closing write or recovery, and a
                    // clean original exit before the first write is not readiness.
                    lock (_sync)
                    {
                        if (!_statusActuallyPublished && ReferenceEquals(_mainRun, publication.Owner))
                        {
                            _status.Ready = false;
                            if (_inputLifetime is { } input) RevokeInputLifetime(input);
                            _firstStatus.TrySetException(new InitialStatusOwnerRetiredException());
                        }
                    }
                }
                finally
                {
                    lock (_sync) _statusPublicationInFlight=false;
                }

            }
        }
        catch (Exception failure)
        {
            lock (_sync)
            {
                _pendingStatus = null; _statusSealed = true;
                _mainRun?.NotifyUncertain();
                _status.LastError = "Original status publication is unconfirmed.";
                _statusSettlement.TrySetException(failure);
                _firstStatus.TrySetException(failure);
            }
            originalPublicationOwner?.ReportOperationFailure(failure,"status-publication");
            throw;
        }
    }

    internal async Task SealOriginalStatusPublicationAsync()
    {
        Task actual;
        lock (_sync)
        {
            _statusSealed = true; _pendingStatus = null; actual = _statusPublisher;
            if (!actual.IsCompleted && _statusSignal is { CurrentCount: 0 }) _statusSignal.Release();
        }
        try { await actual; _statusSettlement.TrySetResult(); }
        catch (Exception failure) { _mainRun?.NotifyUncertain(); _statusSettlement.TrySetException(failure); throw; }
        finally { lock (_sync) { _statusSignal?.Dispose(); _statusSignal = null; } }
        await _statusSettlement.Task;
    }
}
