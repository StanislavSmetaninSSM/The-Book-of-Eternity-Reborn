using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

// Private runtime evidence, published in the same byte decision as signed
// original retirement. It is not a new game-state marker or gameplay authority.
internal sealed record MortalJointCleanupReceipt(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] string Generation,
    [property: JsonRequired] string SessionId,
    [property: JsonRequired] string RequestId,
    [property: JsonRequired] int Turn,
    [property: JsonRequired] string StoryPath,
    [property: JsonRequired] string[] MissingPaths,
    [property: JsonRequired] Dictionary<string, string?> RetainedHashes)
{
    internal static MortalJointCleanupReceipt Capture(string generation, string session, string request,
        int turn, string storyPath, IReadOnlyList<CanonicalLocalFileChange> members,
        IReadOnlyDictionary<string, byte[]?> retained) =>
        new(1, generation, session, request, turn, storyPath,
            members.Select(member => member.RelativePath).ToArray(),
            retained.ToDictionary(pair => pair.Key,
                pair => pair.Value is null ? null : Convert.ToHexString(SHA256.HashData(pair.Value)), StringComparer.Ordinal));
}

public partial class FileSystemManager
{
    private string MortalJointCleanupReceiptRoot => Path.Combine(RuntimeRootPath, "mortal-joint-terminal-cleanup");
    internal string MortalJointCleanupReceiptPath => Path.Combine(MortalJointCleanupReceiptRoot, "receipt.json");
    private static readonly JsonSerializerOptions JointCleanupReceiptJson = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly string[] JointCleanupRequiredDeletionMembers =
    [
        LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
        LiveTurnPreparationService.TurnRequestPath, "ready/turn_complete.json",
        "game_state/control/validation_repair_request.json", "game_state/control/validation_repair_ready.json",
        MortalWoundOpportunityAdapter.DecisionPath
    ];
    private static readonly string[] JointCleanupRequiredAbsent =
    [
        .. JointCleanupRequiredDeletionMembers, "ready/turn_error.json",
        "game_state/control/gm_validation_repair_artifact_stall_report.json",
        "game_state/control/terminal_protocol_failure_request.json"
    ];
    private static readonly string[] JointCleanupMandatoryRetained =
    [
        MortalQteDecisionPublication.StatePath, CharacteristicsService.JointDerivedProjectionPath,
        "output/narrative_response.json", "output/interface_updates.json", "output/debug_logs.json",
        "game_state/history/chat_log.json", "game_state/combat/combat_log.json"
    ];

    private static bool IsJointCleanupDeletionMember(string path) =>
        JointCleanupRequiredDeletionMembers.Contains(path, StringComparer.Ordinal) ||
        path.StartsWith(LiveTurnPreparationService.PendingTurnSnapshotDirectory + "/", StringComparison.Ordinal) ||
        ConsoleLocalTurnRollbackArtifacts.IsMarker(path) ||
        (path.Contains(".rollback.", StringComparison.OrdinalIgnoreCase) &&
         !GameEngine.IsExplorerLocalTurnRollbackArtifactPath(path));

    private bool HasMortalJointCleanupReceiptEvidence() => HasStorageEvidence(MortalJointCleanupReceiptRoot);

    internal static byte[] SerializeJointCleanupReceipt(MortalJointCleanupReceipt value) =>
        JsonSerializer.SerializeToUtf8Bytes(value, JointCleanupReceiptJson);

