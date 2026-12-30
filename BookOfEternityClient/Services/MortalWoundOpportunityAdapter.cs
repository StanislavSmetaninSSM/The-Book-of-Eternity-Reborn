using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.UI;

namespace BookOfEternityClient.Services;

/// <summary>
/// Converts the GM-visible correlation for one Mortal wound occurrence into the
/// ordinary wound-response input. All mechanical authority is reconstructed from the
/// active detached pending-turn snapshot; this adapter never writes canonical state.
/// </summary>
internal static partial class MortalWoundOpportunityAdapter
{
    private const string SourcePath = "woundSourceEvent";
    private const int MaximumAcceptedEventOrdinal = 159;
    private const int MaximumReadableLength = 2_000;
    internal const string DecisionPath = "output/mortal_wound_decisions.json";
    internal const string PrivateSourceIssueSection = "mortal_qte_private_source";
    private const string EmptyReceiptJson = "{\"schemaVersion\":1,\"nextOrdinal\":1,\"receipts\":[]}";
    private const string EmptyHistoryJson = "{\"schemaVersion\":1,\"nextOrdinal\":1,\"transitions\":[]}";

    // The GM supplies only the closed decision. All source correlation is reconstructed
    // from the same official snapshot used to project the single safe opportunity.
    // Null means the signed projection is empty and no draft was supplied.
    internal static WoundResponseInputCompositionResult? ComposeQteAcceptedResponse(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease, string? rawDraft, string? scene) =>
        ComposeQteAcceptedResponse(fs, lease, rawDraft, scene, out _);

    internal static WoundResponseInputCompositionResult? ComposeQteAcceptedResponse(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease, string? rawDraft, string? scene,
        out MortalWoundOpportunityReceiptConsumePlanResult? exactReplay) =>
        ComposeQteAcceptedResponse(fs, lease, rawDraft, scene, out exactReplay, out _);

