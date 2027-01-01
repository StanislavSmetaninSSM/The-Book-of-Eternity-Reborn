using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    private const string BrowserManifestPath = "game_state/control/pending_turn_snapshot.json";
    private static readonly AsyncLocal<BrowserOriginalOperationScope?> BrowserOriginalOperations = new();

    private IDisposable? MeasureOriginalBrowserAdmission(string stage)
    {
        IDisposable? existing = _hooks?.BrowserOriginalAdmissionTimingObserver is { } observer
            ? new OriginalBrowserAdmissionTiming(observer, stage) : null;
#if DEBUG
        var diagnostic = _browserAdmissionDiagnostic?.Measure(stage);
        if (existing == null) return diagnostic;
        if (diagnostic != null) return new CombinedBrowserTiming(existing, diagnostic);
#endif
        return existing;
    }
#if DEBUG
    private sealed class CombinedBrowserTiming(IDisposable existing, IDisposable diagnostic) : IDisposable
    {
        public void Dispose() { try { existing.Dispose(); } finally { diagnostic.Dispose(); } }
    }
#endif

    private sealed class OriginalBrowserAdmissionTiming(Action<string, TimeSpan> observer, string stage) : IDisposable
    {
        private readonly long _started = System.Diagnostics.Stopwatch.GetTimestamp();
        public void Dispose() => observer(stage, System.Diagnostics.Stopwatch.GetElapsedTime(_started));
    }

    // An original pre-publication refusal, not a grant to bypass the browser
    // fence. Only this issuing filesystem can identify it for diagnostics.
    private sealed class BrowserOriginalPhaseRefusal(FileSystemManager files, BrowserPhaseCut cut, string generation, string phase, string actionId)
        : InvalidOperationException("Original browser operation is incomplete; recovery retained.")
    {
        internal readonly FileSystemManager Files = files;
        internal readonly BrowserPhaseCut Cut = cut;
        internal readonly string Generation = generation;
        internal readonly string Phase = phase;
        internal readonly string ActionId = actionId;
    }

    // The one exact pre-admission pending-action constructor, never a failure
    // from reading bytes or a later canonical/signed authority check.
    private sealed class BrowserPendingActionOpenBusy(FileSystemManager files,IOException inner)
        : IOException("Original browser pending action is temporarily busy.",inner)
    {
        internal readonly FileSystemManager Files=files;
    }

    // The manifest constructor may be temporarily held after the original
    // pending witness has been read. The witness is carried only within this
    // pre-admission attempt; it is not authority for an operation.
    private sealed class BrowserManifestOpenBusy(FileSystemManager files,string pendingJson,IOException inner)
        : IOException("Original browser manifest is temporarily busy.",inner)
    {
        internal readonly FileSystemManager Files=files;
        internal readonly string PendingJson=pendingJson;
    }

    // Immutable DATA retained by the single fixed idle observer's original
    // Main after real staged preflight. A matching actual remote grant is
    // still required before it may wait for the same physical scope.
    internal sealed record StagedDaemonIdleSelection(PendingPlayerActionService.Staged Staged,
        BrowserOriginalMainCondition Condition);

    private void RequireExactSelectedStagedDaemonIdle(StagedDaemonIdleSelection witness,
        string? currentPending, BrowserPhaseCut cut)
    {
        if(currentPending==witness.Staged.Json)return;
        // Only a genuine same-action staged -> terminalProcessing transition
        // may retire this selection as a typed before-effect refusal. Neither
        // a missing/foreign slot nor another generation is adopted.
        if(currentPending!=null)
        {
            var generation=witness.Staged.Binding.Generation;
            var current=PendingPlayerActionService.Parse(currentPending,generation);
            if(current.Phase=="terminalProcessing" && current.Binding.ActionId==witness.Staged.Binding.ActionId)
            {
                var original=PendingPlayerActionService.Parse(witness.Staged.Json,generation);
                var proof=PendingPlayerActionService.StagingProof(witness.Staged);
                if(PendingPlayerActionService.ReadRepairWait(current) is { } repair)
                    proof["repairWait"]=repair.DeepClone();
                if(PendingPlayerActionService.CreatePhase(original,"terminalProcessing",proof)==currentPending)
                    throw new BrowserOriginalPhaseRefusal(this,cut,generation,current.Phase,current.Binding.ActionId);
            }
        }
        throw BrowserOriginalMainCondition.Invalid();
    }

    private enum BrowserPhaseCut { Other, InitialAdmission, BeforeRecovery }

    // A physical acquisition repeats initial admission before borrowing its
    // parent's pin. A post-recovery or publication refusal is never optional.
    internal bool IsPreEffectBrowserPhaseRefusal(Exception failure, bool initialOnly = false, string? expectedGeneration = null) =>
        failure is BrowserOriginalPhaseRefusal refusal && ReferenceEquals(refusal.Files, this) &&
        (expectedGeneration == null || refusal.Generation == expectedGeneration) &&
        (refusal.Cut == BrowserPhaseCut.InitialAdmission ||
         !initialOnly && refusal.Cut == BrowserPhaseCut.BeforeRecovery);

    // Refusal metadata is not a read result. A caller can only use it to
    // yield an optional observation to the client already processing that action.
    internal (string ActionId, string Generation)? ObserveTerminalProcessingRefusal(Exception failure) =>
        IsPreEffectBrowserPhaseRefusal(failure) &&
        failure is BrowserOriginalPhaseRefusal { Phase: "terminalProcessing" } refusal
            ? (refusal.ActionId, refusal.Generation) : null;

    // This is an authenticated before-effect refusal, not permission to read.
    // The original participant must close before a caller may defer admission.
    internal (string ActionId, string Generation, string Phase)? ObservePreEffectBrowserPhaseRefusal(Exception failure) =>
        IsPreEffectBrowserPhaseRefusal(failure) &&
        failure is BrowserOriginalPhaseRefusal { Phase: "preparing" or "terminalProcessing" } refusal
            ? (refusal.ActionId, refusal.Generation, refusal.Phase) : null;

    internal bool IsOriginalBrowserPhaseRefusal(Exception failure) =>
        failure is BrowserOriginalPhaseRefusal refusal && ReferenceEquals(refusal.Files, this);

    // Privately issued under the actual acquired owner, never deserialized. It
    // narrows that owner while original preparation/cleanup changes its layout.
    internal sealed class BrowserOriginalOperationScope : IDisposable
    {
        internal readonly FileSystemManager _files;
        private readonly MainAdmission _owner;
        internal readonly BrowserOriginalOperationScope? _parent;
        internal readonly PendingPlayerActionService.Binding Binding;
        internal readonly BrowserOriginalMainCondition Condition;
        internal PendingPlayerActionService.Staged? Staged { get; private set; }
        internal bool Processing { get; private set; }
        internal bool Cleanup { get; private set; }
        private bool _disposed;
        internal string? ExpectedPendingJson { get; private set; }
        internal PendingPlayerActionService.State? ExpectedState { get; private set; }
        internal PendingPlayerActionService.Staged? ExpectedStaged { get; private set; }
        private readonly string _submittedAtUtc;
        private Dictionary<string,string>? _cleanupInventory;
        private string? _authorizedRepairTransition;
        internal void AuthorizeRepairTransition(string next)
        {
            ValidateOwner(MainAdmissions.Value);
            var before = ExpectedState ?? throw BrowserOriginalMainCondition.Invalid();
            var after = PendingPlayerActionService.Parse(next, Binding.Generation);
            if (!Processing || Cleanup || before.Phase != "terminalProcessing" || after.Phase != before.Phase ||
                (PendingPlayerActionService.ReadRepairWait(before) is null) ==
                (PendingPlayerActionService.ReadRepairWait(after) is null))
                throw BrowserOriginalMainCondition.Invalid();
            RequireInvariantBinding(after);
            RequireOriginalTuple(PendingPlayerActionService.ReadStaged(after), Staged!);
            _authorizedRepairTransition = next;
        }
        internal void ClearRepairTransition() => _authorizedRepairTransition = null;
        private (string Session, string Request, int Turn, string Token)? _validatedOriginalFrame;

        /// <summary>
        /// Compares only the frame copied after genuine full physical admission; never refreshes it from an override.
        /// The World reader still proves current ownership and complete original bytes separately.
        /// </summary>
        /// <param name="sessionId">Validation invocation's original session.</param>
        /// <param name="requestId">Validation invocation's original request.</param>
        /// <param name="turn">Validation invocation's original turn.</param>
        /// <param name="snapshotToken">Validation invocation's full original seal.</param>
        /// <returns>True only for the exact already authenticated frame in this processing scope.</returns>
        internal bool MatchesValidatedOriginalFrame(string sessionId, string requestId, int turn, string snapshotToken) =>
            !_disposed && !Cleanup && Processing && _validatedOriginalFrame is { } frame &&
            frame.Session == sessionId && frame.Request == requestId && frame.Turn == turn && frame.Token == snapshotToken;
        internal BrowserOriginalOperationScope(FileSystemManager files, MainAdmission owner,
            PendingPlayerActionService.Binding binding, PendingPlayerActionService.Staged? staged,
            BrowserOriginalOperationScope? parent)
        {
            _files=files;_owner=owner;Binding=binding;_parent=parent;
            var expectedJson=staged?.Json??binding.Json;
            ExpectedPendingJson=expectedJson;
            _submittedAtUtc=JsonNode.Parse(binding.Json)!["submittedAtUtc"]!.GetValue<string>();
            var expectedState=PendingPlayerActionService.Parse(expectedJson,binding.Generation);
            RequireInvariantBinding(expectedState);
            ExpectedState=expectedState;
            ExpectedStaged=ReadExpectedStaged(expectedState);
            Condition=owner.CaptureBrowserCondition(binding.Generation);
            if(staged != null)
            {
#if DEBUG
                using var diagnostic = files.BrowserDiagnosticContext("operation-construction", staged);
#endif
                RequireOriginalTuple(ExpectedStaged??throw BrowserOriginalMainCondition.Invalid(),staged);
                var manifest=files.ValidateOriginalBrowserAdmission(staged, verifyPhysical: true);
                if(manifest.BrowserOriginalMainCondition != Condition) throw BrowserOriginalMainCondition.Invalid();
                _validatedOriginalFrame = (manifest.SessionId, manifest.RequestId, manifest.TurnNumber, manifest.ManifestPayloadHash);
                Staged=staged;
            }
        }
        internal void ValidateOwner(MainAdmission? current,bool allowIndependentReadWait=false)
        {
            if(_disposed || _owner.Closed || !_owner.Acquired || _owner.MetadataOnly) throw BrowserOriginalMainCondition.Invalid();
            for(var p=current;p!=null;p=p.Parent)
                if(!p.Closed && p.SharesAccess(_owner))
                {
                    if(allowIndependentReadWait&&CanUseIndependentReadOwner(current))
                        ValidateIndependentReadOwner(current!,Staged!,ExpectedPendingJson);
                    else
                    {
                        // Construction, cleanup, physical and other inherited
                        // owners retain their existing validation order/scope.
                        _owner.Validate(null);
                        Condition.RequireCurrent(_files);
                    }
                    return;
                }
            throw BrowserOriginalMainCondition.Invalid();
        }

        // Only an already authenticated processing original with the exact
        // current independent logical frame can wait before source acquisition.
        // World phase entry and direct scalar reads share this same eligibility.
        internal bool HasIndependentReadIssuer(MainAdmission? current) =>
            current!=null&&current.IsIssuedBy(_files)&&_owner.IsIssuedBy(_files);

        private bool CanUseIndependentReadOwner(MainAdmission? current)
        {
            var live=MainAdmissions.Value;
            while(live is {Closed:true})live=live.Parent;
            return !_disposed&&Processing&&!Cleanup&&Staged!=null&&
                ReferenceEquals(_files.CurrentBrowserOriginalScope(),this)&&ReferenceEquals(live,current)&&
                HasIndependentReadIssuer(current)&&current is {Acquired:true,Closed:false,Closing:false,BoundClosing:false,MetadataOnly:false,PhysicalScope:false}&&
                current.RootIdentity==_files.CanonicalRootAuthorityIdentity&&
                current.ActiveGeneration==Condition.ActiveIdentity?.GenerationId&&
                _files.CanWaitForIndependentReplacementPhysicalScope(null)&&
                _files.CanonicalRootAuthorityIdentity.WorkerContext==null&&
                SessionOperationContext.TryGetExpectedGeneration(_files.BasePath,out var generation)&&generation==Binding.Generation;
        }

        internal void ValidateIndependentReadOwner(MainAdmission current,
            PendingPlayerActionService.Staged expectedStage,string? expectedPending)
        {
            void RequireOriginalScope()
            {
                for(var p=MainAdmissions.Value;p!=null;p=p.Parent)
                    if(p.Closed&&p.OwnsRemote&&p.RootIdentity==_files.CanonicalRootAuthorityIdentity)
                        throw BrowserOriginalMainCondition.Invalid();
                if(!CanUseIndependentReadOwner(current)||
                    !ReferenceEquals(Staged,expectedStage)||ExpectedPendingJson!=expectedPending||
                    _owner.Closed||_owner.Closing||_owner.BoundClosing||
                    !_owner.Acquired||_owner.MetadataOnly||_owner.PhysicalScope)
                    throw BrowserOriginalMainCondition.Invalid();
                for(var p=current;p!=null;p=p.Parent)
                    if(!p.Closed&&p.SharesAccess(_owner))return;
                throw BrowserOriginalMainCondition.Invalid();
            }
            _owner.ValidateIndependentBrowserCondition(Condition,RequireOriginalScope);
        }
        internal void Seal(PendingPlayerActionService.Staged staged)
        {
#if DEBUG
            using var diagnostic = _files.BrowserDiagnosticContext("operation-seal", staged);
#endif
            ValidateOwner(MainAdmissions.Value);
            if(Staged != null || staged.Binding.ActionId != Binding.ActionId) throw BrowserOriginalMainCondition.Invalid();
            RequireOriginalTuple(ExpectedStaged??throw BrowserOriginalMainCondition.Invalid(),staged);
            var manifest=_files.ValidateOriginalBrowserAdmission(staged, verifyPhysical:true);
            if(manifest.BrowserOriginalMainCondition != Condition) throw BrowserOriginalMainCondition.Invalid();
            _validatedOriginalFrame = (manifest.SessionId, manifest.RequestId, manifest.TurnNumber, manifest.ManifestPayloadHash);
            Staged=staged;
        }
        internal void BeginProcessing(PendingPlayerActionService.Staged staged)
        {
            ValidateOwner(MainAdmissions.Value);
            if(Staged == null || Staged != staged) throw BrowserOriginalMainCondition.Invalid();
            Processing=true;
        }
        internal void BeginCleanup()
        {
#if DEBUG
            using var diagnostic = _files.BrowserDiagnosticContext("cleanup-begin", Staged);
#endif
            ValidateOwner(MainAdmissions.Value);
            if(!Processing || Staged == null) throw BrowserOriginalMainCondition.Invalid();
            if(!Cleanup)
            {
                CaptureCleanupInventory();
                Cleanup=true;
#if DEBUG
                _files.BrowserDiagnosticMark("rollback-cleanup-inventory-proof-finished");
#endif
            }
            else ValidateCleanupInventory();
        }
        private void CaptureCleanupInventory()
        {
            var manifest=_files.ValidateOriginalBrowserAdmission(Staged!,verifyPhysical:true);
#if DEBUG
            _files.BrowserDiagnosticMark("rollback-cleanup-original-proof-finished");
#endif
            var payload=GameEngine.ValidateOriginalBrowserAuthority(manifest,Staged!.AuthorityJson,_files.ReadOriginalBrowserBytes);
#if DEBUG
            _files.BrowserDiagnosticMark("rollback-cleanup-authority-proof-finished");
#endif
            var inventory=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var (logical,path) in manifest.Files)inventory.Add(path,manifest.SnapshotFileHashes[logical]);
            foreach(var (logical,path) in payload.RollbackBackups)inventory.Add(path,payload.RollbackBackupHashes[logical]);
            foreach(var path in new[]{"input/turn_request.json",BrowserManifestPath,PendingTurnSnapshotAuthority.AuthorityPath})
                inventory.Add(path,Convert.ToHexString(SHA256.HashData(_files.ReadOriginalBrowserBytes(path)??throw BrowserOriginalMainCondition.Invalid())));
            _cleanupInventory=inventory;
            ValidateCleanupInventory();
        }

        // The joint publisher batches the pending accepted receipt with the
        // original deletion cohort. Keep the original readable through each
        // fresh prepublication/confirmed-rollback proof; only a known commit
        // may switch this exact live owner into its cleanup phase.
        private (string Before, string After)? _preparedJointCleanup;
        internal void PrepareJointCleanup(string before, string after)
        {
            ValidateOwner(MainAdmissions.Value);
            if (!Processing || Cleanup || Staged == null || ExpectedPendingJson != before ||
                ExpectedState?.Phase != "terminalProcessing" ||
                _files.ReadOriginalBrowserText(PendingPlayerActionService.PendingPath) != before)
                throw BrowserOriginalMainCondition.Invalid();
            var accepted = PendingPlayerActionService.Parse(after, Binding.Generation);
            if (accepted.Phase != "accepted" || JsonNode.Parse(accepted.ProofJson!)?["terminalDisposition"]?.GetValue<string>() != "mortalJointAcceptedAndCleanupComplete")
                throw BrowserOriginalMainCondition.Invalid();
            RequireInvariantBinding(accepted);
            RequireOriginalTuple(PendingPlayerActionService.ReadStaged(accepted), Staged);
            CaptureCleanupInventory();
            _preparedJointCleanup=(before,after);
        }
        internal void ObserveCommittedJointCleanup(string before, string after)
        {
            ValidateOwner(MainAdmissions.Value);
            if (Cleanup || !Processing || _preparedJointCleanup != (before,after) ||
                ExpectedPendingJson != before || _cleanupInventory == null ||
                _files.ReadOriginalBrowserText(PendingPlayerActionService.PendingPath) != after)
                throw BrowserOriginalMainCondition.Invalid();
            ValidateCleanupInventory();
            if (_cleanupInventory.Keys.Any(path => _files.ReadOriginalBrowserBytes(path) != null))
                throw BrowserOriginalMainCondition.Invalid();
            Cleanup=true;
            ObservePublishedPhase(before,after);
            _preparedJointCleanup=null;
        }
        // A cleanup batch can ask only for the hash of a member already
        // authenticated into this exact original owner's cleanup inventory.
        internal string RequireCleanupMemberHash(MainAdmission owner, string path)
        {
            ValidateOwner(owner);
            if (!Processing || !Cleanup || _cleanupInventory == null ||
                !_cleanupInventory.TryGetValue(path, out var hash))
                throw BrowserOriginalMainCondition.Invalid();
            return hash;
        }
        internal void ValidateCleanupInventory()
        {
            var inventory=_cleanupInventory??throw BrowserOriginalMainCondition.Invalid();
            foreach(var path in _files.EnumerateOriginalBrowserPhysicalFiles())
            {
                if(path.StartsWith("game_state/control/pending_turn_snapshot/",StringComparison.OrdinalIgnoreCase) ||
                    path.Contains(".rollback.",StringComparison.OrdinalIgnoreCase) && !GameEngine.IsExplorerLocalTurnRollbackArtifactPath(path))
                    if(!inventory.ContainsKey(path))throw BrowserOriginalMainCondition.Invalid();
            }
            foreach(var (path,hash) in inventory)
                if(_files.ReadOriginalBrowserBytes(path) is { } remaining &&
                    !string.Equals(Convert.ToHexString(SHA256.HashData(remaining)),hash,StringComparison.OrdinalIgnoreCase))
                    throw BrowserOriginalMainCondition.Invalid();
        }
        internal void ObservePublishedPhase(string previous,string? next)
        {
            ValidateOwner(MainAdmissions.Value);
            if(ExpectedPendingJson!=previous || _files.ReadOriginalBrowserText(PendingPlayerActionService.PendingPath)!=next)
                throw BrowserOriginalMainCondition.Invalid();
            var before=ExpectedState??throw BrowserOriginalMainCondition.Invalid();
            var after=next==null?null:PendingPlayerActionService.Parse(next,Binding.Generation);
            var allowed=before.Phase switch
            {
                "queued"=>after?.Phase=="preparing",
                "preparing"=>after?.Phase=="staged",
                "staged"=>Processing && after?.Phase=="terminalProcessing",
                "terminalProcessing"=>Cleanup && after?.Phase is "accepted" or "settled",
                "accepted" or "settled"=>Cleanup && after==null,
                _=>false
            };
            if (!allowed && !(before.Phase == "terminalProcessing" && after?.Phase == before.Phase &&
                next != null && _authorizedRepairTransition == next))
                throw BrowserOriginalMainCondition.Invalid();
            _authorizedRepairTransition = null;
            if(after!=null)RequireInvariantBinding(after);
            var afterStaged=after==null?null:ReadExpectedStaged(after);
            if(Staged!=null && afterStaged!=null)RequireOriginalTuple(afterStaged,Staged);
            ExpectedState=after;
            ExpectedStaged=afterStaged;
            ExpectedPendingJson=next;
        }
        private void RequireInvariantBinding(PendingPlayerActionService.State state)
        {
            if(state.Binding.ActionId!=Binding.ActionId || state.Binding.Generation!=Binding.Generation ||
                state.Binding.Action!=Binding.Action || state.Binding.Source!=Binding.Source ||
                state.Binding.SpiritualSelfTreatment!=Binding.SpiritualSelfTreatment ||
                JsonNode.Parse(state.Json)!["submittedAtUtc"]!.GetValue<string>()!=_submittedAtUtc)
                throw BrowserOriginalMainCondition.Invalid();
        }
        private static PendingPlayerActionService.Staged? ReadExpectedStaged(PendingPlayerActionService.State state) =>
            state.Phase is "staged" or "terminalProcessing" or "accepted" or "settled"
                ? PendingPlayerActionService.ReadStaged(state) : null;
        private static void RequireOriginalTuple(PendingPlayerActionService.Staged current,PendingPlayerActionService.Staged original)
        {
            if(current.RequestJson!=original.RequestJson || current.ManifestJson!=original.ManifestJson ||
                current.AuthorityJson!=original.AuthorityJson || current.HistoryJson!=original.HistoryJson ||
                current.SpiritualWoundRequestBytesBase64!=original.SpiritualWoundRequestBytesBase64)
                throw BrowserOriginalMainCondition.Invalid();
        }
        public void Dispose()
        {
            if(_disposed)return;_disposed=true;
            if(ReferenceEquals(BrowserOriginalOperations.Value,this))BrowserOriginalOperations.Value=_parent;
        }
    }

    internal bool HasBrowserOriginalOperation=>CurrentBrowserOriginalScope()!=null;

    // Selection only. The actual reader below still authenticates the
    // retained scope, exact manifest and physical lease before every digest.
    internal bool HasStagedOriginalBrowserSnapshotContext =>
        CurrentBrowserOriginalScope() is { Staged: not null, Cleanup: false };

    internal bool CanAcquireStagedOriginalBrowserSnapshotContext =>
        HasStagedOriginalBrowserSnapshotContext &&
        CanWaitForIndependentReplacementPhysicalScope(null);

    internal Func<string,string?> CreateOriginalBrowserRollbackContextReader(
        CanonicalWriteLease lease, GameEngine.PendingTurnSnapshotManifest manifest)
    {
        EnsureValidCanonicalWriteLease(lease);
        var original=CurrentBrowserOriginalScope()??throw BrowserOriginalMainCondition.Invalid();
        original.ValidateOwner(lease.MainAdmission);
        if(original is not { Staged: { } staged, Cleanup: false })
            throw BrowserOriginalMainCondition.Invalid();
        var signed=GameEngine.ValidateDetachedBrowserBinding(staged);
        if (signed.SessionId!=manifest.SessionId || signed.RequestId!=manifest.RequestId ||
            signed.TurnNumber!=manifest.TurnNumber || signed.ManifestPayloadHash!=manifest.ManifestPayloadHash ||
            signed.BrowserActionId!=manifest.BrowserActionId ||
            signed.BrowserSessionGeneration!=manifest.BrowserSessionGeneration ||
            manifest.BrowserOriginalMainCondition!=original.Condition)
            throw BrowserOriginalMainCondition.Invalid();
        var allowed=PendingTurnSnapshotAuthority.CopyNormalizedRollbackCoordinates(signed.RollbackBackups)
            .Select(static coordinate=>coordinate.Value).ToHashSet(StringComparer.Ordinal);
        var scope=CreateOriginalBrowserFileScope(true);
        var waitContext=new BrowserOriginalEvidenceWait(lease,CancellationToken.None,null);
        byte[]? scratch=null;
        // Data-only coordinates and a scratch buffer live only within this
        // original context read. Nothing caches a hash or a successful proof.
        return relative =>
        {
            EnsureValidCanonicalWriteLease(lease);
            if (!ReferenceEquals(original,CurrentBrowserOriginalScope()) || original.Cleanup ||
                !allowed.Contains(relative))
                throw BrowserOriginalMainCondition.Invalid();
            original.ValidateOwner(lease.MainAdmission);
            return HashOriginalBrowserRollbackCore(relative,scope,true,scratch??=new byte[65536],waitContext);
        };
    }

    /// <summary>Authenticates the exact preparing browser original before inspecting settled canonical DATA.
    /// A staged, processing, replaced or orphaned original cannot use this entry.</summary>
    internal void RequireBrowserPreparingCanonicalState()
    {
        var scope = CurrentBrowserOriginalScope() ?? throw BrowserOriginalMainCondition.Invalid();
        scope.ValidateOwner(MainAdmissions.Value);
        if (scope.ExpectedState?.Phase != "preparing" || scope.Staged != null ||
            scope.Cleanup || scope.Processing ||
            ReadOriginalBrowserText(PendingPlayerActionService.PendingPath) != scope.ExpectedPendingJson)
            throw BrowserOriginalMainCondition.Invalid();
        foreach (var marker in new[]
        {
            "input/turn_request.json", BrowserManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
            "game_state/control/validation_repair_request.json", "game_state/control/validation_repair_ready.json",
            "ready/turn_complete.json", "ready/turn_error.json", LiveTurnPreparationService.PendingTurnSnapshotDirectory
        })
        {
            if (PhysicalFileAuthority.ProbeNamespaceEntryFromRoot(GameSessionPath, ResolvePath(marker),
                    "Preparing browser original absence") != PhysicalFileAuthority.NamespaceEntryKind.Missing)
                throw BrowserOriginalMainCondition.Invalid();
        }
        scope.ValidateOwner(MainAdmissions.Value);
    }


    // DATA origin identity, not a new admission. All reads keep the exact
    // original physical lease and participating owner.
    internal BrowserOriginalOperationScope? CaptureBrowserLocationComparisonOwner(CanonicalWriteLease lease,
        string session, string request, int turn, string token)
    {
        EnsureValidCanonicalWriteLease(lease);
        var original = CurrentBrowserOriginalScope();
        if (original is null) return null;
        if (!ReferenceEquals(original._files, this) ||
            !original.MatchesValidatedOriginalFrame(session, request, turn, token))
            throw BrowserOriginalMainCondition.Invalid();
        original.ValidateOwner(lease.MainAdmission);
        return original;
    }
    internal BrowserOriginalOperationScope BeginBrowserOriginalOperation(PendingPlayerActionService.Binding binding,
        PendingPlayerActionService.Staged? staged=null)
    {
        var owner=MainAdmissions.Value;
        while(owner!=null && (owner.Closed || owner.RootIdentity!=CanonicalRootAuthorityIdentity || !owner.Acquired))owner=owner.Parent;
        if(owner==null)throw BrowserOriginalMainCondition.Invalid();
        var scope=new BrowserOriginalOperationScope(this,owner,binding,staged,BrowserOriginalOperations.Value);
        BrowserOriginalOperations.Value=scope;return scope;
    }
    internal BrowserOriginalMainCondition CaptureBrowserOriginalCondition(CanonicalWriteLease lease,string generation)
    {
        EnsurePhysicalCanonicalWriteLease(lease);
        var condition=lease.MainAdmission!.CaptureBrowserCondition(generation);
        var scope=CurrentBrowserOriginalScope();
        if(scope==null || scope.Condition!=condition)throw BrowserOriginalMainCondition.Invalid();
        scope.ValidateOwner(lease.MainAdmission);return condition;
    }
    internal void SealBrowserOriginalPreparation(PendingPlayerActionService.Staged staged) =>
        (CurrentBrowserOriginalScope()??throw BrowserOriginalMainCondition.Invalid()).Seal(staged);
    internal void BeginBrowserOriginalProcessing(PendingPlayerActionService.Staged staged) =>
        (CurrentBrowserOriginalScope()??throw BrowserOriginalMainCondition.Invalid()).BeginProcessing(staged);
    internal void AuthorizeBrowserRepairTransition(string next) =>
        (CurrentBrowserOriginalScope() ?? throw BrowserOriginalMainCondition.Invalid()).AuthorizeRepairTransition(next);
    internal void ClearBrowserRepairTransition() => CurrentBrowserOriginalScope()?.ClearRepairTransition();

    // Dedicated GM executables only. An ordinary web or daemon participation
    // never uses this route, and a selected original cannot be replaced.
    private readonly AsyncLocal<BrowserRepairParticipation?> _browserRepairParticipation = new();
    private sealed class BrowserRepairParticipation(FileSystemManager files) : IDisposable
    {
        internal string? PendingJson;
        internal bool PhysicalProof;
        public void Dispose()
        {
            if (ReferenceEquals(files._browserRepairParticipation.Value, this))
                files._browserRepairParticipation.Value = null;
        }
    }
    internal IDisposable BeginBrowserRepairParticipation()
    {
        if (_browserRepairParticipation.Value != null)
            throw BrowserOriginalMainCondition.Invalid();
        var role = new BrowserRepairParticipation(this);
        _browserRepairParticipation.Value = role;
        return role;
    }

    internal void AllowBrowserOriginalCleanup() => CurrentBrowserOriginalScope()?.BeginCleanup();
    internal void PrepareBrowserJointCleanup(CanonicalWriteLease lease, string before, string after,
        string session, string request, int turn, string token) =>
        (CaptureBrowserLocationComparisonOwner(lease,session,request,turn,token) ?? throw BrowserOriginalMainCondition.Invalid())
            .PrepareJointCleanup(before,after);
    internal void ObserveCommittedBrowserJointCleanup(CanonicalWriteLease lease, string before, string after,
        string session, string request, int turn, string token) =>
        (CaptureBrowserLocationComparisonOwner(lease,session,request,turn,token) ?? throw BrowserOriginalMainCondition.Invalid())
            .ObserveCommittedJointCleanup(before,after);
    internal void ObserveBrowserOriginalPhasePublication(string previous,string? next) =>
        CurrentBrowserOriginalScope()?.ObservePublishedPhase(previous,next);
    private BrowserOriginalOperationScope? CurrentBrowserOriginalScope()
    {
        for(var p=BrowserOriginalOperations.Value;p!=null;p=p._parent)
            if(p._files.CanonicalRootAuthorityIdentity==CanonicalRootAuthorityIdentity)return p;
        return null;
    }

    // No recovery-capable FileSystemManager reader is allowed below this fence.
    private TrustedLocalFileScope CreateOriginalBrowserFileScope(bool? held = null)
    {
        using var timing=MeasureOriginalBrowserAdmission((held??HasAmbientCanonicalLease())
            ? "trusted-scope-construction-held" : "trusted-scope-construction-unheld");
        return new TrustedLocalFileScope([BasePath]);
    }
    private byte[]? ReadOriginalBrowserBytes(string relative) => ReadOriginalBrowserBytes(relative,null,null);
    private byte[]? ReadOriginalBrowserBytes(string relative,TrustedLocalFileScope? scope,bool? held,
        bool tagPendingBeforeAdmission=false,string? pendingForManifestWait=null) =>
        ReadOriginalBrowserBytesCore(relative,scope,held,tagPendingBeforeAdmission,pendingForManifestWait,null);

    private byte[]? ReadOriginalBrowserBytesCore(string relative,TrustedLocalFileScope? scope,bool? held,
        bool tagPendingBeforeAdmission,string? pendingForManifestWait,BrowserOriginalEvidenceWait? waitContext)
    {
        if(!PendingTurnSnapshotAuthority.IsSafeRelativePath(relative))throw BrowserOriginalMainCondition.Invalid();
        scope??=CreateOriginalBrowserFileScope(held);var path=scope.ValidateFile(ResolvePath(relative));
        if(!File.Exists(path))return null;
        // Pending/manifest initial admission already has a distinct typed
        // outer tuple-reselection route. Do not turn that into a held wait.
        var deferOuter = tagPendingBeforeAdmission && relative==PendingPlayerActionService.PendingPath ||
            pendingForManifestWait!=null && relative==BrowserManifestPath;
        FileStream opened;
        Action? requireWaitedCompletion=null;
        try {opened=deferOuter
            ?new FileStream(scope.ValidateFile(path,false),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)
            :OpenOriginalBrowserEvidenceFile(scope,path,out requireWaitedCompletion,waitContext);}
        catch(IOException failure) when(tagPendingBeforeAdmission && relative==PendingPlayerActionService.PendingPath &&
            IsSupportedConstructorSharingFailure(failure))
        {throw new BrowserPendingActionOpenBusy(this,failure);}
        catch(IOException failure) when(pendingForManifestWait!=null && relative==BrowserManifestPath &&
            IsSupportedConstructorSharingFailure(failure))
        {throw new BrowserManifestOpenBusy(this,pendingForManifestWait,failure);}
        using var stream=opened;
        var length=stream.Length;
        // Same representability limit as the existing complete byte reader, not
        // a new cold-only limit on produced history or canonical snapshots.
        if(length>Array.MaxLength)throw new IOException("Original browser file cannot be represented by the existing byte reader.");
        var bytes=new byte[(int)length];stream.ReadExactly(bytes);
#if DEBUG
        _browserAdmissionDiagnostic?.Read(relative is "input/turn_request.json" or BrowserManifestPath or PendingTurnSnapshotAuthority.AuthorityPath or PendingPlayerActionService.PendingPath
            ? "tuple" : relative.StartsWith("game_state/control/pending_turn_snapshot/", StringComparison.Ordinal)
                ? "snapshot" : relative.Contains(".rollback.", StringComparison.Ordinal) ? "rollback" : "other", length);
#endif
        if(stream.ReadByte()!=-1)throw BrowserOriginalMainCondition.Invalid();
        scope.ValidateFile(path,false);
        requireWaitedCompletion?.Invoke();
        return bytes;
    }
    // Completed receipt preflight must not enter a recovery-capable reader.
    private bool? InspectOriginalBrowserHistoryCore(string relative, Func<Stream, long, bool> verify,
        BrowserOriginalEvidenceWait? waitContext)
    {
        if (!PendingTurnSnapshotAuthority.IsSafeRelativePath(relative)) throw BrowserOriginalMainCondition.Invalid();
        var scope = CreateOriginalBrowserFileScope();
        var path = scope.ValidateFile(ResolvePath(relative));
        if (!File.Exists(path)) return null;
        using var stream = OpenOriginalBrowserEvidenceFile(scope,path,out var requireWaitedCompletion,waitContext);
        var length = stream.Length;
        var matches = verify(stream, length);
        if (stream.Length != length) throw BrowserOriginalMainCondition.Invalid();
        scope.ValidateFile(path, false);
        requireWaitedCompletion?.Invoke();
#if DEBUG
        _browserAdmissionDiagnostic?.Read("other", stream.Position);
#endif
        return matches;
    }

    private string? HashOriginalBrowserRollback(string relative,TrustedLocalFileScope? scope,bool held,byte[] scratch) =>
        HashOriginalBrowserRollbackCore(relative,scope,held,scratch,null);

    private string? HashOriginalBrowserRollbackCore(string relative,TrustedLocalFileScope? scope,bool held,byte[] scratch,
        BrowserOriginalEvidenceWait? waitContext)
    {
        if(!PendingTurnSnapshotAuthority.IsSafeRelativePath(relative))throw BrowserOriginalMainCondition.Invalid();
        scope??=CreateOriginalBrowserFileScope(held);var path=scope.ValidateFile(ResolvePath(relative));
        if(!File.Exists(path))return null;
        using var stream=OpenOriginalBrowserEvidenceFile(scope,path,out var requireWaitedCompletion,waitContext);
        var length=stream.Length;
        if(length>Array.MaxLength)throw new IOException("Original browser file cannot be represented by the existing byte reader.");
        using var sha=SHA256.Create();
        AppendOriginalBrowserInitialBytes(stream,length,scratch,sha);
#if DEBUG
        _browserAdmissionDiagnostic?.Read(relative.Contains(".rollback.",StringComparison.Ordinal)?"rollback":"other",length);
#endif
        scope.ValidateFile(path,false);
        requireWaitedCompletion?.Invoke();
        sha.TransformFinalBlock(Array.Empty<byte>(),0,0);
        return Convert.ToHexString(sha.Hash!);
    }
    // Actual strict reader primitive: read precisely captured length, then refuse
    // growth before the caller's final path validation and digest publication.
    private static void AppendOriginalBrowserInitialBytes(Stream stream,long length,byte[] scratch,HashAlgorithm hash)
    {
        var remaining=length;
        while(remaining>0)
        {
            var count=(int)Math.Min(remaining,scratch.Length);
            stream.ReadExactly(scratch.AsSpan(0,count));
            hash.TransformBlock(scratch,0,count,null,0);
            remaining-=count;
        }
        if(stream.ReadByte()!=-1)throw BrowserOriginalMainCondition.Invalid();
    }
    private string? ReadOriginalBrowserText(string relative) => ReadOriginalBrowserText(relative,null,null);
    private string? ReadOriginalBrowserText(string relative,TrustedLocalFileScope? scope,bool? held,
        bool tagPendingBeforeAdmission=false,string? pendingForManifestWait=null,BrowserOriginalEvidenceWait? waitContext=null)
    {
        var bytes=ReadOriginalBrowserBytesCore(relative,scope,held,tagPendingBeforeAdmission,pendingForManifestWait,waitContext);if(bytes==null)return null;
        using var stream=new MemoryStream(bytes,false);
        using var reader=new StreamReader(stream,Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        return reader.ReadToEnd();
    }
    private void RequireOriginalSnapshotHash(string relative,string expected,TrustedLocalFileScope? scope,bool held) =>
        RequireOriginalSnapshotHashCore(relative,expected,scope,held,null);

    private void RequireOriginalSnapshotHashCore(string relative,string expected,TrustedLocalFileScope? scope,bool held,
        BrowserOriginalEvidenceWait? waitContext)
    {
        if(!PendingTurnSnapshotAuthority.IsSafeRelativePath(relative) ||
            !relative.StartsWith("game_state/control/pending_turn_snapshot/",StringComparison.Ordinal))throw BrowserOriginalMainCondition.Invalid();
        scope??=CreateOriginalBrowserFileScope(held);var path=scope.ValidateFile(ResolvePath(relative),false);
        using var stream=OpenOriginalBrowserEvidenceFile(scope,path,out var requireWaitedCompletion,waitContext);
        var actualHash=Convert.ToHexString(SHA256.HashData(stream));
#if DEBUG
        _browserAdmissionDiagnostic?.Read("snapshot-hash", stream.Position);
#endif
        if(actualHash!=expected)throw BrowserOriginalMainCondition.Invalid();
        scope.ValidateFile(path,false);
        requireWaitedCompletion?.Invoke();
    }
    private GameEngine.PendingTurnSnapshotManifest ValidateOriginalBrowserAdmission(PendingPlayerActionService.Staged staged,bool verifyPhysical,
        CanonicalWriteLease? physicalLease=null,BrowserOriginalEvidenceWait? waitContext=null)
    {
#if DEBUG
        using var diagnostic = BrowserDiagnosticContext(_browserAdmissionDiagnostic?.CurrentOrigin ?? "other", staged, physicalLease);
#endif
        GameEngine.PendingTurnSnapshotManifest manifest;
        using(MeasureOriginalBrowserAdmission("detached-proof-decoding"))
        {
            manifest=GameEngine.ValidateDetachedBrowserBinding(staged);
            manifest.BrowserOriginalMainCondition!.Validate(BasePath,staged.Binding.Generation);
        }
        if(!verifyPhysical)return manifest;
        if(physicalLease!=null)
        {
            EnsurePhysicalCanonicalWriteLease(physicalLease);
            waitContext ??= new BrowserOriginalEvidenceWait(physicalLease,CancellationToken.None,null);
        }
        // The post-lock preflight runs before ambient activation. Its actual
        // same-filesystem physical lease is the diagnostic witness at that call.
        var held=physicalLease!=null || HasAmbientCanonicalLease();
        using var physicalTiming=MeasureOriginalBrowserAdmission("physical-verification");
#if DEBUG
        _browserAdmissionDiagnostic?.Inventory(manifest.Files.Count, manifest.RollbackBackups.Count);
#endif
        // Grants live only in this one held proof. Each reader still freshly
        // validates the complete ancestor/leaf path before and after its read.
        var fileScope=held?CreateOriginalBrowserFileScope(held):null;
        if(ReadOriginalBrowserText("input/turn_request.json",fileScope,held,waitContext:waitContext)!=staged.RequestJson ||
            ReadOriginalBrowserText(BrowserManifestPath,fileScope,held,waitContext:waitContext)!=staged.ManifestJson ||
            ReadOriginalBrowserText(PendingTurnSnapshotAuthority.AuthorityPath,fileScope,held,waitContext:waitContext)!=staged.AuthorityJson)
            throw BrowserOriginalMainCondition.Invalid();
        PendingTurnSnapshotAuthority.PendingTurnSnapshotAuthorityPayload payload;
        byte[]? rollbackScratch=null; // One lazy buffer per proof, never retained across calls/leases.
        using(MeasureOriginalBrowserAdmission("authority-and-rollback-verification"))
            payload=GameEngine.ValidateOriginalBrowserAuthority(manifest,staged.AuthorityJson,
                relative=>ReadOriginalBrowserBytesCore(relative,fileScope,held,false,null,waitContext),
                relative=>HashOriginalBrowserRollbackCore(relative,fileScope,held,rollbackScratch??=new byte[65536],waitContext));
        if(payload.SnapshotHashMode!=PendingTurnSnapshotAuthority.ExactSnapshotHashMode ||
            payload.RollbackHashMode!=PendingTurnSnapshotAuthority.ExactRollbackHashMode ||
            !manifest.Files.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(manifest.SnapshotFileHashes.Keys))
            throw BrowserOriginalMainCondition.Invalid();
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(manifest.Files.Keys.Concat(manifest.Files.Values));
        using(MeasureOriginalBrowserAdmission("snapshot-hash-verification"))
            foreach(var (logical,path) in manifest.Files)RequireOriginalSnapshotHashCore(path,manifest.SnapshotFileHashes[logical],fileScope,held,waitContext);
        return manifest;
    }

#if DEBUG
    internal (BrowserOriginalMainCondition Condition, Dictionary<string,string> Hashes)
        InspectOriginalBrowserClosedIdle(PendingPlayerActionService.Staged staged)
    {
#if DEBUG
        using var diagnostic = BrowserDiagnosticContext("closed-idle-diagnostic", staged);
#endif
        RequireLoadIpcOutsideFileScopes();
        var manifest=ValidateOriginalBrowserAdmission(staged,verifyPhysical:true);
        if(ReadOriginalBrowserText(PendingPlayerActionService.PendingPath)!=staged.Json)
            throw BrowserOriginalMainCondition.Invalid();
        var condition=manifest.BrowserOriginalMainCondition!;
        condition.RequireCurrent(this);
        var paths=new[]{PendingPlayerActionService.PendingPath,"input/turn_request.json",BrowserManifestPath,
            PendingTurnSnapshotAuthority.AuthorityPath}.Concat(manifest.Files.Values)
            .Concat(manifest.RollbackBackups.Values).Distinct(StringComparer.Ordinal);
        var hashes=paths.ToDictionary(path=>path,path=>Convert.ToHexString(SHA256.HashData(
            ReadOriginalBrowserBytes(path)??throw BrowserOriginalMainCondition.Invalid())),StringComparer.Ordinal);
        return (condition,hashes);
    }
#endif

    private bool OriginalBrowserFileExists(string relative)
    {
        if(!PendingTurnSnapshotAuthority.IsSafeRelativePath(relative))throw BrowserOriginalMainCondition.Invalid();
        var scope=new TrustedLocalFileScope([BasePath]);
        return File.Exists(scope.ValidateFile(ResolvePath(relative)));
    }
    private string[] EnumerateOriginalBrowserPhysicalFiles()
    {
        using var timing = MeasureOriginalBrowserAdmission("physical-inventory-walk");
        var scope=new TrustedLocalFileScope([BasePath]);var result=new List<string>();
        void Walk(string directory)
        {
            foreach(var path in Directory.EnumerateFileSystemEntries(scope.ValidateDirectory(directory,false)))
            {
                var observed=scope.ObserveNamespace(path);
                if(observed.BlockingFileAncestor!=null)throw BrowserOriginalMainCondition.Invalid();
                if(observed.Kind==TrustedLocalNamespaceKind.Directory)Walk(path);
                else if(observed.Kind==TrustedLocalNamespaceKind.File)
                    result.Add(Path.GetRelativePath(GameSessionPath,scope.ValidateFile(path,false)).Replace('\\','/'));
                else throw BrowserOriginalMainCondition.Invalid();
            }
        }
        Walk(GameSessionPath);return result.ToArray();
    }

    private BrowserOriginalMainCondition? PreflightBrowserOriginalAdmission(MainAdmission admission,CanonicalWriteLease? physicalLease=null,
        string diagnosticOrigin="other", BrowserPhaseCut cut=BrowserPhaseCut.Other,bool tagFinalRecordOpenBeforeAdmission=false,
        bool requirePendingAfterWait=false,string? pendingBeforeManifestWait=null,
        CancellationToken evidenceCancellation=default,Func<Task>? evidencePulse=null)
    {
        var waitContext=new BrowserOriginalEvidenceWait(physicalLease,evidenceCancellation,evidencePulse);
#if DEBUG
        using var diagnostic = BrowserDiagnosticContext(diagnosticOrigin, lease: physicalLease);
#endif
        using var preflightTiming=MeasureOriginalBrowserAdmission("inclusive-preflight");
        if(admission.MetadataOnly)return null; // existing typed stop/diagnostic contract
        if(cut==BrowserPhaseCut.InitialAdmission)admission.ResetStagedDaemonIdleSelection();
        var scope=CurrentBrowserOriginalScope();
        if(scope!=null)scope.ValidateOwner(admission);
        var pendingJson=ReadOriginalBrowserText(PendingPlayerActionService.PendingPath,null,null,
            tagPendingBeforeAdmission:tagFinalRecordOpenBeforeAdmission && scope==null && cut==BrowserPhaseCut.InitialAdmission,
            waitContext:waitContext);
        // The independently issued physical child must prove the same selected
        // staged DATA both before borrowing its original Main and under the actual
        // canonical lease before recovery. Never select another pending action.
        if(admission.PhysicalScope && scope==null &&
            admission.Parent?.PromotedStagedDaemonIdleSelection is { } idleSelection)
            RequireExactSelectedStagedDaemonIdle(idleSelection,pendingJson,cut);
        if(requirePendingAfterWait && pendingJson==null)throw BrowserOriginalMainCondition.Invalid();
        if(pendingBeforeManifestWait!=null && pendingJson!=pendingBeforeManifestWait)
            throw BrowserOriginalMainCondition.Invalid();
        var manifestJson=ReadOriginalBrowserText(BrowserManifestPath,null,null,
            pendingForManifestWait:tagFinalRecordOpenBeforeAdmission && scope==null && cut==BrowserPhaseCut.InitialAdmission
                ? pendingJson : null,waitContext:waitContext);
        if(pendingBeforeManifestWait!=null && manifestJson==null)throw BrowserOriginalMainCondition.Invalid();
        var raw=manifestJson==null || scope!=null && pendingJson!=null?null:StrictJsonAuthority.Deserialize<JsonObject>(manifestJson,
            new System.Text.Json.JsonSerializerOptions(),"original admission manifest classification");
        var marked=raw!=null && (raw.ContainsKey("browserActionId") || raw.ContainsKey("browserSessionGeneration") ||
            raw.ContainsKey("browserOriginalMainCondition"));
        if(scope!=null && pendingJson!=scope.ExpectedPendingJson)throw BrowserOriginalMainCondition.Invalid();
        var repairRole = _browserRepairParticipation.Value;
        if (repairRole?.PendingJson != null && pendingJson != repairRole.PendingJson)
        {
            // The original client may retire repairWait before the first held
            // preflight, or after the same remote repair helper already obtained
            // Ready and is attempting another read. Neither is authority to
            // follow a different repair or adopt newly selected bytes.
            var retiredBeforeReady = !repairRole.PhysicalProof && physicalLease != null &&
                cut == BrowserPhaseCut.BeforeRecovery;
            var lateOriginalParent = repairRole.PhysicalProof && admission.PhysicalScope &&
                !admission.BoundClosing &&
                admission.Parent is { Closed: false, BoundClosing: false, WasRemote: true } parent &&
                (cut == BrowserPhaseCut.InitialAdmission ||
                    cut == BrowserPhaseCut.BeforeRecovery && physicalLease != null)
                ? parent : null;
            if (scope == null && (retiredBeforeReady || lateOriginalParent != null) && pendingJson != null)
            {
                var selected = PendingPlayerActionService.Parse(repairRole.PendingJson,
                    ObserveExistingHelperGeneration());
                if (selected.Phase == "terminalProcessing" &&
                    PendingPlayerActionService.ReadRepairWait(selected) != null)
                {
                    var stagedSelection = PendingPlayerActionService.ReadStaged(selected);
                    var retired = PendingPlayerActionService.CreatePhase(selected, selected.Phase,
                        PendingPlayerActionService.StagingProof(stagedSelection));
                    if (pendingJson == retired)
                    {
                        // Authenticate the unchanged signed original using the
                        // same fresh pre-effect verification already used for
                        // admission. Late refusal additionally binds the live
                        // original remote grant; it never grants a new lease.
                        var manifest = ValidateOriginalBrowserAdmission(stagedSelection,
                            verifyPhysical: true, physicalLease, waitContext);
                        if (lateOriginalParent != null)
                        {
                            var condition = manifest.BrowserOriginalMainCondition!;
                            var identity = lateOriginalParent.RequireLiveRepairRefusalIdentity(this);
                            if (condition.ActiveIdentity == null ||
                                !GmSessionRunValidation.IdentityMatches(condition.ActiveIdentity, identity) ||
                                ReadOriginalBrowserText(PendingPlayerActionService.PendingPath,
                                    null, null, waitContext: waitContext) != retired)
                                throw BrowserOriginalMainCondition.Invalid();
                        }
                        throw new BrowserOriginalPhaseRefusal(this, cut, selected.Binding.Generation,
                            selected.Phase, selected.Binding.ActionId);
                    }
                }
            }
            throw BrowserOriginalMainCondition.Invalid();
        }
        if(pendingJson==null)
        {
            if(marked || scope!=null && !scope.Cleanup)throw BrowserOriginalMainCondition.Invalid();
            scope?.ValidateCleanupInventory();
            return scope?.Condition;
        }
        // The private scope advances only after actual publication and checks
        // its complete immutable tuple. Exact current bytes and actual owner
        // checks above still precede reuse; physical verification below remains.
        var state=scope==null?PendingPlayerActionService.Parse(pendingJson,ObserveExistingHelperGeneration())
            :scope.ExpectedState??throw BrowserOriginalMainCondition.Invalid();
        if(scope!=null)
        {
            if(scope.Staged==null)
            {
                if(state.Phase is not ("queued" or "preparing"))throw BrowserOriginalMainCondition.Invalid();
                return scope.Condition;
            }
            if(state.Phase is not ("staged" or "terminalProcessing" or "accepted" or "settled") ||
                state.Phase=="terminalProcessing" && !scope.Processing)throw BrowserOriginalMainCondition.Invalid();
            var retained=scope.ExpectedStaged??throw BrowserOriginalMainCondition.Invalid();
            if(retained.RequestJson!=scope.Staged.RequestJson || retained.ManifestJson!=scope.Staged.ManifestJson ||
                retained.AuthorityJson!=scope.Staged.AuthorityJson || retained.HistoryJson!=scope.Staged.HistoryJson ||
                retained.SpiritualWoundRequestBytesBase64!=scope.Staged.SpiritualWoundRequestBytesBase64)
                throw BrowserOriginalMainCondition.Invalid();
            if(!scope.Cleanup)ValidateOriginalBrowserAdmission(retained,verifyPhysical:true,physicalLease,waitContext);
            else scope.ValidateCleanupInventory();
            return scope.Condition;
        }
        if(state.Phase=="queued")
        {
            if(marked)throw BrowserOriginalMainCondition.Invalid();
            return null;
        }
        var repairWait = repairRole != null && state.Phase == "terminalProcessing"
            ? PendingPlayerActionService.ReadRepairWait(state) : null;
        if (state.Phase == "preparing" || state.Phase == "terminalProcessing" && repairWait == null)
            throw new BrowserOriginalPhaseRefusal(this, cut, state.Binding.Generation, state.Phase, state.Binding.ActionId);
        if (repairWait != null)
        {
            // Initial selection binds the exact client phase only. No raw
            // unheld read of the repair file: the held generation/bootstrap
            // preflight authenticates its bytes before the first command or
            // Ready. The common exact reader waits on constructor contention.
            repairRole!.PendingJson = pendingJson;
            if (physicalLease != null)
            {
                if (!repairRole.PhysicalProof && OriginalBrowserFileExists(PendingPlayerActionService.RepairReadyPath))
                    throw new BrowserOriginalPhaseRefusal(this, cut, state.Binding.Generation,
                        state.Phase, state.Binding.ActionId);
                var repair = ReadExactBytesFromStablePath(ResolvePath(PendingPlayerActionService.RepairRequestPath), physicalLease);
                if (!JsonNode.DeepEquals(repairWait, PendingPlayerActionService.BindRepairWait(state, repair)))
                    throw BrowserOriginalMainCondition.Invalid();
                repairRole.PhysicalProof = true;
            }
        }
        var staged=PendingPlayerActionService.ReadStaged(state);
        var original=ValidateOriginalBrowserAdmission(staged,verifyPhysical:state.Phase=="staged" || repairWait != null,physicalLease,waitContext);
        // Completed receipts retain their existing cleanup-only contract. Their
        // old run need not remain live; the original receipt validator still runs.
        if(state.Phase is "accepted" or "settled")
        {
            GameEngine.ValidateCompletedBrowserReceipt(state,original,
                relative=>ReadOriginalBrowserBytesCore(relative,null,null,false,null,waitContext),
                OriginalBrowserFileExists,EnumerateOriginalBrowserPhysicalFiles(),
                (relative,verify)=>InspectOriginalBrowserHistoryCore(relative,verify,waitContext));
            RequireOriginalBrowserRecoverySafe(staged,original,physicalLease);
            return null;
        }
        original.BrowserOriginalMainCondition!.RequireCurrent(this,tagFinalRecordOpenBeforeAdmission);
        RequireOriginalBrowserRecoverySafe(staged,original,physicalLease);
        if(state.Phase=="staged" && cut==BrowserPhaseCut.InitialAdmission && physicalLease==null)
            admission.RecordStagedDaemonIdleSelection(staged,original.BrowserOriginalMainCondition);
        return original.BrowserOriginalMainCondition;
    }

    private Task WaitForOriginalBrowserIntentAsync(CancellationToken cancellationToken) =>
        new TrustedLocalFilePublication(this, new TrustedLocalFileScope([BasePath]))
            .WaitForOriginalBrowserIntentAsync(_hooks?.BrowserRecoveryJournalSelectedObserver, cancellationToken);

    private void RequireOriginalBrowserRecoverySafe(PendingPlayerActionService.Staged staged,
        GameEngine.PendingTurnSnapshotManifest manifest, CanonicalWriteLease? physicalLease)
    {
        var history=StrictJsonAuthority.Deserialize<JsonObject>(staged.HistoryJson,
            new System.Text.Json.JsonSerializerOptions(),"original browser history inventory")
            ??throw BrowserOriginalMainCondition.Invalid();
        // Journal projection needs the physical story inventory only when
        // an uncommitted journal reaches protected-member comparison.
        // Do not walk independently changing directories before that decision.
        IEnumerable<string> CurrentStoryPaths()
        {
            foreach (var path in GameEngine.SelectOriginalStoryContinuityFiles(EnumerateOriginalBrowserPhysicalFiles()))
                yield return path;
        }
        var paths=manifest.Files.Keys.Concat(manifest.Files.Values).Concat(manifest.RollbackBackups.Values)
            .Concat(history.Select(pair=>pair.Key))
            .Concat(new[]{PendingPlayerActionService.PendingPath,"input/turn_request.json",BrowserManifestPath,
                PendingTurnSnapshotAuthority.AuthorityPath,"ready/turn_complete.json","ready/turn_error.json"});
        // An unlocked whole-session walk can race ordinary publication scratch.
        // The same story predicate below protects every journal member now.
        // A real uncommitted journal reaches the inventory only once the
        // physical lease is held. Journal-free admission keeps the lazy path.
        if (physicalLease != null || HasAmbientCanonicalLease())
            paths = paths.Concat(CurrentStoryPaths());
        var settled=PendingPlayerActionService.Parse(staged.Json,staged.Binding.Generation).Phase=="settled";
        new TrustedLocalFilePublication(this,new TrustedLocalFileScope([BasePath]))
            .RequireBrowserRecoveryPreservesOriginal(staged.Binding.Generation,paths,relative =>
                settled && GameEngine.IsOriginalBrowserPhysicalInventoryPath(relative) ||
                GameEngine.SelectOriginalStoryContinuityFiles([relative]).Any(),
                _hooks?.BrowserRecoveryJournalSelectedObserver,
                reselectSharedIntent: OperatingSystem.IsLinux() && physicalLease == null && !HasAmbientCanonicalLease());
    }
}
