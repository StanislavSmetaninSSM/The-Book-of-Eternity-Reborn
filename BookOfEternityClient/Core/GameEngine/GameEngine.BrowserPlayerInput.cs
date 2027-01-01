using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private PendingPlayerActionService.Binding? _selectedBrowserAction;
    private string? _preservedPlayerDraft;
    private bool _preservedPlayerDraftMultiline;

    private const string BrowserRecoveryMessage =
        "Предыдущее действие требует восстановления. Повторная отправка остановлена; исходные данные сохранены.";

    private bool HasOriginalBrowserTerminalProvenance(PendingPlayerActionService.Staged staged, TerminalSignalSnapshot captured)
    {
        // Decide against immutable captured originals before ordinary resolvers can
        // synthesize recovery, discard competing signals or perform rollback.
        if (captured.CompletionExists == captured.ErrorExists) return false;
        var json = captured.CompletionExists ? captured.CompletionJson : captured.ErrorJson;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try { _ = StrictJsonAuthority.Deserialize<JsonObject>(json, JsonOpts, "original browser terminal signal"); }
        catch (JsonException) { return false; }
        catch (InvalidDataException) { return false; }
        var signal = ParseReadySignalMetadata(json, "original browser terminal signal");
        var manifest = ValidateDetachedBrowserBinding(staged);
        return signal != null && string.IsNullOrWhiteSpace(signal.HarnessSource) &&
            signal.SessionId == manifest.SessionId && signal.RequestId == manifest.RequestId && signal.TurnNumber == manifest.TurnNumber &&
            HasValidTerminalSignalContract(captured.CompletionExists ? "turn_complete" : "turn_error", signal);
    }

    private void StopBrowserTerminalRecovery()
    {
        _inGame = false;
        AnsiConsole.MarkupLine($"[yellow]{BrowserRecoveryMessage}[/]");
    }

    private async Task<T> WithPendingActionLeaseAsync<T>(Func<FileSystemManager.CanonicalWriteLease, Task<T>> operation)
    {
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
            var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            Exception? failure = null;
            try { return await operation(lease); }
            catch (Exception caught) { failure = caught; throw; }
            finally { await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, lease, false, failure); }
        });
    }

    // Presence only: it does not read state, recover publications or grant permission.
    private bool HasBrowserInputWakeHint() => File.Exists(_fs.ResolvePath(PendingPlayerActionService.PendingPath));

    private async Task<string> ReadCooperativePlayerDraftAsync(bool multiline)
    {
#if DEBUG
        await HoldQueuedBrowserIdleCutAsync();
#endif
        var selected = await SelectQueuedBrowserActionAsync();
        if (selected != null)
        {
            _selectedBrowserAction = selected;
            return selected.Action;
        }
        var preserved = _preservedPlayerDraft;
        if (!string.IsNullOrEmpty(preserved))
        {
            var preview = new string(preserved.Take(512).Select(c => char.IsControl(c) && c != '\n' && c != '\t' ? '�' : c).ToArray());
            AnsiConsole.MarkupLine($"[dim]Сохранённый черновик (Enter = подтвердить):[/] {Markup.Escape(preview)}");
        }
        var console = ReferenceEquals(_inputSource, SystemConsoleInputSource.Instance) && !Console.IsInputRedirected
            ? new StandardTextComposerConsole(new CooperativePlayerInputSource(_inputSource, HasBrowserInputWakeHint, Console.Write))
            : _textComposerConsole;
        string value;
        try
        {
            value = TextComposer.Read(console, _clipboardService, new TextComposerOptions
            {
                PromptMarkup = multiline ? "[cyan]│[/]" : "[bold green3] > [/]",
                PreserveNewlines = true, DefaultValue = preserved,
                Mode = multiline ? TextComposerMode.MultilineEditor : TextComposerMode.Immediate,
                HelpMarkup = multiline ? "[dim]Две пустые строки подряд = отправить. \\p = вставка из буфера.[/]" : null
            });
        }
        catch (TextComposerInputClosedException interrupted) when (interrupted.Interrupted)
        {
            _preservedPlayerDraft = interrupted.Draft;
            _preservedPlayerDraftMultiline = multiline;
            selected = await SelectQueuedBrowserActionAsync();
            if (selected == null) throw new InvalidOperationException(BrowserRecoveryMessage);
            _selectedBrowserAction = selected;
            return selected.Action;
        }
        // Re-arbitrate after the bounded paste drain. If browser wins, keep all
        // completed console text as a draft for the next ordinary prompt.
        _preservedPlayerDraft = value;
        _preservedPlayerDraftMultiline = multiline;
        selected = await SelectQueuedBrowserActionAsync();
        if (selected != null)
        {
            _selectedBrowserAction = selected;
            return selected.Action;
        }
        _preservedPlayerDraft = null;
        _preservedPlayerDraftMultiline = false;
        return value;
    }

    private async Task<PendingPlayerActionService.Binding?> SelectQueuedBrowserActionAsync()
    {
        if (!HasBrowserInputWakeHint()) return null;
        return await WithPendingActionLeaseAsync(async lease =>
        {
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state == null) return null;
            if (state.Phase != "queued") throw new InvalidOperationException(BrowserRecoveryMessage);
            if (_fs.FileExists(lease, "input/turn_request.json"))
                throw new InvalidOperationException(BrowserRecoveryMessage);
            return state.Binding;
        });
    }

    private async Task<PendingPlayerActionService.State?> ClassifyBrowserRecoveryAsync()
    {
        if (!HasBrowserInputWakeHint()) return null;
        return await WithPendingActionLeaseAsync(async lease =>
        {
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state == null || state.Phase == "queued") return state;
            if (state.Phase is "preparing" or "terminalProcessing")
                throw new InvalidOperationException(BrowserRecoveryMessage);
            var staged = PendingPlayerActionService.ReadStaged(state);
            var manifest = ValidateDetachedBrowserBinding(staged);
            if (state.Phase == "settled")
            {
                await ValidateRestoredBrowserSettlementAsync(lease, staged, manifest);
                await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, null);
                return null;
            }
            if (state.Phase == "accepted")
            {
                await ValidateAcceptedBrowserRecordAsync(lease, state, manifest);
                await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, null);
                return null;
            }
            if (await _fs.ReadFileAsync(lease, "input/turn_request.json") != staged.RequestJson ||
                await _fs.ReadFileAsync(lease, PendingTurnSnapshotManifestPath) != staged.ManifestJson ||
                await _fs.ReadFileAsync(lease, PendingTurnSnapshotAuthority.AuthorityPath) != staged.AuthorityJson ||
                await LoadValidatedPendingTurnSnapshotContextAsync(manifest, requireCurrentContext: false) == null)
                throw new InvalidOperationException(BrowserRecoveryMessage);
            return state;
        });
    }

    internal static PendingTurnSnapshotManifest ValidateDetachedBrowserBinding(PendingPlayerActionService.Staged staged)
    {
        var manifest = StrictJsonAuthority.Deserialize<PendingTurnSnapshotManifest>(staged.ManifestJson, JsonOpts, "original browser snapshot")
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        var request = StrictJsonAuthority.Deserialize<TurnRequest>(staged.RequestJson, JsonOpts, "original browser request")
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        if (!PendingTurnSnapshotAuthority.TryReadDetachedAuthorityPayload(staged.AuthorityJson, out var authority) ||
            authority == null || ComputePendingTurnManifestPayloadHash(manifest) != manifest.ManifestPayloadHash ||
            authority.ManifestPayloadHash != manifest.ManifestPayloadHash || authority.RequestId != manifest.RequestId ||
            authority.SessionId != manifest.SessionId || authority.TurnNumber != manifest.TurnNumber ||
            manifest.BrowserActionId != staged.Binding.ActionId || manifest.BrowserSessionGeneration != staged.Binding.Generation ||
            manifest.RequestId != staged.Binding.ActionId || request.RequestId != manifest.RequestId ||
            request.SessionId != manifest.SessionId || request.TurnNumber != manifest.TurnNumber ||
            request.Timestamp != manifest.RequestTimestamp || request.PlayerAction != staged.Binding.Action ||
            manifest.PlayerAction != staged.Binding.Action || manifest.SourceLabel != OrdinaryPlayerTurnSourceLabel || manifest.BrowserOriginalMainCondition == null)
            throw new InvalidDataException(BrowserRecoveryMessage);
        _ = ReadDetachedSpiritualRequest(staged, manifest, request, authority);
        return manifest;
    }

    private static JsonObject? ReadDetachedSpiritualRequest(PendingPlayerActionService.Staged staged,
        PendingTurnSnapshotManifest manifest, TurnRequest request,
        PendingTurnSnapshotAuthority.PendingTurnSnapshotAuthorityPayload authority)
    {
        var selection = staged.Binding.SpiritualSelfTreatment;
        if (selection is null)
        {
            if (staged.SpiritualWoundRequestBytesBase64 is not null)
                throw new InvalidDataException(BrowserRecoveryMessage);
            return null;
        }
        var path = AcceptedMechanicsPlan.WoundCommandPath;
        if (staged.SpiritualWoundRequestBytesBase64 is null || request.ProgressionControl is null ||
            authority.SnapshotHashMode != PendingTurnSnapshotAuthority.ExactSnapshotHashMode ||
            !manifest.Files.TryGetValue(path, out var declaredPath) ||
            !authority.Files.TryGetValue(path, out var signedPath) || declaredPath != signedPath ||
            !PendingTurnSnapshotAuthority.IsSafeRelativePath(signedPath) || signedPath.Contains('\\') ||
            !manifest.SnapshotFileHashes.TryGetValue(path, out var declaredHash) ||
            !authority.SnapshotFileHashes.TryGetValue(path, out var signedHash) || declaredHash != signedHash)
            throw new InvalidDataException(BrowserRecoveryMessage);
        var bytes = Convert.FromBase64String(staged.SpiritualWoundRequestBytesBase64);
        if (PendingTurnSnapshotAuthority.ComputeSnapshotFileHash(authority, bytes) != signedHash)
            throw new InvalidDataException(BrowserRecoveryMessage);
        var source = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes),
            JsonOpts, "original spiritual wound source") ?? throw new InvalidDataException(BrowserRecoveryMessage);
        if (selection.MortalTreatment is not null)
        {
            if (!MortalWoundGuidedTreatmentInputCodec.IsBound(source,
                    new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, request.ProgressionControl)) ||
                MortalWoundGuidedTreatmentInputCodec.Read(source).Selection != selection)
                throw new InvalidDataException(BrowserRecoveryMessage);
            return source;
        }
        if (selection.MortalDiagnosis is not null)
        {
            if (!MortalWoundDiagnosisInputCodec.IsBound(source,
                    new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, request.ProgressionControl)) ||
                MortalWoundDiagnosisInputCodec.Read(source).Selection != selection)
                throw new InvalidDataException(BrowserRecoveryMessage);
            return source;
        }
        if (selection.Diagnosis is not null)
        {
            if (!SpiritualDiagnosisRequestCodec.IsBound(source,
                    new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, request.ProgressionControl)) ||
                SpiritualDiagnosisRequestCodec.ReadSelection(source) != selection)
                throw new InvalidDataException(BrowserRecoveryMessage);
            return source;
        }
        if (selection.Combat is not null)
        {
            var intent = SpiritualCombatHealingIntent.Parse(source);
            if (!intent.IsBound(new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, request.ProgressionControl), selection))
                throw new InvalidDataException(BrowserRecoveryMessage);
            return source;
        }
        if (!AfterlifeEntityProfileState.TryNormalizeEffectRealm(request.ProgressionControl.CurrentRealm, out var realm) ||
            !SpiritualSelfTreatmentRequestCodec.IsBoundActive(source,
                new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, request.ProgressionControl), selection,
                realm, request.ProgressionControl.NextChaosSeaTurnOrdinal))
            throw new InvalidDataException(BrowserRecoveryMessage);
        return source;
    }

    private Task<bool> ClaimBrowserPreparationAsync(PendingPlayerActionService.Binding binding) =>
        WithPendingActionLeaseAsync(async lease =>
        {
            using var original = _fs.HasBrowserOriginalOperation ? null : _fs.BeginBrowserOriginalOperation(binding);
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state?.Phase != "queued" || state.Json != binding.Json)
                throw new InvalidOperationException(BrowserRecoveryMessage);
            if (_fs.FileExists(lease, "input/turn_request.json") ||
                _fs.FileExists(lease, PendingTurnSnapshotManifestPath) ||
                _fs.FileExists(lease, PendingTurnSnapshotAuthority.AuthorityPath) ||
                _fs.FileExists(lease, "ready/turn_complete.json") ||
                _fs.FileExists(lease, "ready/turn_error.json"))
                throw new InvalidOperationException(BrowserRecoveryMessage);
            await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json,
                PendingPlayerActionService.CreatePhase(state, "preparing", new JsonObject
                {
                    ["historyBeforeJson"] = await CaptureBrowserHistoryAsync(lease)
                }));
            return true;
        });

    private Task<PendingPlayerActionService.Staged> PublishBrowserStagingAsync(
        PendingPlayerActionService.Binding binding, string requestJson) => WithPendingActionLeaseAsync(async lease =>
    {
        var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
        if (state?.Phase != "preparing" || state.Binding.ActionId != binding.ActionId)
            throw new InvalidOperationException(BrowserRecoveryMessage);
        if (!await CoordinatedStateWriteHelper.TryCommitAsync(_fs, lease,
                CoordinatedStateWriteHelper.CreateGuardWrite(PendingPlayerActionService.PendingPath, state.Json),
                new("input/turn_request.json", PreviousJson: null, requestJson, RequireCurrentBaseline: true)))
            throw new InvalidOperationException(BrowserRecoveryMessage);
        var provisional = new CanonicalBeforeImage(true,
            await _fs.ReadFileBytesAsync(lease, "input/turn_request.json") ?? throw new InvalidDataException(BrowserRecoveryMessage));
        requestJson = ProjectOrdinaryWoundOpportunities(lease, requestJson);
        var captured = new PendingPlayerActionService.Staged(binding, requestJson,
            await _fs.ReadFileAsync(lease, PendingTurnSnapshotManifestPath) ?? throw new InvalidDataException(BrowserRecoveryMessage),
            await _fs.ReadFileAsync(lease, PendingTurnSnapshotAuthority.AuthorityPath) ?? throw new InvalidDataException(BrowserRecoveryMessage), "",
            JsonNode.Parse(state.ProofJson!)!["historyBeforeJson"]?.GetValue<string>() ?? throw new InvalidDataException(BrowserRecoveryMessage));
        if (binding.SpiritualSelfTreatment is not null)
        {
            var manifest = StrictJsonAuthority.Deserialize<PendingTurnSnapshotManifest>(captured.ManifestJson, JsonOpts, "browser healing snapshot")!;
            var validated = await LoadValidatedPendingTurnSnapshotContextCoreAsync(manifest, requireCurrentContext: false, lease)
                ?? throw new InvalidDataException(BrowserRecoveryMessage);
            var path = AcceptedMechanicsPlan.WoundCommandPath;
            if (!validated.Payload.Files.TryGetValue(path, out var artifact))
                throw new InvalidDataException(BrowserRecoveryMessage);
            var bytes = await _fs.ReadFileBytesAsync(lease, artifact) ?? throw new InvalidDataException(BrowserRecoveryMessage);
            captured = captured with { SpiritualWoundRequestBytesBase64 = Convert.ToBase64String(bytes) };
        }
        ValidateDetachedBrowserBinding(captured);
        var stagedJson = PendingPlayerActionService.CreatePhase(state, "staged", PendingPlayerActionService.StagingProof(captured));
        await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, stagedJson,
            new CoordinatedStateWriteHelper.PlannedWrite("input/turn_request.json",
                PreviousJson: null, requestJson, RequireCurrentBaseline: true, ExactPrevious: provisional));
        await RequireFinalOrdinaryWoundProjectionAsync(lease, requestJson);
        var staged = captured with { Json = stagedJson };
        _fs.SealBrowserOriginalPreparation(staged);
        return staged;
    });

    private string ProjectOrdinaryWoundOpportunities(FileSystemManager.CanonicalWriteLease lease, string requestJson)
    {
        var request = JsonSerializer.Deserialize<TurnRequest>(requestJson, JsonOpts) ??
            throw new InvalidDataException("Ordinary request is missing before safe opportunity projection.");
        request.WoundOpportunities = MortalQteWoundOpportunityProjection.ReadCurrent(_fs, lease);
        return JsonSerializer.Serialize(request, JsonOpts);
    }

    private async Task RequireFinalOrdinaryWoundProjectionAsync(FileSystemManager.CanonicalWriteLease lease, string requestJson)
    {
        if (await _fs.ReadFileAsync(lease, "input/turn_request.json") != requestJson)
            throw new InvalidDataException("Ordinary final request changed before dispatch.");
        var request = JsonSerializer.Deserialize<TurnRequest>(requestJson, JsonOpts)!;
        if (!JsonNode.DeepEquals(request.WoundOpportunities, MortalQteWoundOpportunityProjection.ReadCurrent(_fs, lease)))
            throw new InvalidDataException("Ordinary safe opportunity projection changed before dispatch.");
    }

    private Task<PendingPlayerActionService.Staged> ClaimBrowserTerminalAsync(PendingPlayerActionService.Staged staged) =>
        WithPendingActionLeaseAsync(async lease =>
        {
            using var original = _fs.HasBrowserOriginalOperation ? null : _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state?.Phase != "staged" || state.Json != staged.Json)
                throw new InvalidOperationException(BrowserRecoveryMessage);
            ValidateDetachedBrowserBinding(staged);
            _fs.BeginBrowserOriginalProcessing(staged);
            var processingJson = PendingPlayerActionService.CreatePhase(state, "terminalProcessing", PendingPlayerActionService.StagingProof(staged));
            await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, processingJson);
            return staged with { Json = processingJson };
        });

    private async Task<string?> BeginBrowserRepairWaitAsync(string generation)
    {
        if (!_fs.HasBrowserOriginalOperation) return null;
        return await WithPendingActionLeaseAsync(async lease =>
        {
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state?.Phase != "terminalProcessing" || state.Binding.Generation != generation ||
                _fs.FileExists(lease, PendingPlayerActionService.RepairReadyPath)) return null;
            var bytes = await _fs.ReadFileBytesAsync(lease, PendingPlayerActionService.RepairRequestPath);
            if (bytes == null) return null;
            if (PendingPlayerActionService.ReadRepairWait(state) != null)
                throw new InvalidDataException("An original browser repair wait is already active.");
            var proof = PendingPlayerActionService.StagingProof(PendingPlayerActionService.ReadStaged(state));
            proof["repairWait"] = PendingPlayerActionService.BindRepairWait(state, bytes);
            var waiting = PendingPlayerActionService.CreatePhase(state, state.Phase, proof);
            _fs.AuthorizeBrowserRepairTransition(waiting);
            try { await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, waiting); }
            finally { _fs.ClearBrowserRepairTransition(); }
            return waiting;
        });
    }

    private Task EndBrowserRepairWaitAsync(string generation, string waiting) =>
        WithPendingActionLeaseAsync(async lease =>
        {
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state == null || state.Binding.Generation != generation || state.Json != waiting)
                throw new InvalidDataException("Original browser repair wait was replaced.");
            var processing = PendingPlayerActionService.CreatePhase(state, state.Phase,
                PendingPlayerActionService.StagingProof(PendingPlayerActionService.ReadStaged(state)));
            _fs.AuthorizeBrowserRepairTransition(processing);
            try { await PendingPlayerActionService.PublishAsync(_fs, lease, waiting, processing); }
            finally { _fs.ClearBrowserRepairTransition(); }
            return true;
        });

    private Task<PendingPlayerActionService.StoryProof> AppendBrowserStoryAsync(
        PendingPlayerActionService.Staged staged, GameResponse? response, string? location,
        IReadOnlyCollection<StoryEntityRef>? refs) => WithPendingActionLeaseAsync(lease =>
            _storyService.AppendOriginalBrowserTurnAsync(lease, staged.Binding,
                ValidateDetachedBrowserBinding(staged).TurnNumber,
                _stateManager.CurrentState.CurrentRealm ?? "Chaos Sea", _stateManager.CurrentState.Incarnation,
                response?.Response, location, refs));

    private async Task<PendingPlayerActionService.StoryProof?> TryAppendFinalizedOrdinaryHeldBrowserStoryAsync(
        OrdinaryHeldFinalizedPresentation held, PendingPlayerActionService.Staged staged,
        string action, GameResponse? response)
    {
        try
        {
            var refs = await ExtractStoryEntityRefsAsync(action);
            await InvokeSessionFinalizationCheckpointAsync(
                SessionFinalizationCheckpoint.OrdinaryHeldFinalizedPresentationBeforeStoryPublication);
            return await WithPendingActionLeaseAsync<PendingPlayerActionService.StoryProof?>(async lease =>
            {
                var pending = await PendingPlayerActionService.ReadAsync(_fs, lease);
                if (pending?.Phase != "terminalProcessing" || pending.Json != staged.Json ||
                    !await RequireOrdinaryHeldAuditClosingFenceAsync(lease, held.Frame, held.Readback, verifyStoryPrefix: true) ||
                    !MatchesHeldStoryRuntime(held, action, response) ||
                    ValidateDetachedBrowserBinding(staged).TurnNumber != held.Frame.TurnNumber ||
                    staged.Binding.ActionId != held.Frame.RequestId || staged.Binding.Generation != held.Readback.Generation ||
                    !await MatchesOriginalBrowserStoryContinuityForHeldAppendAsync(lease, staged.HistoryJson))
                    return null;
                var state = _stateManager.CurrentState;
                return await _storyService.AppendOriginalBrowserTurnAsync(lease, staged.Binding,
                    held.Frame.TurnNumber, state.CurrentRealm!, state.Incarnation,
                    held.Readback.Narrative, state.CurrentLocation, refs,
                    new BrowserAcceptedHistoryScan.HeldStoryAppendExpectation(held.Readback.StoryPrefix));
            });
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "Reviewed held browser story was not verified; preserve its finalized original.");
            return null;
        }
    }

    private async Task<bool> MatchesOriginalBrowserStoryContinuityForHeldAppendAsync(
        FileSystemManager.CanonicalWriteLease lease, string historyJson)
    {
        var expected = StrictJsonAuthority.Deserialize<JsonObject>(historyJson, JsonOpts, "original browser history")
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        var originals = expected.Where(pair => pair.Key != "game_state/history/chat_log.json").ToArray();
        var current = SelectOriginalStoryContinuityFiles(_fs.EnumerateFiles(lease, "*").ToArray()).ToArray();
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(current.Concat(originals.Select(pair => pair.Key)));
        if (!current.Order(StringComparer.Ordinal).SequenceEqual(originals.Where(pair => pair.Value is not null)
                .Select(pair => pair.Key).Order(StringComparer.Ordinal))) return false;
        foreach (var (path, witness) in originals)
        {
            if (!path.StartsWith("stories/", StringComparison.Ordinal) || !path.EndsWith(".jsonl", StringComparison.Ordinal))
                return false;
            var prefix = witness is null ? null : ReadAcceptedBrowserHistoryPrefix(witness);
            var match = await _fs.InspectAcceptedBrowserHistoryAsync(lease, path,
                (stream, length) => prefix is not null && length == prefix.Bytes &&
                    BrowserAcceptedHistoryScan.VerifyPrefix(stream, length, prefix));
            if (prefix is null ? match.HasValue : match != true) return false;
        }
        return true;
    }

    private static IEnumerable<string> OriginalBrowserArtifactInventory(PendingTurnSnapshotManifest manifest) =>
        manifest.Files.Values.Concat(manifest.RollbackBackups.Values).Concat([
            PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
            "input/turn_request.json", "ready/turn_complete.json", "ready/turn_error.json"])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private Task<bool> FinishAcceptedBrowserActionAsync(PendingPlayerActionService.Staged staged,
        PendingPlayerActionService.StoryProof story) => WithPendingActionLeaseAsync(async lease =>
    {
        var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
        if (state?.Phase != "terminalProcessing" || state.Json != staged.Json)
            throw new InvalidOperationException(BrowserRecoveryMessage);
        var manifest = ValidateDetachedBrowserBinding(staged);
        await ValidateBrowserHistoryAsync(lease, staged.HistoryJson, exact: false);
        await RequireAcceptedSpiritualResultAsync(staged, manifest, path => _fs.ReadFileBytesAsync(lease, path));
        var inventory = new JsonObject();
        foreach (var path in OriginalBrowserArtifactInventory(manifest))
        {
            // Completed ordinary tail must have removed only its original artifacts.
            // A child/current request or partial cleanup cannot certify completion.
            if (_fs.FileExists(lease, path)) throw new InvalidOperationException(BrowserRecoveryMessage);
            inventory[path] = false;
        }
        var proof = PendingPlayerActionService.StagingProof(staged);
        proof["terminalDisposition"] = "ordinaryAcceptedAndCleanupComplete";
        proof["cleanupInventory"] = inventory;
        proof["story"] = JsonSerializer.SerializeToNode(story, JsonOpts);
        var acceptedJson = PendingPlayerActionService.CreatePhase(state, "accepted", proof);
        await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, acceptedJson);
#if DEBUG
        _fs.BrowserDiagnosticMark("accepted-receipt-published");
#endif
        return true;
    });

    private async Task<string> CaptureBrowserHistoryAsync(FileSystemManager.CanonicalWriteLease lease)
    {
        var paths = EnumerateStoryContinuityFiles(lease).Append("game_state/history/chat_log.json").ToArray();
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(paths);
        var witness = new JsonObject();
        foreach (var path in paths.Order(StringComparer.Ordinal))
        {
            var bytes = await _fs.ReadFileBytesAsync(lease, path);
            witness[path] = bytes == null ? null : new JsonObject
            {
                ["bytes"] = bytes.Length, ["hash"] = PendingPlayerActionService.Hash(bytes)
            };
        }
        return witness.ToJsonString();
    }

    private Task ValidateBrowserHistoryAsync(FileSystemManager.CanonicalWriteLease lease,string json,bool exact) =>
        ValidateBrowserHistoryCoreAsync(json,exact,path=>_fs.ReadFileBytesAsync(lease,path),_fs.EnumerateFiles(lease,"*").ToArray());

    private static async Task ValidateBrowserHistoryCoreAsync(string json,bool exact,Func<string,Task<byte[]?>> read,string[] physicalInventory)
{
        var expected = StrictJsonAuthority.Deserialize<JsonObject>(json, JsonOpts, "original browser history")
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        var currentPaths = SelectOriginalStoryContinuityFiles(physicalInventory).Append("game_state/history/chat_log.json").ToArray();
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(currentPaths.Concat(expected.Select(pair => pair.Key)));
        if (exact && !currentPaths.Order(StringComparer.Ordinal).SequenceEqual(expected.Select(pair => pair.Key).Order(StringComparer.Ordinal)))
            throw new InvalidDataException(BrowserRecoveryMessage);
        foreach (var (path, witness) in expected)
        {
            if (!exact && path == "game_state/history/chat_log.json") continue;
            if (path != "game_state/history/chat_log.json" &&
                (!path.StartsWith("stories/", StringComparison.Ordinal) || !path.EndsWith(".jsonl", StringComparison.Ordinal)))
                throw new InvalidDataException(BrowserRecoveryMessage);
            var bytes = await read(path);
            if (witness == null) { if (bytes != null) throw new InvalidDataException(BrowserRecoveryMessage); continue; }
            var count = witness["bytes"]!.GetValue<int>();
            if (bytes == null || count < 0 || bytes.Length < count || (exact && bytes.Length != count) ||
                PendingPlayerActionService.Hash(bytes[..count]) != witness["hash"]?.GetValue<string>())
                throw new InvalidDataException(BrowserRecoveryMessage);
        }
    }

    private static readonly string[] BrowserSettlementWorkPaths =
    [ValidationRepairRequestPath, ValidationRepairReadyPath, "game_state/control/terminal_protocol_failure_request.json"];

    private Task<bool> FinishRestoredBrowserActionAsync(PendingPlayerActionService.Staged staged, string disposition, string terminalSignalJson) =>
        WithPendingActionLeaseAsync(async lease =>
        {
            var state = await PendingPlayerActionService.ReadAsync(_fs, lease);
            if (state?.Phase != "terminalProcessing" || state.Json != staged.Json ||
                disposition is not ("originalTerminalErrorRestored" or "originalTerminalRejectedRestored"))
                throw new InvalidOperationException(BrowserRecoveryMessage);
            var proof = PendingPlayerActionService.StagingProof(staged);
            proof["terminalDisposition"] = disposition;
            proof["terminalSignalJson"] = terminalSignalJson;
            var settled = PendingPlayerActionService.CreatePhase(state, "settled", proof);
            var candidate = PendingPlayerActionService.ReadStaged(PendingPlayerActionService.Parse(settled, staged.Binding.Generation));
            await ValidateRestoredBrowserSettlementAsync(lease, candidate, ValidateDetachedBrowserBinding(staged));
            await PendingPlayerActionService.PublishAsync(_fs, lease, state.Json, settled);
            return true;
        });

    private Task ValidateRestoredBrowserSettlementAsync(FileSystemManager.CanonicalWriteLease lease,
        PendingPlayerActionService.Staged staged,PendingTurnSnapshotManifest manifest) =>
        ValidateRestoredBrowserSettlementCoreAsync(staged,manifest,path=>_fs.ReadFileBytesAsync(lease,path),
            path=>_fs.FileExists(lease,path),_fs.EnumerateFiles(lease,"*").ToArray());

    private static async Task ValidateRestoredBrowserSettlementCoreAsync(PendingPlayerActionService.Staged staged,
        PendingTurnSnapshotManifest manifest,Func<string,Task<byte[]?>> read,Func<string,bool> exists,string[] physicalInventory)
{
        var state = PendingPlayerActionService.Parse(staged.Json, staged.Binding.Generation);
        var disposition = JsonNode.Parse(state.ProofJson!)!["terminalDisposition"]?.GetValue<string>();
        var terminalJson = JsonNode.Parse(state.ProofJson!)!["terminalSignalJson"]?.GetValue<string>()
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        _ = StrictJsonAuthority.Deserialize<JsonObject>(terminalJson, JsonOpts, "original browser terminal disposition");
        var signal = ParseReadySignalMetadataCore(terminalJson);
        var terminalKind = disposition == "originalTerminalErrorRestored" ? "turn_error" : "turn_complete";
        if (disposition is not ("originalTerminalErrorRestored" or "originalTerminalRejectedRestored") ||
            signal == null || !string.IsNullOrWhiteSpace(signal.HarnessSource) ||
            signal.SessionId != manifest.SessionId || signal.RequestId != manifest.RequestId || signal.TurnNumber != manifest.TurnNumber ||
            !HasValidTerminalSignalContract(terminalKind, signal) ||
            !PendingTurnSnapshotAuthority.TryReadDetachedAuthorityPayload(staged.AuthorityJson, out var original) ||
            original == null || original.RollbackHashMode != PendingTurnSnapshotAuthority.ExactRollbackHashMode)
            throw new InvalidDataException(BrowserRecoveryMessage);
        RequireExactBrowserPhysicalInventory(physicalInventory);
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(original.RollbackBaselineFiles
            .Concat(original.RollbackBackups.Keys).Concat(original.RollbackBackupHashes.Keys));
        var expected = original.RollbackBackupHashes.Keys.Order(StringComparer.Ordinal).ToArray();
        if (expected.Length == 0 ||
            !expected.SequenceEqual(original.RollbackBackups.Keys.Order(StringComparer.Ordinal)) ||
            !expected.SequenceEqual(original.RollbackBaselineFiles.Order(StringComparer.Ordinal)))
            throw new InvalidDataException(BrowserRecoveryMessage);
        // Legacy signed inventories keep their exact original coordinates.
        // Only restorably owned world members are compared to current state.
        var worldExpected = expected.Where(path => !IsRuntimeOwnerStatusOutsideTurnRollback(path)).ToArray();
        if (worldExpected.Length == 0 ||
            !worldExpected.SequenceEqual(EnumerateOriginalBrowserRollbackTrackedFiles(physicalInventory).Order(StringComparer.Ordinal)))
            throw new InvalidDataException(BrowserRecoveryMessage);
        foreach (var path in worldExpected)
        {
            var bytes = await read(path);
            if (bytes == null || PendingPlayerActionService.Hash(bytes) != original.RollbackBackupHashes[path])
                throw new InvalidDataException(BrowserRecoveryMessage);
        }
        foreach (var path in OriginalBrowserArtifactInventory(manifest).Concat(BrowserSettlementWorkPaths))
            if (exists(path)) throw new InvalidDataException(BrowserRecoveryMessage);
        await ValidateBrowserHistoryCoreAsync(staged.HistoryJson,true,read,physicalInventory);
    }

    /// <summary>
    /// Requires the current complete settlement for the authenticated staged wound
    /// original. Both immediate completion and retained accepted-record readers use this predicate.
    /// </summary>
    internal static async Task RequireAcceptedSpiritualResultAsync(PendingPlayerActionService.Staged staged,
        PendingTurnSnapshotManifest manifest, Func<string, Task<byte[]?>> read)
    {
        if (staged.Binding.SpiritualSelfTreatment is null) return;
        // The enclosing detached-original validator already authenticated the exact bytes/maps.
        // Parse the retained DATA without issuing another live snapshot authority after cleanup.
        var request = StrictJsonAuthority.Deserialize<TurnRequest>(staged.RequestJson, JsonOpts, "accepted browser healing request")!;
        var source = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(
            Convert.FromBase64String(staged.SpiritualWoundRequestBytesBase64!)), JsonOpts, "accepted original healing source")!;
        if (staged.Binding.SpiritualSelfTreatment.MortalTreatment is not null)
        {
            if (!manifest.Files.ContainsKey(ProgressionScheduleService.SchedulePath) ||
                !manifest.SnapshotFileHashes.TryGetValue(ProgressionScheduleService.SchedulePath, out var originalScheduleHash))
                throw new InvalidDataException(BrowserRecoveryMessage);
            _ = await MortalWoundTreatmentCompletion.RequirePublishedAsync(request, manifest.ManifestPayloadHash,
                staged.Binding.Generation, staged.Binding.SpiritualSelfTreatment, source, originalScheduleHash, read);
            return;
        }
        if (staged.Binding.SpiritualSelfTreatment.MortalDiagnosis is not null)
        {
            _ = await MortalWoundDiagnosisCompletion.RequirePublishedAsync(request, manifest.ManifestPayloadHash,
                staged.Binding.Generation, staged.Binding.SpiritualSelfTreatment, source, read);
            return;
        }
        if (SpiritualCombatHealingIntent.IsKind(source))
        {
            if (request.ProgressionControl is null || !await ProgressionScheduleService.IsPublishedSpiritualCombatCoreAsync(
                request.ProgressionControl, manifest.SessionId, manifest.RequestId, manifest.TurnNumber, read,
                manifest.ManifestPayloadHash, source, request.SpiritualHealing))
                throw new InvalidDataException(BrowserRecoveryMessage);
            return;
        }
        if (request.ProgressionControl is null || !await ProgressionScheduleService.IsPublishedSpiritualCycleCoreAsync(
                request.ProgressionControl, manifest.SessionId, manifest.RequestId, manifest.TurnNumber, read,
                manifest.ManifestPayloadHash, source))
            throw new InvalidDataException(BrowserRecoveryMessage);
    }

    private Task ValidateAcceptedBrowserRecordAsync(FileSystemManager.CanonicalWriteLease lease,
        PendingPlayerActionService.State state,PendingTurnSnapshotManifest manifest) =>
        ValidateAcceptedBrowserRecordCoreAsync(state,manifest,path=>_fs.ReadFileBytesAsync(lease,path),
            path=>_fs.FileExists(lease,path),_fs.EnumerateFiles(lease,"*").ToArray(),
            (path, verify) => _fs.InspectAcceptedBrowserHistoryAsync(lease, path, verify));

    private static bool? InspectBufferedBrowserHistory(byte[]? bytes, Func<Stream,long,bool> verify)
    {
        if (bytes is null) return null;
        using var input = new MemoryStream(bytes, writable: false);
        return verify(input, bytes.LongLength);
    }

    private static BrowserAcceptedHistoryScan.Prefix ReadAcceptedBrowserHistoryPrefix(JsonNode witness) =>
        new(witness["bytes"]!.GetValue<int>(), witness["hash"]?.GetValue<string>() ?? "");

    private static async Task ValidateAcceptedBrowserRecordCoreAsync(PendingPlayerActionService.State state,
        PendingTurnSnapshotManifest manifest,Func<string,Task<byte[]?>> read,Func<string,bool> exists,string[] physicalInventory,
        Func<string,Func<Stream,long,bool>,Task<bool?>> inspectHistory)
    {
        var staged = PendingPlayerActionService.ReadStaged(state);
        var proof = JsonNode.Parse(state.ProofJson!)!.AsObject();
        var disposition = proof["terminalDisposition"]?.GetValue<string>();
        if (disposition is not ("ordinaryAcceptedAndCleanupComplete" or "mortalJointAcceptedAndCleanupComplete"))
            throw new InvalidDataException(BrowserRecoveryMessage);
        var inventory = proof["cleanupInventory"]?.AsObject() ?? throw new InvalidDataException(BrowserRecoveryMessage);
        var expectedInventory = OriginalBrowserArtifactInventory(manifest).ToArray();
        if (inventory.Count != expectedInventory.Length) throw new InvalidDataException(BrowserRecoveryMessage);
        foreach (var path in expectedInventory)
            if (inventory[path]?.GetValue<bool>() != false || exists(path))
                throw new InvalidDataException(BrowserRecoveryMessage);
        var story = proof["story"]?.Deserialize<PendingPlayerActionService.StoryProof>(JsonOpts)
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        await ValidateAcceptedBrowserStoryAndResultAsync(staged, manifest, story, read, physicalInventory, inspectHistory);
        if (disposition == "mortalJointAcceptedAndCleanupComplete")
            await MortalQteDecisionPublication.RequireBrowserJointSettlementAsync(staged, manifest,
                proof["jointMarkerHash"]?.GetValue<string>() ?? throw new InvalidDataException(BrowserRecoveryMessage),
                proof["jointProjectionHash"]?.GetValue<string>() ?? throw new InvalidDataException(BrowserRecoveryMessage), story,
                proof["jointOriginalSoulBase64"]?.GetValue<string>() ?? throw new InvalidDataException(BrowserRecoveryMessage), read);
        else if (proof.ContainsKey("jointMarkerHash") || proof.ContainsKey("jointProjectionHash") || proof.ContainsKey("jointOriginalSoulBase64"))
            throw new InvalidDataException(BrowserRecoveryMessage);
    }

    private static async Task ValidateAcceptedBrowserStoryAndResultAsync(PendingPlayerActionService.Staged staged,
        PendingTurnSnapshotManifest manifest, PendingPlayerActionService.StoryProof story,
        Func<string,Task<byte[]?>> read,string[] physicalInventory,
        Func<string,Func<Stream,long,bool>,Task<bool?>> inspectHistory)
    {
        if (!story.Path.StartsWith("stories/", StringComparison.Ordinal) || story.Path.Contains("..") ||
            story.Path.Contains('\\') || !story.Path.EndsWith(".jsonl", StringComparison.Ordinal) || story.PrefixBytes <= 0)
            throw new InvalidDataException(BrowserRecoveryMessage);

        var expected = StrictJsonAuthority.Deserialize<JsonObject>(staged.HistoryJson, JsonOpts, "original browser history")
            ?? throw new InvalidDataException(BrowserRecoveryMessage);
        var currentPaths = SelectOriginalStoryContinuityFiles(physicalInventory).Append("game_state/history/chat_log.json");
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(currentPaths.Concat(expected.Select(pair => pair.Key)).Append(story.Path));

        BrowserAcceptedHistoryScan.Prefix? original = null;
        foreach (var (path, witness) in expected)
        {
            if (path == "game_state/history/chat_log.json") continue; // Existing accepted-mode exclusion.
            if (!path.StartsWith("stories/", StringComparison.Ordinal) || !path.EndsWith(".jsonl", StringComparison.Ordinal))
                throw new InvalidDataException(BrowserRecoveryMessage);
            if (path == story.Path)
            {
                // An explicit original absence cannot also witness a present
                // accepted chapter. The ordinary capture omits new paths.
                original = ReadAcceptedBrowserHistoryPrefix(witness ?? throw new InvalidDataException(BrowserRecoveryMessage));
                continue;
            }
            var matches = await inspectHistory(path, (stream, length) => witness is not null &&
                BrowserAcceptedHistoryScan.VerifyPrefix(stream, length, ReadAcceptedBrowserHistoryPrefix(witness)));
            if (witness is null ? matches.HasValue : matches != true)
                throw new InvalidDataException(BrowserRecoveryMessage);
        }

        var accepted = new BrowserAcceptedHistoryScan.Prefix(story.PrefixBytes, story.PrefixHash);
        if (await inspectHistory(story.Path, (stream, length) => BrowserAcceptedHistoryScan.VerifyStory(stream, length,
            original, accepted, story.RowJson, staged.Binding.ActionId, staged.Binding.Generation,
            staged.Binding.Action, manifest.TurnNumber)) != true)
            throw new InvalidDataException(BrowserRecoveryMessage);

        await RequireAcceptedSpiritualResultAsync(staged, manifest, read);
    }
}