    internal static WoundResponseInputCompositionResult? ComposeQteAcceptedResponse(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease, string? rawDraft, string? scene,
        out MortalWoundOpportunityReceiptConsumePlanResult? exactReplay, out WoundOpportunityAuthority? repairOpportunity)
    {
        exactReplay = null;
        repairOpportunity = null;
        fs.EnsureCanonicalWriteLeaseActive(lease);
        PendingTurnSnapshotReadAuthority snapshot;
        JsonArray offered;
        try
        {
            snapshot = MortalQteWoundOpportunityProjection.ReadSnapshot(fs, lease);
            offered = MortalQteWoundOpportunityProjection.Project(snapshot);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or DecoderFallbackException)
        {
            return SourceFailure(error);
        }
        JsonElement draft;
        JsonElement reference;
        try
        {
            if (offered.Count == 0)
            {
                if (rawDraft is null) return null;
                throw new InvalidDataException("No signed physical QTE opportunity permits a decision draft.");
            }
            if (rawDraft is null) throw new InvalidDataException("The signed physical QTE opportunity requires one decision draft.");
            draft = StrictJsonAuthority.Deserialize<JsonElement>(rawDraft,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, "Mortal wound decision draft");
            if (draft.ValueKind != JsonValueKind.Object ||
                !draft.TryGetProperty("decision", out var decision) || decision.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("A decision must be one exact closed object.");
            var fields = decision.GetString() switch
            {
                "none" => Set("opportunityRef", "decision"),
                "materialize" => Set("opportunityRef", "decision", "woundRef", "proposal"),
                _ => throw new InvalidDataException("Only none or materialize is permitted.")
            };
            if (draft.EnumerateObject().Count() != fields.Count ||
                draft.EnumerateObject().Any(property => !fields.Contains(property.Name)) ||
                !draft.TryGetProperty("opportunityRef", out reference) || reference.ValueKind != JsonValueKind.String ||
                reference.GetString() != offered[0]!["opportunityRef"]!.GetValue<string>())
                throw new InvalidDataException("The exact decision fields and signed offered reference are required.");
            if (decision.GetString() == "materialize" &&
                (draft.GetProperty("woundRef").ValueKind != JsonValueKind.String ||
                 !Exact(draft.GetProperty("woundRef").GetString()) ||
                 draft.GetProperty("proposal").ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Materialize requires a local woundRef and one proposal object.");

        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            return Failure(new[] { new ValidationIssue(DecisionPath, IssueSeverity.Error,
                "Mortal wound decision refused: " + error.Message, "mortal_wound_decision_draft_invalid") });
        }
        try
        {
            var signed = MortalWoundOccurrenceState.Parse(
                MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot, MortalWoundOccurrenceState.StatePath),
                MortalWoundOccurrenceState.StatePath);
            if (!signed.IsValid || signed.State is null) return Failure(signed.Issues.Select(PrivateSourceIssue));
            var occurrence = signed.State.Occurrences.Single(row => row.OpportunityRef == reference.GetString());
            var correlation = JsonSerializer.SerializeToElement(new
            {
                SchemaVersion = 1, occurrence.AdapterKind, occurrence.AcceptedEventOrdinal, occurrence.OpportunityRef,
                occurrence.Owner, occurrence.Domain, occurrence.ProfileKey, occurrence.Source, occurrence.Outcome,
                SafeContext = new
                {
                    occurrence.SafeContext.Target, occurrence.SafeContext.Cause, occurrence.SafeContext.AllowedLocationKinds
                }
            }, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed);
            var result = ComposeAcceptedResponseCore(fs, lease, correlation,
                new GameResponse { Response = scene ?? string.Empty, WoundDecisions = [draft] }, out exactReplay, out repairOpportunity);
            return result.Success ? result : Failure(result.Issues.Select(issue =>
                issue.FilePath == "woundDecisions[0]" || issue.FilePath.StartsWith("woundDecisions[0].", StringComparison.Ordinal) ||
                issue.WoundRepairContext is not null && WoundRepairPacketBuilder.IsRepairableIssue(issue)
                    ? issue : PrivateSourceIssue(issue)));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or DecoderFallbackException)
        {
            return SourceFailure(error);
        }

        static WoundResponseInputCompositionResult SourceFailure(Exception error) => Failure(new[]
        {
            new ValidationIssue(MortalWoundOccurrenceState.StatePath, IssueSeverity.Error,
                "Mortal wound source authority refused: " + error.Message, "mortal_wound_decision_source_authority_invalid",
                actor: "Client", section: PrivateSourceIssueSection)
        });
    }

    internal static ValidationIssue PrivateSourceIssue(ValidationIssue issue) => new(
        issue.FilePath, issue.Severity, issue.Message, issue.Code, actor: "Client", section: PrivateSourceIssueSection,
        expected: issue.Expected, actual: issue.Actual, repairHint: issue.RepairHint, category: issue.Category,
        repairTargetFiles: issue.RepairTargetFiles)
    {
        FactionRepairClassification = issue.FactionRepairClassification,
        MortalItemRepairContext = issue.MortalItemRepairContext,
        MortalLocationRepairContext = issue.MortalLocationRepairContext,
        EffectRepairContext = issue.EffectRepairContext,
        WoundRepairContext = issue.WoundRepairContext?.Clone()
    };

    private static readonly IReadOnlySet<string> RootFields = Set(
        "schemaVersion",
        "adapterKind",
        "acceptedEventOrdinal",
        "opportunityRef",
        "owner",
        "domain",
        "profileKey",
        "source",
        "outcome",
        "safeContext",
        "worseningTarget");
    private static readonly IReadOnlySet<string> OwnerFields = Set(
        "realm", "ownerKind", "ownerId", "carrierPath");
    private static readonly IReadOnlySet<string> SourceFields = Set(
        "kind", "sourceId", "state");
    private static readonly IReadOnlySet<string> OutcomeFields = Set(
        "kind", "maximumSeverityRank", "readableCause");
    private static readonly IReadOnlySet<string> SafeContextFields = Set(
        "target", "cause", "allowedLocationKinds");
    private static readonly IReadOnlySet<string> WorseningTargetFields = Set(
        "woundId", "causeKind");
    private static readonly IReadOnlySet<string> AdapterKinds = Set(
        "formal", "qte", "combat", "trap", "check", "hazard", "narrative");
    private static readonly IReadOnlySet<string> LocationKinds = Set(
        "anatomical", "systemic", "mental", "spiritual_axis", "other");
    private static readonly string[] WoundCarrierPaths =
    {
        WoundCarrierCatalog.PlayerPath,
        WoundCarrierCatalog.NpcPath,
        WoundCarrierCatalog.EnemiesPath,
        WoundCarrierCatalog.AlliesPath,
        WoundCarrierCatalog.AfterlifeProfilesPath
    };

    internal static WoundResponseInputCompositionResult ComposeAcceptedResponse(
        FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease,
        JsonElement sourceEvent,
        GameResponse gameResponse) => ComposeAcceptedResponseCore(fs, lease, sourceEvent, gameResponse, out _);

    private static WoundResponseInputCompositionResult ComposeAcceptedResponseCore(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease, JsonElement sourceEvent,
        GameResponse gameResponse, out MortalWoundOpportunityReceiptConsumePlanResult? exactReplay) =>
        ComposeAcceptedResponseCore(fs, lease, sourceEvent, gameResponse, out exactReplay, out _);

    private static WoundResponseInputCompositionResult ComposeAcceptedResponseCore(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease, JsonElement sourceEvent,
        GameResponse gameResponse, out MortalWoundOpportunityReceiptConsumePlanResult? exactReplay,
        out WoundOpportunityAuthority? repairOpportunity)
    {
        exactReplay = null;
        repairOpportunity = null;
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(gameResponse);
        fs.EnsureCanonicalWriteLeaseActive(lease);

        var issues = new List<ValidationIssue>();
        if (!TryParseSourceCorrelation(sourceEvent, issues, out var correlation))
            return Failure(issues);

        var requiredPaths = new List<string>
        {
            MortalWoundOccurrenceState.StatePath
        };
        if (correlation!.WorseningTarget is not null)
            requiredPaths.AddRange(WoundCarrierPaths);
        var snapshotRead = PendingTurnSnapshotReader.ReadCurrent(
            fs,
            lease,
            PendingTurnSnapshotPathSelection.CreateWithObservedOptionalPaths(requiredPaths,
                [MortalWoundOpportunityReceiptState.StatePath, WoundHistoryState.HistoryPath]));
        if (!snapshotRead.Success || snapshotRead.Snapshot is null)
            return Failure(snapshotRead.Issues);
        var snapshot = snapshotRead.Snapshot;

        if (!TryParseOccurrenceState(
                snapshot.ReadRequiredBytes(MortalWoundOccurrenceState.StatePath),
                issues,
                out var signedOccurrences) ||
            !TryParseReceiptState(
                Encoding.UTF8.GetBytes(MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot,
                    MortalWoundOpportunityReceiptState.StatePath) ?? EmptyReceiptJson),
                issues,
                out var signedReceipts) ||
            !TryParseHistoryState(
                Encoding.UTF8.GetBytes(MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot,
                    WoundHistoryState.HistoryPath) ?? EmptyHistoryJson),
                issues,
                out var signedHistory))
        {
            return Failure(issues);
        }

        issues.AddRange(
            MortalWoundOpportunityReceiptState.ValidateConsumedOccurrenceAgreement(
                signedOccurrences!,
                signedReceipts!));
        issues.AddRange(
            MortalWoundOpportunityReceiptState.ValidateHistoryAgreement(
                signedReceipts!,
                signedHistory!));
        if (issues.Count != 0)
            return Failure(issues);

        var matches = signedOccurrences!.Occurrences
            .Where(value => string.Equals(
                value.OpportunityRef,
                correlation!.OpportunityRef,
                StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
        {
            Add(
                issues,
                SourcePath + ".opportunityRef",
                "mortal_wound_opportunity_adapter_occurrence_unresolved",
                "one exact signed pending Mortal-wound occurrence",
                $"matches={matches.Length}");
            return Failure(issues);
        }

        var occurrence = matches[0];
        ValidateCorrelation(correlation!, occurrence, issues);
        if (issues.Count != 0)
            return Failure(issues);

        if (!TryReadCurrentPartition(
                fs,
                lease,
                snapshot,
                signedOccurrences,
                signedReceipts!,
                signedHistory!,
                issues,
                out var currentReceipts,
                out var currentHistory))
        {
            return Failure(issues);
        }

        var producerBatch = signedOccurrences.Occurrences
            .Where(value => string.Equals(
                value.ProducerOperationKey,
                occurrence.ProducerOperationKey,
                StringComparison.Ordinal))
            .ToArray();
        var consumedProducerBatch = signedReceipts!.Receipts
            .Where(value => string.Equals(
                value.ProducerOperationKey,
                occurrence.ProducerOperationKey,
                StringComparison.Ordinal))
            .ToArray();
        var rebound = WoundAcceptedEventAuthorityComposer.RebindMortalOccurrence(
            occurrence,
            producerBatch,
            consumedProducerBatch,
            snapshot.SessionId,
            snapshot.RequestId,
            snapshot.SnapshotToken,
            snapshot.TurnNumber);
        if (!rebound.Success)
            return Failure(rebound.Issues);

        var binding = new WoundAcceptedTurnBinding(
            snapshot.SessionId,
            snapshot.RequestId,
            snapshot.SnapshotToken,
            snapshot.Realm,
            snapshot.TurnNumber,
            rebound.Events,
            rebound.EventsFingerprint);
        var selectedEvent = rebound.Events[occurrence.AcceptedEventOrdinal];

        WoundOpportunityWorseningTargetEvidence? worseningEvidence = null;
        if (occurrence.WorseningTarget is not null &&
            !TryResolveSignedWorseningTarget(
                snapshot,
                occurrence,
                issues,
                out worseningEvidence))
        {
            return Failure(issues);
        }

        var opportunityResult = WoundOpportunityAuthority.Compose(
            new WoundOpportunityBuildRequest(
                binding,
                occurrence.OccurrenceId,
                occurrence.OpportunityRef,
                selectedEvent.EventRef,
                occurrence.Owner with { },
                occurrence.Domain,
                occurrence.ProfileKey,
                occurrence.Source.Kind,
                occurrence.Source.SourceId,
                occurrence.Source.State,
                new WoundOpportunityEventEvidence(
                    occurrence.AdapterKind,
                    selectedEvent.Kind,
                    selectedEvent.AuthorityId,
                    occurrence.Outcome.Kind,
                    occurrence.Outcome.MaximumSeverityRank,
                    occurrence.Outcome.ReadableCause),
                occurrence.HardMaximumSeverityRank,
                ProjectGuarantee(occurrence.GuaranteedTrigger),
                WoundOpportunityAuthority.CloneSafeContext(
                    occurrence.SafeContext),
                worseningEvidence));
        if (!opportunityResult.Success || opportunityResult.Opportunity is null)
            return Failure(opportunityResult.Issues);
        // This existing adapter-issued opportunity can constrain rejected draft repair;
        // it never makes that rejected proposal an accepted command.
        repairOpportunity = WoundAcceptedTurnData.CloneOpportunity(opportunityResult.Opportunity);

        var priorReceipts = currentReceipts!.Receipts
            .Select(value => new WoundOpportunityDecisionReceipt(
                value.OpportunityId,
                value.DecisionFingerprint,
                value.OperationKey))
            .ToArray();
        var fresh = WoundResponseInputComposer.Compose(
            binding,
            new[] { opportunityResult.Opportunity },
            gameResponse.WoundDecisions,
            PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(
                gameResponse.Response),
            Array.Empty<WoundOpportunityDecisionReceipt>());
        if (!fresh.Success)
            return fresh;
        var matchingReceipts = currentReceipts.Receipts.Where(value =>
            string.Equals(
                value.OpportunityId,
                opportunityResult.Opportunity.OpportunityId,
                StringComparison.Ordinal)).ToArray();
        if (matchingReceipts.Length != 0)
        {
            if (!TryReadFreshDecision(
                    fresh,
                    out var expectedDecision,
                    out var expectedReceipt,
                    out var expectedWoundId,
                    out var expectedTransitionId))
            {
                return Failure(new[]
                {
                    new ValidationIssue(
                        SourcePath,
                        IssueSeverity.Error,
                        "Mortal wound replay could not be reconstructed.",
                        "mortal_wound_opportunity_adapter_receipt_replay_mismatch")
                });
            }
            if (expectedDecision == "materialize")
            {
                if (!currentHistory!.TryResolveExactOperation(expectedReceipt!.OperationKey, out var acceptedTransition) ||
                    acceptedTransition is null || acceptedTransition.Kind != (occurrence.WorseningTarget is null ? "create" : "worsen"))
                    return Failure(new[] { new ValidationIssue(WoundHistoryState.HistoryPath, IssueSeverity.Error,
                        "The replay operation has no exact accepted materialization transition.",
                        "mortal_wound_opportunity_adapter_receipt_replay_mismatch") });
                expectedWoundId = acceptedTransition.WoundId;
                expectedTransitionId = acceptedTransition.TransitionId;
            }
            var replayIssues = MortalWoundOpportunityReceiptState.ValidateExactReplay(
                currentReceipts,
                opportunityResult.Opportunity,
                snapshot.TurnNumber,
                expectedDecision!,
                expectedReceipt!,
                expectedWoundId,
                expectedTransitionId,
                currentHistory!);
            if (replayIssues.Count != 0)
                return Failure(replayIssues);
            var currentPending = MortalWoundOccurrenceState.Parse(fs.ReadFileSync(MortalWoundOccurrenceState.StatePath),
                MortalWoundOccurrenceState.StatePath);
            if (!currentPending.IsValid || currentPending.State is null) return Failure(currentPending.Issues);
            var replay = MortalWoundOpportunityReceiptState.PlanConsumeAndAppend(currentPending.State, currentReceipts,
                new(new(snapshot.SessionId, snapshot.RequestId, snapshot.SnapshotToken, snapshot.TurnNumber),
                    opportunityResult.Opportunity.OpportunityId, opportunityResult.Opportunity.AuthorityFingerprint,
                    expectedDecision!, expectedReceipt!.DecisionFingerprint, expectedReceipt.OperationKey,
                    expectedWoundId, expectedTransitionId), currentHistory!);
            if (replay.Disposition != "exact_replay" || replay.Issues.Count != 0 ||
                replay.OccurrenceState is null || replay.ReceiptState is null) return Failure(replay.Issues);
            exactReplay = replay;
        }
        var composition = WoundResponseInputComposer.Compose(
            binding,
            new[] { opportunityResult.Opportunity },
            gameResponse.WoundDecisions,
            PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(
                gameResponse.Response),
            priorReceipts);
        return composition.Success ? composition.WithSourceBinding(binding) : composition;
    }

    private static bool TryParseSourceCorrelation(
        JsonElement root,
        List<ValidationIssue> issues,
        out SourceCorrelation? correlation)
    {
        correlation = null;
        if (root.ValueKind != JsonValueKind.Object)
        {
            Add(
                issues,
                SourcePath,
                "mortal_wound_opportunity_adapter_invalid_root",
                "one closed version-1 source correlation object",
                root.ValueKind.ToString());
            return false;
        }

        ResourceMaterializationContract.FindDuplicateProperties(
            root,
            SourcePath,
            issues,
            "mortal_wound_opportunity_adapter_duplicate_property");
        ResourceMaterializationContract.ValidateClosedObject(
            root,
            SourcePath,
            RootFields,
            issues,
            "mortal_wound_opportunity_adapter_unknown_field");

        var schemaVersion = ReadInteger(
            root,
            "schemaVersion",
            SourcePath,
            issues);
        var adapterKind = ReadText(root, "adapterKind", SourcePath, issues);
        var acceptedEventOrdinal = ReadInteger(
            root,
            "acceptedEventOrdinal",
            SourcePath,
            issues);
        var opportunityRef = ReadText(
            root,
            "opportunityRef",
            SourcePath,
            issues);
        var owner = ParseOwner(root, issues);
        var domain = ReadText(root, "domain", SourcePath, issues);
        var profileKey = ReadText(root, "profileKey", SourcePath, issues);
        var source = ParseSource(root, issues);
        var outcome = ParseOutcome(root, issues);
        var safeContext = ParseSafeContext(root, issues);
        var worseningTarget = ParseWorseningTarget(root, issues);

        if (schemaVersion != 1)
            Invalid(issues, SourcePath + ".schemaVersion");
        if (adapterKind is null || !AdapterKinds.Contains(adapterKind))
            Invalid(issues, SourcePath + ".adapterKind");
        if (acceptedEventOrdinal is null or < 0 or > MaximumAcceptedEventOrdinal)
            Invalid(issues, SourcePath + ".acceptedEventOrdinal");
        if (!PublicRefIsValid(opportunityRef))
            Invalid(issues, SourcePath + ".opportunityRef");
        if (owner is not null && !MortalOwnerIsValid(owner))
            Invalid(issues, SourcePath + ".owner");
        if (!string.Equals(domain, "physical", StringComparison.Ordinal))
            Invalid(issues, SourcePath + ".domain");
        if (!Exact(profileKey))
            Invalid(issues, SourcePath + ".profileKey");
        if (source is not null &&
            (!Exact(source.Kind) || !Exact(source.SourceId) || !Exact(source.State)))
        {
            Invalid(issues, SourcePath + ".source");
        }
        if (outcome is not null &&
            (!string.Equals(outcome.Kind, "harmful", StringComparison.Ordinal) ||
             outcome.MaximumSeverityRank is < 1 or > 4 ||
             !Readable(outcome.ReadableCause)))
        {
            Invalid(issues, SourcePath + ".outcome");
        }
        if (safeContext is not null && !SafeContextIsValid(safeContext))
            Invalid(issues, SourcePath + ".safeContext");
        if (worseningTarget is not null &&
            (!Exact(worseningTarget.WoundId) ||
             worseningTarget.CauseKind is not ("deterioration" or "retrauma")))
        {
            Invalid(issues, SourcePath + ".worseningTarget");
        }

        if (issues.Count != 0 || adapterKind is null ||
            acceptedEventOrdinal is null || opportunityRef is null ||
            owner is null || domain is null || profileKey is null ||
            source is null || outcome is null || safeContext is null)
        {
            return false;
        }

        correlation = new SourceCorrelation(
            adapterKind,
            acceptedEventOrdinal.Value,
            opportunityRef,
            owner,
            domain,
            profileKey,
            source,
            outcome,
            safeContext,
            worseningTarget);
        return true;
    }

    private static WoundOwnerCoordinate? ParseOwner(
        JsonElement root,
        List<ValidationIssue> issues)
    {
        if (!TryReadObject(root, "owner", SourcePath, OwnerFields, issues, out var value))
            return null;
        var path = SourcePath + ".owner";
        var realm = ReadText(value, "realm", path, issues);
        var ownerKind = ReadText(value, "ownerKind", path, issues);
        var ownerId = ReadText(value, "ownerId", path, issues);
        var carrierPath = ReadText(value, "carrierPath", path, issues);
        return new WoundOwnerCoordinate(
            realm ?? string.Empty,
            ownerKind ?? string.Empty,
            ownerId ?? string.Empty,
            carrierPath ?? string.Empty);
    }

    private static MortalWoundOccurrenceSource? ParseSource(
        JsonElement root,
        List<ValidationIssue> issues)
    {
        if (!TryReadObject(root, "source", SourcePath, SourceFields, issues, out var value))
            return null;
        var path = SourcePath + ".source";
        return new MortalWoundOccurrenceSource(
            ReadText(value, "kind", path, issues) ?? string.Empty,
            ReadText(value, "sourceId", path, issues) ?? string.Empty,
            ReadText(value, "state", path, issues) ?? string.Empty);
    }

    private static MortalWoundOccurrenceOutcome? ParseOutcome(
        JsonElement root,
        List<ValidationIssue> issues)
    {
        if (!TryReadObject(root, "outcome", SourcePath, OutcomeFields, issues, out var value))
            return null;
        var path = SourcePath + ".outcome";
        var maximum = ReadInteger(value, "maximumSeverityRank", path, issues);
        return new MortalWoundOccurrenceOutcome(
            ReadText(value, "kind", path, issues) ?? string.Empty,
            maximum ?? 0,
            ReadText(value, "readableCause", path, issues) ?? string.Empty);
    }

    private static WoundOpportunitySafeContext? ParseSafeContext(
        JsonElement root,
        List<ValidationIssue> issues)
    {
        if (!TryReadObject(
                root,
                "safeContext",
                SourcePath,
                SafeContextFields,
                issues,
                out var value))
        {
            return null;
        }

        var path = SourcePath + ".safeContext";
        var target = ReadText(value, "target", path, issues) ?? string.Empty;
        var cause = ReadText(value, "cause", path, issues) ?? string.Empty;
        var locations = new List<string>();
        if (!value.TryGetProperty("allowedLocationKinds", out var array))
        {
            Missing(issues, path + ".allowedLocationKinds");
        }
        else if (array.ValueKind != JsonValueKind.Array ||
                 array.GetArrayLength() is < 1 or > 5)
        {
            Invalid(issues, path + ".allowedLocationKinds");
        }
        else
        {
            var index = 0;
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String ||
                    item.GetString() is not { } location)
                {
                    Invalid(issues, $"{path}.allowedLocationKinds[{index}]");
                }
                else
                {
                    locations.Add(location);
                }
                index++;
            }
        }
        return new WoundOpportunitySafeContext(target, cause, locations);
    }

