using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // Data for the pending phase member of the existing trusted-local joint
    // cleanup cohort. No separate browser append or phase write: the sole
    // authorized producer is the currently claimed original's joint owner.
    private async Task<CanonicalLocalFileChange> PrepareMortalJointBrowserAcceptedMemberAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        PendingPlayerActionService.Staged staged, StoryService.MortalJointStoryProof suffix,
        IReadOnlyList<CanonicalLocalFileChange> deletionMembers,
        IReadOnlyDictionary<string, byte[]?> retained)
    {
        var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
        var manifest = ValidateDetachedBrowserBinding(staged);
        if (state?.Phase != "terminalProcessing" || state.Json != staged.Json ||
            PendingPlayerActionService.ReadRepairWait(state) != null ||
            manifest.ManifestPayloadHash != frame.Payload.ManifestPayloadHash || manifest.RequestId != frame.RequestId ||
            manifest.SessionId != frame.SessionId || manifest.TurnNumber != frame.TurnNumber ||
            manifest.BrowserActionId != frame.Manifest.BrowserActionId ||
            manifest.BrowserSessionGeneration != frame.Manifest.BrowserSessionGeneration ||
            _fs.CaptureBrowserLocationComparisonOwner(lease,frame.SessionId,frame.RequestId,frame.TurnNumber,frame.Payload.ManifestPayloadHash) is null ||
            !suffix.MatchesOriginal(frame.SessionId,frame.RequestId,frame.Payload.ManifestPayloadHash,frame.TurnNumber) ||
            staged.Binding.SpiritualSelfTreatment?.MortalTreatment is null)
            throw new InvalidDataException(BrowserRecoveryMessage);
        var storyBytes = suffix.AfterBytes;
        var story = new PendingPlayerActionService.StoryProof(suffix.StoryPath, storyBytes.Length,
            PendingPlayerActionService.Hash(storyBytes), suffix.RowJson);
        // The history scan is shared, but a joint treatment debit belongs to
        // the combined publication's domain, not the ordinary singleton domain.
        // Full live applied joint proof and exact retained images own cleanup.
        await ValidateAcceptedBrowserStoryAsync(staged,manifest,story,
            _fs.EnumerateFiles(lease,"*").ToArray(),
            (path,verify)=>_fs.InspectAcceptedBrowserHistoryAsync(lease,path,verify));
        var inventory = new JsonObject();
        foreach (var path in OriginalBrowserArtifactInventory(manifest))
        {
            if (path == "ready/turn_error.json")
            {
                if (_fs.FileExists(lease,path)) throw new InvalidDataException(BrowserRecoveryMessage);
            }
            else if (!deletionMembers.Any(member => member.RelativePath == path && member.After == null))
                throw new InvalidDataException(BrowserRecoveryMessage);
            inventory[path]=false;
        }
        if (!retained.TryGetValue(MortalQteDecisionPublication.StatePath,out var marker) || marker is null ||
            !retained.TryGetValue(CharacteristicsService.JointDerivedProjectionPath,out var projection) || projection is null ||
            retained.ContainsKey(PendingPlayerActionService.PendingPath))
            throw new InvalidDataException(BrowserRecoveryMessage);
        if (!manifest.Files.TryGetValue(StoryService.JointStoryRowInputs.SoulPath,out var originalSoulPath) ||
            !manifest.SnapshotFileHashes.TryGetValue(StoryService.JointStoryRowInputs.SoulPath,out var originalSoulHash))
            throw new InvalidDataException(BrowserRecoveryMessage);
        var originalSoul = await _fs.ReadFileBytesAsync(lease,originalSoulPath);
        if (originalSoul is null || PendingTurnSnapshotAuthority.ComputeSnapshotFileHash(frame.Payload,originalSoul) != originalSoulHash)
            throw new InvalidDataException(BrowserRecoveryMessage);
        if (!retained.TryGetValue(WoundHistoryState.HistoryPath,out var treatmentHistory) || treatmentHistory is null)
            throw new InvalidDataException(BrowserRecoveryMessage);
        MortalQteDecisionPublication.RequireBrowserJointSelectedTreatment(staged, manifest,
            StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(marker),
                JsonOpts, "owned browser joint marker")!, treatmentHistory);
        var proof = PendingPlayerActionService.StagingProof(staged);
        proof["jointOriginalSoulBase64"] = Convert.ToBase64String(originalSoul);
        proof["terminalDisposition"]="mortalJointAcceptedAndCleanupComplete";
        proof["cleanupInventory"]=inventory;
        proof["story"]=JsonSerializer.SerializeToNode(story,JsonOpts);
        proof["jointMarkerHash"]=PendingPlayerActionService.Hash(marker);
        proof["jointProjectionHash"]=PendingPlayerActionService.Hash(projection);
        var accepted = PendingPlayerActionService.CreatePhase(state,"accepted",proof);
        var before = await _fs.ReadFileBytesAsync(lease,PendingPlayerActionService.PendingPath);
        if (before is null || CanonicalJsonUtf8.DecodeOneOptionalBom(before) != state.Json)
            throw new InvalidDataException(BrowserRecoveryMessage);
        return new(PendingPlayerActionService.PendingPath,before,FileSystemManager.EncodeUtf8WithPreamble(accepted));
    }

    // Check the committed receipt using the common read-only browser validator
    // and clear only that exact accepted pending phase, after private structural
    // receipt retirement. A subsequent cold owner follows the same validator.
    private async Task ClearMortalJointBrowserAcceptedPhaseAsync(FileSystemManager.CanonicalWriteLease lease,
        CanonicalLocalFileChange member, ValidatedPendingTurnSnapshotContext frame)
    {
        var state = await PendingPlayerActionService.ReadAsync(_fs,lease);
        if (state?.Phase != "accepted" || state.Binding.ActionId != frame.RequestId || member.After is null ||
            state.Json != CanonicalJsonUtf8.DecodeOneOptionalBom(member.After) ||
            !(await _fs.ReadFileBytesAsync(lease,PendingPlayerActionService.PendingPath) is { } current && current.AsSpan().SequenceEqual(member.After)))
            throw new InvalidDataException(BrowserRecoveryMessage);
        await ValidateAcceptedBrowserRecordAsync(lease,state,ValidateDetachedBrowserBinding(PendingPlayerActionService.ReadStaged(state)));
        await _fs.VerifySourceDataAsync(lease);
        var outcome = await _fs.PublishLocalFilesAsync(lease,
            [new(PendingPlayerActionService.PendingPath,member.After,null)],allowLegacyUnclassifiedRetry:false);
        _fs.RequireCommittedLocalPublication(outcome);
        _fs.ObserveBrowserOriginalPhasePublication(state.Json,null);
        _fs.ResolveBackupPublicationRecovery(lease);
        if (_fs.FileExists(lease,PendingPlayerActionService.PendingPath)) throw new InvalidDataException(BrowserRecoveryMessage);
    }
}
