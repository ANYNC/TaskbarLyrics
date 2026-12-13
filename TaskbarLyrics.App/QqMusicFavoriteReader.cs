using System.Globalization;
using TaskbarLyrics.Core.Models;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

internal sealed class QqMusicFavoriteReader(SmtcMusicSessionProvider? provider) : IFavoriteCapability
{
    private readonly QqMusicPlaylistIndex _index = QqMusicPlaylistIndex.CreateDefault();
    private (long Revision, string Source, long Account, long SongId)? _lastObservation;
    private (long Account, long SongId)? _commandTrack;

    public bool RequiresKnownStatus => true;

    public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
    {
        status = FavoriteStatus.Unknown;
        return false;
    }

    public Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
        ReadAsync(context, expected: null, cancellationToken);

    public Task<FavoriteStatus> ReadConfirmationAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
        _commandTrack is { } track ? ReadAsync(context, track, cancellationToken) : Task.FromResult(FavoriteStatus.Unknown);

    private async Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, (long Account, long SongId)? expected,
        CancellationToken cancellationToken)
    {
        if (provider is null || context.Track is not { } track ||
            !string.Equals(track.SourceApp, "QQMusic", StringComparison.OrdinalIgnoreCase)) return FavoriteStatus.Unknown;

        var session = await provider.FindExtensionSessionAsync(context, cancellationToken);
        if (session is null) return FavoriteStatus.Unknown;

        var observation = await Task.Run(() => _index.Read(track, cancellationToken), cancellationToken);
        if (observation is not { } confirmed || (expected is { } identity && identity != (confirmed.Account, confirmed.SongId)) ||
            !await MatchesCurrentTrackAsync(session, track, confirmed.SongId, cancellationToken) ||
            !provider.IsCurrentExtensionSession(context, session))
        {
            _lastObservation = null;
            return FavoriteStatus.Unknown;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _lastObservation = (context.SessionRevision, context.SessionSourceId, confirmed.Account, confirmed.SongId);
        return confirmed.Status;
    }

    public async Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected, MediaHotkeyBinding? shortcut,
        CancellationToken cancellationToken)
    {
        if (provider is null || context.Track is not { } track || shortcut is not { } binding || expected != FavoriteStatus.Liked ||
            _lastObservation is not { } previous || previous.Revision != context.SessionRevision ||
            !string.Equals(previous.Source, context.SessionSourceId, StringComparison.OrdinalIgnoreCase)) return false;

        var session = await provider.FindExtensionSessionAsync(context, cancellationToken);
        if (session is null) return false;
        var observation = await Task.Run(() => _index.Read(track, cancellationToken), cancellationToken);
        if (observation is not { } current || current.Account != previous.Account || current.SongId != previous.SongId ||
            !await MatchesCurrentTrackAsync(session, track, current.SongId, cancellationToken) ||
            !provider.IsCurrentExtensionSession(context, session)) return false;

        cancellationToken.ThrowIfCancellationRequested();
        if (current.Status == FavoriteStatus.NotLiked && !PlayerFavoriteShortcutSender.TrySendFavoriteShortcut(binding)) return false;

        _commandTrack = (current.Account, current.SongId);
        return true;
    }

    private static async Task<bool> MatchesCurrentTrackAsync(GlobalSystemMediaTransportControlsSession session, TrackInfo track,
        long expectedSongId, CancellationToken cancellationToken)
    {
        var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (media is null ||
            !string.Equals(track.Title.Trim(), SmtcMusicSessionProvider.NormalizeMediaTitle(media.Title), StringComparison.OrdinalIgnoreCase) ||
            !QqMusicPlaylistIndex.ArtistsMatch(track.Artist, media.Artist) ||
            !string.Equals(track.Album.Trim(), media.AlbumTitle?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) return false;

        var songId = SmtcMusicSessionProvider.ExtractTaggedSongId(media.Genres, "QQ-");
        if (songId is not null)
            return long.TryParse(songId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id == expectedSongId;

        var timeline = session.GetTimelineProperties();
        return track.Duration <= TimeSpan.Zero || timeline is null || timeline.EndTime <= timeline.StartTime ||
            Math.Abs((track.Duration - timeline.EndTime).TotalSeconds) <= 2;
    }
}
