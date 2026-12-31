using TaskbarLyrics.Core.Models;
using Windows.Media;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

public sealed partial class SmtcMusicSessionProvider
{
    internal static string NormalizeMediaTitle(string? rawTitle)
    {
        var trimmed = rawTitle?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? "Unknown Title" : trimmed;
    }

    internal static string NormalizeMediaArtist(string? rawArtist)
    {
        var trimmed = rawArtist?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? "Unknown Artist" : trimmed;
    }

    internal static string? ExtractNeteaseSongId(IEnumerable<string>? genres)
    {
        const string prefix = "NCM-";
        var tagged = genres?.FirstOrDefault(value => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (tagged is null) return null;
        var id = tagged.AsSpan(prefix.Length).Trim();
        return id.IsEmpty ? null : id.ToString();
    }

    internal static PlaybackOrder? GetPlaybackOrder(MediaPlaybackAutoRepeatMode? repeat, bool shuffle) =>
        shuffle ? PlaybackOrder.Shuffle : repeat switch
        {
            MediaPlaybackAutoRepeatMode.None => PlaybackOrder.Sequential,
            MediaPlaybackAutoRepeatMode.Track => PlaybackOrder.RepeatTrack,
            MediaPlaybackAutoRepeatMode.List => PlaybackOrder.RepeatList,
            _ => null
        };

    internal async Task<GlobalSystemMediaTransportControlsSession?> FindExtensionSessionAsync(
        PlayerExtensionContext context, CancellationToken cancellationToken)
    {
        var session = _activeSessionCache.Current;
        if (session is null || !IsCurrentExtensionSession(context, session)) return null;

        var manager = await GetManagerAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return manager is not null && IsCurrentExtensionSession(context, session) &&
            manager.GetSessions().Any(candidate => ReferenceEquals(candidate, session)) ? session : null;
    }

    internal async Task<bool> IsCurrentKugouTrackAsync(PlayerExtensionContext context, CancellationToken cancellationToken)
    {
        if (context is not { Track.SourceApp: "Kugou", NativeTrackId: { } mixSongId }) return false;
        var session = await FindExtensionSessionAsync(context, cancellationToken);
        if (session is null) return false;
        var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (media is null) return false;

        var title = media.Title?.Trim() ?? "";
        var artist = media.Artist?.Trim() ?? "";
        var isPlaying = session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var timeline = SmtcSessionReadBoundary.ReadTimeline(session.GetTimelineProperties, canSupplement: true);
        var duration = timeline is not null && timeline.EndTime > timeline.StartTime &&
            timeline.EndTime.TotalSeconds <= KugouTimelineSample.MaximumDurationSeconds ? timeline.EndTime : TimeSpan.Zero;
        var (sample, _) = await ReadKugouTimelineAsync(title, artist, duration, isPlaying, cancellationToken);
        if (sample?.MixSongId != mixSongId || !IsCurrentExtensionSession(context, session)) return false;

        var confirmed = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        return confirmed is not null && string.Equals(title, confirmed.Title?.Trim() ?? "", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(artist, confirmed.Artist?.Trim() ?? "", StringComparison.OrdinalIgnoreCase) && IsCurrentExtensionSession(context, session);
    }

    internal bool IsCurrentExtensionSession(PlayerExtensionContext context, GlobalSystemMediaTransportControlsSession session) =>
        context.SessionRevision == _activeSessionCache.Revision &&
        ReferenceEquals(session, _activeSessionCache.Current) &&
        string.Equals(context.SessionSourceId, session.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase);
}