    private static MortalWoundOccurrenceWorseningTarget? ParseWorseningTarget(
        JsonElement root,
        List<ValidationIssue> issues)
    {
        if (!root.TryGetProperty("worseningTarget", out var value))
            return null;
        const string path = SourcePath + ".worseningTarget";
        if (value.ValueKind != JsonValueKind.Object)
        {
            Invalid(issues, path);
            return null;
        }
        ResourceMaterializationContract.ValidateClosedObject(
            value,
            path,
            WorseningTargetFields,
            issues,
            "mortal_wound_opportunity_adapter_unknown_field");
        return new MortalWoundOccurrenceWorseningTarget(
            ReadText(value, "woundId", path, issues) ?? string.Empty,
            ReadText(value, "causeKind", path, issues) ?? string.Empty);
    }

    private static bool TryReadObject(
        JsonElement parent,
        string propertyName,
        string parentPath,
        IReadOnlySet<string> fields,
        List<ValidationIssue> issues,
        out JsonElement value)
    {
        value = default;
        var path = parentPath + "." + propertyName;
        if (!parent.TryGetProperty(propertyName, out value))
        {
            Missing(issues, path);
            return false;
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            Invalid(issues, path);
            return false;
        }
        ResourceMaterializationContract.ValidateClosedObject(
            value,
            path,
            fields,
            issues,
            "mortal_wound_opportunity_adapter_unknown_field");
        return true;
    }

