using System.Collections.Immutable;

namespace BookOfEternityClient.Services;

internal sealed record OrdinaryAuditDomainImage(string Path,
    ImmutableArray<byte>? Original, ImmutableArray<byte>? Candidate);

/// <summary>Detached ordinary living-world evidence only; not a complete audit packet or settlement permission.</summary>
internal sealed record MortalOrdinaryLivingWorldAuditSlice(
    string Generation,
    string SnapshotToken,
    MortalLivingWorldAssessmentContext Context,
    ImmutableArray<byte>? OriginalMap,
    ImmutableArray<byte>? CandidateMap,
    ImmutableArray<byte> OriginalClock,
    ImmutableArray<byte> CandidateClock,
    ImmutableArray<byte>? OriginalHistory,
    ImmutableArray<byte>? CandidateHistory,
    ImmutableArray<byte>? SubmittedLivingWorldReport,
    ImmutableArray<byte>? SubmittedProgressionReport,
    ImmutableArray<OrdinaryAuditDomainImage> DomainImages = default,
    int? OriginalHistoryRecordCount = null, int? CandidateHistoryRecordCount = null);
