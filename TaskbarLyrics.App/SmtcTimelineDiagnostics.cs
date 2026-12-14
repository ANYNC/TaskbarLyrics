namespace TaskbarLyrics.App;

public enum TimelineSourceKind
{
    None,
    NativeSmtc,
    KugouMemory,
    KugouLocalFile
}

public readonly record struct LyricOffsetDiagnostics(
    int PlayerOffsetMilliseconds,
    int TrackOffsetMilliseconds,
    int EffectiveOffsetMilliseconds);

internal sealed record PlayerModuleDiagnostics(
    string ModuleName,
    string Status,
    string? Fingerprint,
    bool? HasLyricHashLayout = null,
    string? IdSlot = null);

public sealed record SmtcTimelineDiagnostics(
    DateTimeOffset CapturedAtUtc,
    string SourceAppUserModelId,
    string NormalizedSource,
    string ResolvedSource,
    bool IsPlaying,
    TimeSpan RawPosition,
    DateTimeOffset LastUpdatedTimeUtc,
    TimeSpan LastUpdateAge,
    TimeSpan ExtrapolatedPosition,
    TimeSpan SelectedPosition,
    string StrategyName,
    string Title,
    string Artist,
    bool IsFallbackSnapshot)
{
    public TimelineSourceKind TimelineSource { get; init; }
    public bool SmtcTimelineMissing { get; init; }
}