    private static void ValidateJointCleanupReceipt(MortalJointCleanupReceipt value)
    {
        if (value.SchemaVersion != 1 || !Guid.TryParseExact(value.Generation, "N", out var generation) ||
            generation.ToString("N") != value.Generation || string.IsNullOrWhiteSpace(value.SessionId) ||
            string.IsNullOrWhiteSpace(value.RequestId) || value.Turn <= 0 || value.MissingPaths is null ||
            value.RetainedHashes is null || value.StoryPath is null || !value.StoryPath.StartsWith("stories/mortal_life_", StringComparison.Ordinal) ||
            !value.StoryPath.EndsWith(".jsonl", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid private joint cleanup receipt.");
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(value.MissingPaths.Concat(value.RetainedHashes.Keys));
        if (value.MissingPaths.Distinct(StringComparer.Ordinal).Count() != value.MissingPaths.Length ||
            value.MissingPaths.Any(value.RetainedHashes.ContainsKey) ||
            value.MissingPaths.Any(path => !IsJointCleanupDeletionMember(path)) ||
            JointCleanupRequiredDeletionMembers.Any(path => !value.MissingPaths.Contains(path, StringComparer.Ordinal)) ||
            JointCleanupMandatoryRetained.Any(path => !value.RetainedHashes.ContainsKey(path)) ||
            !value.RetainedHashes.TryGetValue(value.StoryPath, out var story) || story is null ||
            !value.RetainedHashes.TryGetValue(MortalQteDecisionPublication.StatePath, out var marker) || marker is null ||
            value.RetainedHashes.Values.Any(hash => hash is not null &&
                (hash.Length != 64 || hash.Any(c => !(c is >= '0' and <= '9' or >= 'A' and <= 'F')))))
            throw new InvalidDataException("Invalid private joint cleanup inventory.");
    }

    private void RequireJointCleanupReceiptPublication(CanonicalWriteLease lease, MortalJointCleanupReceipt value,
        IReadOnlyList<CanonicalLocalFileChange> members, string generation)
    {
        ValidateJointCleanupReceipt(value);
        if (lease.WorkerPurpose != null || value.Generation != generation || !members.All(member => member.After is null) ||
            !value.MissingPaths.SequenceEqual(members.Select(member => member.RelativePath), StringComparer.Ordinal) ||
            HasMortalJointCleanupReceiptEvidence())
            throw new InvalidDataException("Joint cleanup receipt requires its exact original deletion cohort.");
    }

    private (MortalJointCleanupReceipt Value, byte[] Bytes)? ReadMortalJointCleanupReceipt(CanonicalWriteLease lease)
    {
        EnsurePhysicalCanonicalWriteLease(lease);
        if (!HasMortalJointCleanupReceiptEvidence()) return null;
        var entries = Directory.EnumerateFileSystemEntries(MortalJointCleanupReceiptRoot).ToArray();
        if (entries.Length != 1 || entries[0] != MortalJointCleanupReceiptPath)
            throw new InvalidDataException("Unrecognized private joint cleanup evidence; retained.");
        var text = ReadRuntimeText(MortalJointCleanupReceiptPath, lease);
        var value = StrictJsonAuthority.Deserialize<MortalJointCleanupReceipt>(text, JointCleanupReceiptJson,
            "private joint cleanup receipt") ?? throw new InvalidDataException("Missing private joint cleanup receipt.");
        ValidateJointCleanupReceipt(value);
        var bytes = Encoding.UTF8.GetBytes(text);
        if (!bytes.AsSpan().SequenceEqual(SerializeJointCleanupReceipt(value)))
            throw new InvalidDataException("Private joint cleanup receipt has noncanonical bytes.");
        return (value, bytes);
    }

    // Direct ordinary staging can already have a bound generation and otherwise
    // enter the read-only pre-send guard without acquiring a fresh mutable owner.
    internal async Task ResolveMortalJointStructureBeforeOrdinaryStageAsync()
    {
        if (!HasMortalJointCleanupReceiptEvidence()) return;
        await using var lease = await AcquireCanonicalWriteLeaseAsync();
        if (HasMortalJointCleanupReceiptEvidence())
        {
            ResolveBackupPublicationRecovery(lease);
            await CompleteMortalJointSnapshotStructureCleanupAsync(lease);
        }
    }

    // Called only when the original byte decision and its journal are settled.
    // A cold current owner re-reads all committed afterimages before any prune.
    // No byte path derived from the receipt is ever deleted here.
    internal async Task CompleteMortalJointSnapshotStructureCleanupAsync(CanonicalWriteLease lease,
        MortalJointCleanupReceipt? originalVerifiedReceipt = null, Func<Task>? afterPruneBeforeRetirement = null)
    {
        var observed = ReadMortalJointCleanupReceipt(lease);
        if (observed is null)
        {
            if (originalVerifiedReceipt is not null)
                throw new InvalidDataException("Committed private joint cleanup receipt is missing.");
            return;
        }
        EnsureWorkerGeneralMutationAllowed(lease);
        if (lease.WorkerPurpose != null)
            throw new InvalidDataException("Private joint cleanup requires the ordinary current owner.");
        var (value, bytes) = observed.Value;
        void RequireGeneration()
        {
            VerifyCurrentSessionOperation(lease);
            if (ReadExistingSessionGeneration(lease) != value.Generation)
                throw new InvalidDataException("Private joint cleanup receipt belongs to another generation.");
        }
        RequireGeneration();
        if (originalVerifiedReceipt != null &&
            !bytes.AsSpan().SequenceEqual(SerializeJointCleanupReceipt(originalVerifiedReceipt)))
            throw new InvalidDataException("Committed private joint cleanup receipt changed.");
        var absent = originalVerifiedReceipt == null
            ? value.MissingPaths.Concat(JointCleanupRequiredAbsent).Distinct(StringComparer.Ordinal)
            : JointCleanupRequiredAbsent;
        foreach (var path in absent)
            if (await ReadExactOrdinarySha256Async(lease, path) is not null)
                throw new InvalidDataException("Private joint cleanup no longer has its absent afterimage: " + path);
        if (originalVerifiedReceipt == null)
            foreach (var (path, hash) in value.RetainedHashes)
                if (await ReadExactOrdinarySha256Async(lease, path) != hash)
                    throw new InvalidDataException("Private joint cleanup no longer has its retained afterimage: " + path);
        // A receipt is not a substitute for the retained settled tuple.
        var markerBytes = await ReadFileBytesAsync(lease, MortalQteDecisionPublication.StatePath)
            ?? throw new InvalidDataException("Private joint cleanup retained marker is missing.");
        var marker = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(markerBytes),
            JointCleanupReceiptJson, "private joint cleanup marker");
        if (marker?["generation"]?.GetValue<string>() != value.Generation ||
            marker["sessionId"]?.GetValue<string>() != value.SessionId ||
            marker["requestId"]?.GetValue<string>() != value.RequestId ||
            marker["turn"]?.GetValue<int>() != value.Turn ||
            marker["publishedFootprint"] is not JsonObject footprint ||
            footprint.Any(pair => !value.RetainedHashes.ContainsKey(pair.Key)) ||
            Convert.ToHexString(SHA256.HashData(markerBytes)) != value.RetainedHashes[MortalQteDecisionPublication.StatePath])
            throw new InvalidDataException("Private joint cleanup retained marker tuple changed.");
        RequireGeneration();
        await VerifySourceDataAsync(lease);
        if (!TryRemoveEmptyCanonicalDirectory(lease, LiveTurnPreparationService.PendingTurnSnapshotDirectory) ||
            DirectoryExists(lease, LiveTurnPreparationService.PendingTurnSnapshotDirectory))
            throw new InvalidDataException("Private joint cleanup contains new or unknown snapshot content.");
        RequireGeneration();
        if (afterPruneBeforeRetirement != null)
            await afterPruneBeforeRetirement();
        // Receipt removal is a second known, exact atomic byte decision. At this
        // point the fixed directory is already absent. Any interruption retains
        // either the receipt or its original publisher debt, never old mechanics.
        await VerifySourceDataAsync(lease);
        var outcome = await PublishLocalCoreAsync(lease, TrustedLocalGeneration.Existing(value.Generation),
            [new(MortalJointCleanupReceiptPath, bytes, null)], CancellationToken.None,
            validatePreparedNamespace: () =>
            {
                RequireGeneration();
                if (DirectoryExists(lease, LiveTurnPreparationService.PendingTurnSnapshotDirectory))
                    throw new InvalidDataException("Private joint cleanup snapshot structure reappeared.");
                return Task.CompletedTask;
            }, allowLegacyUnclassifiedRetry: false, jointCleanupReceiptMember: true);
        RequireCommittedLocalPublication(outcome);
        ResolveBackupPublicationRecovery(lease);
        if (HasMortalJointCleanupReceiptEvidence())
            throw new InvalidDataException("Private joint cleanup receipt remains after retirement.");
    }
}
