namespace TaskbarLyrics.Core.Models;

public sealed record PlaybackSnapshot(
    bool IsPlaying,
    TimeSpan Position,
    TrackInfo? Track,
    byte[]? CoverImageBytes = null,
    TimeSpan? RawPosition = null,
    TimeSpan? ExtrapolatedPosition = null,
    bool IsCoverLoading = false,
    string SourceAppUserModelId = "",
    bool CanSeek = false)
{
    public long SessionRevision { get; init; }
    public uint? NativeTrackId { get; init; }
    public PlaybackOrder? Order { get; init; }
    public bool CanChangeOrder { get; init; }
    public bool CanChangeShuffle { get; init; }
}

public enum PlaybackOrder { Sequential, RepeatTrack, RepeatList, Shuffle }
