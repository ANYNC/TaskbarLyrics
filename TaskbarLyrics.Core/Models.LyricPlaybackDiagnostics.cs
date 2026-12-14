namespace TaskbarLyrics.Core.Models;

public readonly record struct LyricPlaybackDiagnostics(
    string? Source,
    LyricAcquisitionKind Acquisition,
    LyricMatchPath MatchPath,
    OfficialLyricFallbackReason OfficialFallbackReason,
    TimeSpan? CurrentDuration,
    TimeSpan? FirstMatchDuration,
    LyricLookupTrigger Trigger,
    TimeSpan? ResolutionElapsed,
    DateTimeOffset? ResolvedAtUtc,
    int LookupCount,
    int NetworkRetryCount,
    string? RequestId,
    OfficialTrackIdentity? OfficialIdentity,
    LyricContentDiagnostics? Content)
{
    public int? ActiveLineIndex { get; init; }
    public int TotalLines { get; init; }
    public TimeSpan? ActiveLineTimestamp { get; init; }
}

public sealed record LyricContentDiagnostics(
    string CandidateId,
    LyricPayloadFormat Format,
    LyricTimingKind Timing,
    bool HasTranslation,
    string? QueryVariant,
    string? IdentityScore,
    LyricTimingProvenance TimingProvenance = LyricTimingProvenance.Unknown,
    bool IsPureMusic = false);

public enum LyricLookupTrigger
{
    None,
    TrackChanged,
    DurationReported,
    DurationCorrected,
    ManualSelection
}