    private static void ValidateCorrelation(
        SourceCorrelation correlation,
        MortalWoundOccurrence occurrence,
        List<ValidationIssue> issues)
    {
        if (!string.Equals(correlation.AdapterKind, occurrence.AdapterKind, StringComparison.Ordinal) ||
            correlation.AcceptedEventOrdinal != occurrence.AcceptedEventOrdinal ||
            !string.Equals(correlation.OpportunityRef, occurrence.OpportunityRef, StringComparison.Ordinal) ||
            correlation.Owner != occurrence.Owner ||
            !string.Equals(correlation.Domain, occurrence.Domain, StringComparison.Ordinal) ||
            !string.Equals(correlation.ProfileKey, occurrence.ProfileKey, StringComparison.Ordinal) ||
            correlation.Source != occurrence.Source ||
            correlation.Outcome != occurrence.Outcome ||
            !correlation.SafeContext.Equals(occurrence.SafeContext) ||
            !WorseningTargetsEqual(
                correlation.WorseningTarget,
                occurrence.WorseningTarget))
        {
            Add(
                issues,
                SourcePath,
                "mortal_wound_opportunity_adapter_correlation_mismatch",
                "an exact public projection of the signed occurrence",
                "one or more correlation fields differ");
        }
    }

    // Read-only completion inspection reuses the SAME signed-prefix/remaining-partition
    // checks as admission. No submitted decision or manufactured replay receipt participates.
    internal static bool TryReadPublishedReceiptPartition(
        FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease,
        PendingTurnSnapshotReadAuthority snapshot, List<ValidationIssue> issues,
        out MortalWoundOpportunityReceiptState? currentReceipts)
    {
        fs.EnsureCanonicalWriteLeaseActive(lease);
        currentReceipts = null;
        if (!TryParseOccurrenceState(Encoding.UTF8.GetBytes(
                MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot, MortalWoundOccurrenceState.StatePath) ??
                "{\"schemaVersion\":1,\"occurrences\":[]}"), issues, out var signedOccurrences) ||
            !TryParseReceiptState(Encoding.UTF8.GetBytes(
                MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot, MortalWoundOpportunityReceiptState.StatePath) ??
                EmptyReceiptJson), issues, out var signedReceipts) ||
            !TryParseHistoryState(Encoding.UTF8.GetBytes(
                MortalQteWoundOpportunityProjection.ReadObservedRoot(snapshot, WoundHistoryState.HistoryPath) ??
                EmptyHistoryJson), issues, out var signedHistory))
            return false;
        issues.AddRange(MortalWoundOpportunityReceiptState.ValidateConsumedOccurrenceAgreement(signedOccurrences!, signedReceipts!));
        issues.AddRange(MortalWoundOpportunityReceiptState.ValidateHistoryAgreement(signedReceipts!, signedHistory!));
        return issues.Count == 0 && TryReadCurrentPartition(fs, lease, snapshot, signedOccurrences!, signedReceipts!, signedHistory!,
            issues, out currentReceipts, out _);
    }

    /// <summary>
    /// Reads the live pending partition and verifies its signed receipt and history prefixes.
    /// </summary>
    /// <param name="fs">
    /// The file system containing the current occurrence, receipt and history state.
    /// </param>
    /// <param name="lease">
    /// The caller's existing active lease, retained explicitly even when ambient execution context did not flow.
    /// Its owning source operation keeps the original fresh completion and effect-fence responsibility.
    /// </param>
    /// <param name="snapshot">
    /// The signed snapshot whose occurrences may have been consumed by appended receipts.
    /// </param>
    /// <param name="signedOccurrences">
    /// The occurrences retained by <paramref name="snapshot"/>.
    /// </param>
    /// <param name="signedReceipts">
    /// The immutable receipt prefix retained by <paramref name="snapshot"/>.
    /// </param>
    /// <param name="signedHistory">
    /// The complete history prefix retained by <paramref name="snapshot"/>.
    /// </param>
    /// <param name="issues">
    /// The collection receiving parse and partition conflicts.
    /// </param>
    /// <param name="currentReceipts">
    /// The parsed live receipts, or <see langword="null"/> when parsing fails.
    /// </param>
    /// <param name="currentHistory">
    /// The parsed live history, or <see langword="null"/> when parsing fails.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the live state preserves the signed prefixes and exact remaining partition;
    /// otherwise, <see langword="false"/>.
    /// </returns>
    private static bool TryReadCurrentPartition(
        FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease,
        PendingTurnSnapshotReadAuthority snapshot,
        MortalWoundOccurrenceState signedOccurrences,
        MortalWoundOpportunityReceiptState signedReceipts,
        WoundHistoryState signedHistory,
        List<ValidationIssue> issues,
        out MortalWoundOpportunityReceiptState? currentReceipts,
        out WoundHistoryState? currentHistory,
        MortalQteDecisionPublication.JointHistorySuffixProof? jointHistorySuffix = null)
    {
        currentReceipts = null;
        currentHistory = null;
        var currentOccurrenceParse = MortalWoundOccurrenceState.Parse(
            fs.ReadFileSync(lease, MortalWoundOccurrenceState.StatePath),
            MortalWoundOccurrenceState.StatePath);
        var currentReceiptParse = MortalWoundOpportunityReceiptState.Parse(
            ReadCurrentOptional(MortalWoundOpportunityReceiptState.StatePath, EmptyReceiptJson),
            MortalWoundOpportunityReceiptState.StatePath);
        string? currentHistoryText;
        using (jointHistorySuffix is null || fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointReceiptPartition.ReadCurrentHistory"))
            currentHistoryText = fs.ReadFileSync(lease, WoundHistoryState.HistoryPath);
        var reusedHistory = jointHistorySuffix is not null && currentHistoryText is not null &&
            fs.CanReuseCurrentSourceData && !fs.HasOperationTimingObserver
            ? jointHistorySuffix.TryReuseCurrentHistory(snapshot, currentHistoryText) : null;
        WoundHistoryParseResult currentHistoryParse;
        if (reusedHistory is not null)
        {
            using var timing = fs.MeasureOperation("JointReceiptPartition.ReuseCurrentHistoryParse");
            currentHistoryParse = reusedHistory;
        }
        else
        {
            using var timing = jointHistorySuffix is null || fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointReceiptPartition.ParseCurrentHistory");
            currentHistoryParse = WoundHistoryState.Parse(
                currentHistoryText is null && snapshot.AbsentLogicalPaths.Contains(WoundHistoryState.HistoryPath, StringComparer.Ordinal)
                    ? EmptyHistoryJson : currentHistoryText,
                WoundHistoryState.HistoryPath);
        }
        string? ReadCurrentOptional(string path, string empty)
        {
            var current = fs.ReadFileSync(lease, path);
            return current is null && snapshot.AbsentLogicalPaths.Contains(path, StringComparer.Ordinal)
                ? empty : current;
        }
        if (!currentOccurrenceParse.IsValid || currentOccurrenceParse.State is null)
            issues.AddRange(currentOccurrenceParse.Issues);
        if (!currentReceiptParse.IsValid || currentReceiptParse.State is null)
            issues.AddRange(currentReceiptParse.Issues);
        if (!currentHistoryParse.IsValid || currentHistoryParse.State is null)
            issues.AddRange(currentHistoryParse.Issues);
        if (issues.Count != 0)
            return false;

        var currentOccurrences = currentOccurrenceParse.State!;
        currentReceipts = currentReceiptParse.State!;
        currentHistory = currentHistoryParse.State!;
        issues.AddRange(
            MortalWoundOpportunityReceiptState.ValidateConsumedOccurrenceAgreement(
                currentOccurrences,
                currentReceipts));
        issues.AddRange(
            MortalWoundOpportunityReceiptState.ValidateHistoryAgreement(
                currentReceipts,
                currentHistory));
        if (issues.Count != 0)
            return false;

        if (currentReceipts.Receipts.Count < signedReceipts.Receipts.Count ||
            !signedReceipts.Receipts.SequenceEqual(
                currentReceipts.Receipts.Take(signedReceipts.Receipts.Count)))
        {
            CurrentStateConflict(issues, "the signed receipt prefix was replaced");
            return false;
        }

        using (jointHistorySuffix is null || fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointReceiptPartition.CompareHistoryPrefix"))
        {
            if (currentHistory.Transitions.Count < signedHistory.Transitions.Count ||
                !signedHistory.Transitions.Zip(
                        currentHistory.Transitions, HistoryTransitionsEqual)
                    .All(static equal => equal))
            {
                CurrentStateConflict(issues, "the signed wound-history prefix was replaced");
                return false;
            }
        }

        var appended = currentReceipts.Receipts
            .Skip(signedReceipts.Receipts.Count)
            .ToArray();
        if (appended.Length > signedOccurrences.Occurrences.Count ||
            appended.Any(receipt =>
                receipt.SessionId != snapshot.SessionId ||
                receipt.RequestId != snapshot.RequestId ||
                receipt.SnapshotToken != snapshot.SnapshotToken ||
                receipt.Turn != snapshot.TurnNumber ||
                signedOccurrences.Occurrences.Count(occurrence =>
                    ReceiptRetainsOccurrence(receipt, occurrence)) != 1))
        {
            CurrentStateConflict(
                issues,
                "an appended receipt is not retained from this signed decision snapshot");
            return false;
        }

        var appendedHistory = currentHistory.Transitions
            .Skip(signedHistory.Transitions.Count)
            .ToArray();
        if (jointHistorySuffix is not null)
        {
            if (appendedHistory.Length != 2 || appendedHistory.Count(jointHistorySuffix.Matches) != 1 ||
                !jointHistorySuffix.Matches(appendedHistory[1]) || appendedHistory[0].Ordinal != signedHistory.NextOrdinal ||
                appendedHistory[1].Ordinal != signedHistory.NextOrdinal + 1)
            {
                CurrentStateConflict(issues, "joint history is not one exact CREATE followed by its privately proved TREAT");
                return false;
            }
            appendedHistory = appendedHistory.Where(row => !jointHistorySuffix.Matches(row)).ToArray();
        }
        var appendedMaterializations = appended
            .Where(static receipt => receipt.Decision == "materialize")
            .ToArray();
        if (appendedHistory.Length != appendedMaterializations.Length ||
            appendedMaterializations.Any(receipt =>
                appendedHistory.Count(transition =>
                    HistoryTransitionMatchesReceipt(transition, receipt)) != 1) ||
            appendedHistory.Any(transition =>
                appendedMaterializations.Count(receipt =>
                    HistoryTransitionMatchesReceipt(transition, receipt)) != 1))
        {
            CurrentStateConflict(
                issues,
                "live wound-history additions are not the exact materialized appended-receipt transitions");
            return false;
        }

        var consumedIds = appended
            .Select(value => value.OpportunityId)
            .ToHashSet(StringComparer.Ordinal);
        var expectedRemaining = signedOccurrences.Occurrences
            .Where(value => !consumedIds.Contains(value.OccurrenceId))
            .ToArray();
        if (currentOccurrences.Occurrences.Count != expectedRemaining.Length ||
            !currentOccurrences.Occurrences.Select(value =>
                    (value.OccurrenceId, value.OccurrenceFingerprint))
                .SequenceEqual(expectedRemaining.Select(value =>
                    (value.OccurrenceId, value.OccurrenceFingerprint))))
        {
            CurrentStateConflict(
                issues,
                "the live pending partition is not the signed rows minus appended receipts");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Compares every transition coordinate and the complete canonical result by value.
    /// </summary>
    /// <param name="first">
    /// The transition from the signed history prefix.
    /// </param>
    /// <param name="second">
    /// The corresponding transition parsed from live history.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when all coordinates and result fields agree;
    /// otherwise, <see langword="false"/>.
    /// </returns>
    private static bool HistoryTransitionsEqual(
        WoundHistoryTransition first,
        WoundHistoryTransition second)
    {
        if ((first with { TransitionResult = null }) !=
            (second with { TransitionResult = null }))
        {
            return false;
        }

        return first.TransitionResult is null
            ? second.TransitionResult is null
            : second.TransitionResult is not null && string.Equals(
                WoundAcceptedTurnFingerprintWriter.CanonicalJson(
                    first.TransitionResult.ToCanonicalJson()),
                WoundAcceptedTurnFingerprintWriter.CanonicalJson(
                    second.TransitionResult.ToCanonicalJson()),
                StringComparison.Ordinal);
    }

    private static bool HistoryTransitionMatchesReceipt(
        WoundHistoryTransition transition,
        MortalWoundOpportunityReceipt receipt) =>
        transition.Kind is "create" or "worsen" &&
        string.Equals(
            transition.TransitionId,
            receipt.TransitionId,
            StringComparison.Ordinal) &&
        string.Equals(transition.WoundId, receipt.WoundId, StringComparison.Ordinal) &&
        transition.Turn == receipt.Turn &&
        string.Equals(transition.EventRef, receipt.EventRef, StringComparison.Ordinal) &&
        string.Equals(
            transition.OperationKey,
            receipt.OperationKey,
            StringComparison.Ordinal) &&
        string.Equals(
            transition.SourceFingerprint,
            receipt.OpportunityAuthorityFingerprint,
            StringComparison.Ordinal) &&
        !transition.Terminal;

    private static bool ReceiptRetainsOccurrence(
        MortalWoundOpportunityReceipt receipt,
        MortalWoundOccurrence occurrence)
    {
        if (occurrence.AcceptedEventOrdinal < 0 ||
            occurrence.AcceptedEventOrdinal >= occurrence.AcceptedEvents.Count)
        {
            return false;
        }
        var selected = occurrence.AcceptedEvents[occurrence.AcceptedEventOrdinal];
        return receipt.OpportunityId == occurrence.OccurrenceId &&
               receipt.EventRef == selected.EventRef &&
               receipt.EventSemanticFingerprint == selected.SemanticFingerprint &&
               receipt.SourceSessionId == occurrence.SourceSessionId &&
               receipt.SourceRequestId == occurrence.SourceRequestId &&
               receipt.SourceSnapshotToken == occurrence.SourceSnapshotToken &&
               receipt.SourceTurn == occurrence.SourceTurn &&
               receipt.ProducerOperationKey == occurrence.ProducerOperationKey &&
               receipt.ProducerCandidateOrdinal == occurrence.ProducerCandidateOrdinal &&
               receipt.ProducerCandidateCount == occurrence.ProducerCandidateCount &&
               receipt.SourceResultFingerprint == occurrence.SourceResultFingerprint &&
               receipt.CandidateFingerprint == occurrence.CandidateFingerprint &&
               receipt.OccurrenceFingerprint == occurrence.OccurrenceFingerprint &&
               receipt.ConsumedEventSelection.AcceptedEventOrdinal ==
                   occurrence.AcceptedEventOrdinal &&
               receipt.ConsumedEventSelection.Evidence ==
                   new WoundOpportunityEventEvidence(
                       occurrence.AdapterKind,
                       selected.Kind,
                       selected.AuthorityId,
                       occurrence.Outcome.Kind,
                       occurrence.Outcome.MaximumSeverityRank,
                       occurrence.Outcome.ReadableCause);
    }

    private static bool TryResolveSignedWorseningTarget(
        PendingTurnSnapshotReadAuthority snapshot,
        MortalWoundOccurrence occurrence,
        List<ValidationIssue> issues,
        out WoundOpportunityWorseningTargetEvidence? evidence)
    {
        evidence = null;
        var target = occurrence.WorseningTarget!;

        try
        {
            var carriers = new WoundCarrierCatalogInput(
                null,
                null,
                null,
                null,
                null);
            foreach (var path in WoundCarrierPaths)
            {
                if (!TryParseSignedCarrierRoot(
                        snapshot.ReadRequiredBytes(path),
                        path,
                        issues,
                        out var carrierRoot))
                {
                    return false;
                }
                carriers = WoundCarrierCollectionAuthority.WithRoot(
                    carriers,
                    path,
                    carrierRoot!);
            }
            var catalog = WoundCarrierCatalog.Build(carriers);
            issues.AddRange(catalog.Issues);
            if (issues.Count != 0 ||
                catalog.CountExactOccurrences(target.WoundId) != 1 ||
                !catalog.TryResolveOne(target.WoundId, out var resolved) ||
                !string.Equals(
                    resolved.FilePath,
                    occurrence.Owner.CarrierPath,
                    StringComparison.Ordinal) ||
                resolved.Coordinate.Realm != occurrence.Owner.Realm ||
                resolved.Coordinate.OwnerKind != occurrence.Owner.OwnerKind ||
                resolved.Coordinate.OwnerId != occurrence.Owner.OwnerId ||
                resolved.Coordinate.CarrierPath != occurrence.Owner.CarrierPath)
            {
                Add(
                    issues,
                    SourcePath + ".worseningTarget",
                    "mortal_wound_opportunity_adapter_worsening_target_unresolved",
                    "one exact active wound in the signed owner carrier before-image",
                    target.WoundId);
                return false;
            }

            evidence = new WoundOpportunityWorseningTargetEvidence(
                resolved.Wound,
                target.CauseKind);
            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
                JsonException or NullReferenceException)
        {
            Add(
                issues,
                SourcePath + ".worseningTarget",
                "mortal_wound_opportunity_adapter_worsening_target_unresolved",
                "one exact active wound in the signed owner carrier before-image",
                exception.GetType().Name);
            return false;
        }
    }

    private static bool TryParseOccurrenceState(
        byte[] bytes,
        List<ValidationIssue> issues,
        out MortalWoundOccurrenceState? state)
    {
        state = null;
        if (!TryDecode(bytes, MortalWoundOccurrenceState.StatePath, issues, out var json))
            return false;
        var parsed = MortalWoundOccurrenceState.Parse(
            json,
            MortalWoundOccurrenceState.StatePath);
        if (!parsed.IsValid || parsed.State is null)
        {
            issues.AddRange(parsed.Issues);
            return false;
        }
        state = parsed.State;
        return true;
    }

    private static bool TryParseReceiptState(
        byte[] bytes,
        List<ValidationIssue> issues,
        out MortalWoundOpportunityReceiptState? state)
    {
        state = null;
        if (!TryDecode(
                bytes,
                MortalWoundOpportunityReceiptState.StatePath,
                issues,
                out var json))
        {
            return false;
        }
        var parsed = MortalWoundOpportunityReceiptState.Parse(
            json,
            MortalWoundOpportunityReceiptState.StatePath);
        if (!parsed.IsValid || parsed.State is null)
        {
            issues.AddRange(parsed.Issues);
            return false;
        }
        state = parsed.State;
        return true;
    }

    private static bool TryParseHistoryState(
        byte[] bytes,
        List<ValidationIssue> issues,
        out WoundHistoryState? state)
    {
        state = null;
        if (!TryDecode(bytes, WoundHistoryState.HistoryPath, issues, out var json))
            return false;
        var parsed = WoundHistoryState.Parse(json, WoundHistoryState.HistoryPath);
        if (!parsed.IsValid || parsed.State is null)
        {
            issues.AddRange(parsed.Issues);
            return false;
        }
        state = parsed.State;
        return true;
    }

    private static bool TryReadFreshDecision(
        WoundResponseInputCompositionResult fresh,
        out string? decision,
        out WoundOpportunityDecisionReceipt? receipt,
        out string? woundId,
        out string? transitionId)
    {
        decision = null;
        receipt = null;
        woundId = null;
        transitionId = null;
        if (fresh.CommandRoot?["commands"] is not JsonArray { Count: 1 } commands ||
            commands[0]?["decision"] is not JsonObject decisionRoot ||
            decisionRoot["decision"] is not JsonValue decisionValue ||
            !decisionValue.TryGetValue<string>(out decision) ||
            fresh.DecisionReceipts.Count != 1)
        {
            return false;
        }
        if (string.Equals(decision, "materialize", StringComparison.Ordinal))
        {
            if (fresh.Transitions.Count != 1)
                return false;
            var transition = fresh.Transitions[0];
            woundId = transition.LocalWoundRef;
            transitionId = transition.LocalTransitionRef;
        }
        else if (!string.Equals(decision, "none", StringComparison.Ordinal) ||
                 fresh.Transitions.Count != 0)
        {
            return false;
        }
        receipt = fresh.DecisionReceipts[0] with { };
        return true;
    }

    private static bool TryParseSignedCarrierRoot(
        byte[] bytes,
        string path,
        List<ValidationIssue> issues,
        out JsonObject? root)
    {
        root = null;
        if (!TryDecode(bytes, path, issues, out var json))
            return false;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                Add(
                    issues,
                    path,
                    "mortal_wound_opportunity_adapter_carrier_invalid",
                    "one signed canonical wound carrier object",
                    document.RootElement.ValueKind.ToString());
                return false;
            }
            ResourceMaterializationContract.FindDuplicateProperties(
                document.RootElement,
                path,
                issues,
                "mortal_wound_opportunity_adapter_carrier_duplicate_property");
            if (issues.Count != 0)
                return false;
            root = JsonNode.Parse(document.RootElement.GetRawText()) as JsonObject;
            if (root is null)
            {
                Add(
                    issues,
                    path,
                    "mortal_wound_opportunity_adapter_carrier_invalid",
                    "one signed canonical wound carrier object",
                    "unmaterializable root");
                return false;
            }
            return true;
        }
        catch (JsonException)
        {
            Add(
                issues,
                path,
                "mortal_wound_opportunity_adapter_carrier_invalid",
                "one signed canonical wound carrier object",
                "malformed JSON");
            return false;
        }
    }

    private static bool TryDecode(
        byte[] bytes,
        string path,
        List<ValidationIssue> issues,
        out string json)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new StreamReader(
                stream,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                detectEncodingFromByteOrderMarks: true);
            json = reader.ReadToEnd();
            return true;
        }
        catch (DecoderFallbackException)
        {
            json = string.Empty;
            Add(
                issues,
                path,
                "mortal_wound_opportunity_adapter_snapshot_json_invalid",
                "strict UTF-8 JSON",
                "invalid UTF-8");
            return false;
        }
    }

    private static WoundGuaranteedTriggerEvidence? ProjectGuarantee(
        WoundGuaranteedTriggerAuthority? value) => value is null
        ? null
        : new WoundGuaranteedTriggerEvidence(
            value.TriggerId,
            value.SourceKind,
            value.SourceId,
            value.SourceState,
            value.Realm,
            value.Domain,
            value.Owner with { },
            value.RequiredSeverityRank,
            value.MaterializedAtTurn,
            value.SourceContractFingerprint);

    private static string? ReadText(
        JsonElement parent,
        string propertyName,
        string parentPath,
        List<ValidationIssue> issues)
    {
        var path = parentPath + "." + propertyName;
        if (!parent.TryGetProperty(propertyName, out var value))
        {
            Missing(issues, path);
            return null;
        }
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text)
        {
            Invalid(issues, path);
            return null;
        }
        return text;
    }

    private static int? ReadInteger(
        JsonElement parent,
        string propertyName,
        string parentPath,
        List<ValidationIssue> issues)
    {
        var path = parentPath + "." + propertyName;
        if (!parent.TryGetProperty(propertyName, out var value))
        {
            Missing(issues, path);
            return null;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var result))
        {
            Invalid(issues, path);
            return null;
        }
        return result;
    }

    private static bool MortalOwnerIsValid(WoundOwnerCoordinate owner) => owner switch
    {
        {
            Realm: "mortal_world",
            OwnerKind: "player",
            OwnerId: "player_current",
            CarrierPath: WoundCarrierCatalog.PlayerPath
        } => true,
        {
            Realm: "mortal_world",
            OwnerKind: "npc",
            CarrierPath: WoundCarrierCatalog.NpcPath
        } => Exact(owner.OwnerId),
        {
            Realm: "mortal_world",
            OwnerKind: "combatant" or "combatant_member",
            CarrierPath: WoundCarrierCatalog.EnemiesPath or WoundCarrierCatalog.AlliesPath
        } => Exact(owner.OwnerId),
        _ => false
    };

    private static bool SafeContextIsValid(WoundOpportunitySafeContext value) =>
        Readable(value.Target) &&
        Readable(value.Cause) &&
        value.AllowedLocationKinds.Count is >= 1 and <= 5 &&
        value.AllowedLocationKinds.All(LocationKinds.Contains) &&
        value.AllowedLocationKinds.Distinct(StringComparer.Ordinal).Count() ==
        value.AllowedLocationKinds.Count;

    private static bool WorseningTargetsEqual(
        MortalWoundOccurrenceWorseningTarget? left,
        MortalWoundOccurrenceWorseningTarget? right) =>
        left is null
            ? right is null
            : right is not null &&
              left.WoundId == right.WoundId &&
              left.CauseKind == right.CauseKind;

    private static bool Exact(string? value) =>
        ResourceMaterializationContract.IsExactIdentifier(value);

    private static bool PublicRefIsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 256 &&
        value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static bool Readable(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumReadableLength &&
        string.Equals(value, value.Trim(), StringComparison.Ordinal) &&
        !value.Any(char.IsControl);

    private static WoundResponseInputCompositionResult Failure(
        IEnumerable<ValidationIssue> issues)
    {
        var values = issues.ToArray();
        if (values.Length == 0)
        {
            values = new[]
            {
                new ValidationIssue(
                    SourcePath,
                    IssueSeverity.Error,
                    "Mortal wound opportunity composition failed closed.",
                    "mortal_wound_opportunity_adapter_failed")
            };
        }
        return new WoundResponseInputCompositionResult(
            null,
            Array.Empty<WoundOpportunityAuthority>(),
            Array.Empty<WoundAcceptedTransitionDraft>(),
            Array.Empty<WoundPlayerNotification>(),
            Array.Empty<WoundOpportunityDecisionReceipt>(),
            values);
    }

    private static void Missing(List<ValidationIssue> issues, string path) =>
        Add(
            issues,
            path,
            "mortal_wound_opportunity_adapter_missing_field",
            "one required public correlation field",
            "missing");

    private static void Invalid(List<ValidationIssue> issues, string path) =>
        Add(
            issues,
            path,
            "mortal_wound_opportunity_adapter_invalid_field",
            "one valid public correlation value",
            "malformed or out of range");

    private static void CurrentStateConflict(
        List<ValidationIssue> issues,
        string actual) =>
        Add(
            issues,
            MortalWoundOpportunityReceiptState.StatePath,
            "mortal_wound_opportunity_adapter_current_state_conflict",
            "the signed append-only receipt prefix and its exact pending partition",
            actual);

    private static void Add(
        ICollection<ValidationIssue> issues,
        string path,
        string code,
        string expected,
        string actual) =>
        issues.Add(new ValidationIssue(
            path,
            IssueSeverity.Error,
            $"Mortal wound opportunity source is invalid: {actual}.",
            code,
            expected: expected,
            actual: actual,
            repairHint:
            "Repeat only the public source correlation from the current signed wound occurrence; never supply authority, state after-images, or inferred targets."));

    private static IReadOnlySet<string> Set(params string[] values) =>
        new HashSet<string>(values, StringComparer.Ordinal);

    private sealed record SourceCorrelation(
        string AdapterKind,
        int AcceptedEventOrdinal,
        string OpportunityRef,
        WoundOwnerCoordinate Owner,
        string Domain,
        string ProfileKey,
        MortalWoundOccurrenceSource Source,
        MortalWoundOccurrenceOutcome Outcome,
        WoundOpportunitySafeContext SafeContext,
        MortalWoundOccurrenceWorseningTarget? WorseningTarget);
}
