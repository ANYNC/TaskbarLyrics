namespace TaskbarLyrics.Core.Models;

public sealed record LyricDiagnosticCustomQuery(
    string Title,
    string? Artist = null,
    string? Album = null);

public sealed record LyricDiagnosticReport(
    DateTimeOffset CapturedAtUtc,
    TrackInfo OriginalTrack,
    TrackInfo? EffectiveTrack,
    bool IsPureMusic,
    string? PreferredProvider,
    IReadOnlyList<LyricDiagnosticSearchVariant> SearchVariants,
    IReadOnlyList<LyricDiagnosticProvider> Providers,
    LyricDiagnosticSelection? Selection,
    string? Error,
    int MinimumAcceptedMatchScore = 80,
    bool UsedCustomQuery = false,
    int ImmediateAcceptanceScore = 95);

public sealed record LyricDiagnosticSearchVariant(
    string Id,
    string Title,
    IReadOnlyList<string> Artists,
    string Album,
    double DurationSeconds,
    IReadOnlyList<string> RelaxationReasons);

public sealed record LyricDiagnosticProvider(
    string ProviderId,
    LyricSourceTerminalState? State,
    string? Detail,
    bool Selected,
    IReadOnlyList<LyricDiagnosticCandidate> Candidates);

public sealed record LyricDiagnosticCandidate(
    string CandidateId,
    string Title,
    IReadOnlyList<string> Artists,
    string Album,
    double DurationSeconds,
    string QueryVariantId,
    IReadOnlyList<string> FetchMetadataKeys,
    bool IsAdmitted,
    bool IsHighConfidence,
    int Score,
    IReadOnlyList<string> RejectionReasons);

public sealed record LyricDiagnosticSelection(
    string ProviderId,
    string CandidateId,
    LyricAcquisitionKind Acquisition,
    LyricPayloadFormat Format,
    LyricTimingKind TimingKind,
    LyricTimingProvenance TimingProvenance,
    int LineCount,
    IReadOnlyDictionary<string, string> Diagnostics);
