using TaskbarLyrics.Core.Models;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

internal sealed class QqMusicFavoriteReader(SmtcMusicSessionProvider? provider) : IFavoriteCapability
{
    private static readonly TimeSpan ConfirmationVerificationAge = TimeSpan.FromSeconds(1);
    private readonly QqMusicPlaylistIndex _index = QqMusicPlaylistIndex.CreateDefault();
    private readonly QqMusicCurrentSongReader _currentSong = new();
    private (long Revision, string Source, long Account, long SongId)? _lastObservation;
    private (long Account, long SongId)? _commandTrack;
    private bool _hasCheckedConfirmation;

    public bool RequiresKnownStatus => true;

    public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status)
    {
        status = FavoriteStatus.Unknown;
        return false;
    }

    public Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
        ReadAsync(context, expected: null, maximumVerificationAge: null, cancellationToken);

    public async Task<FavoriteStatus?> ReadConfirmationAsync(PlayerExtensionContext context, CancellationToken cancellationToken)
    {
        if (_commandTrack is not { } track) return FavoriteStatus.Unknown;
        var status = await ReadAsync(context, track, _hasCheckedConfirmation ? ConfirmationVerificationAge : TimeSpan.Zero, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        _hasCheckedConfirmation = true;
        return status;
    }

    private async Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, (long Account, long SongId)? expected,
        TimeSpan? maximumVerificationAge, CancellationToken cancellationToken)
    {
        if (provider is null || context.Track is not { } track ||
            !string.Equals(track.SourceApp, "QQMusic", StringComparison.OrdinalIgnoreCase)) return FavoriteStatus.Unknown;

        var session = await provider.FindExtensionSessionAsync(context, cancellationToken);
        if (session is null) return FavoriteStatus.Unknown;

        var observation = await ObserveAsync(session, track, maximumVerificationAge, cancellationToken);
        var matches = observation is { } confirmed && (expected is null || expected.Value == (confirmed.Account, confirmed.SongId)) &&
            provider.IsCurrentExtensionSession(context, session);
        cancellationToken.ThrowIfCancellationRequested();
        if (!matches || observation is not { } match)
        {
            _lastObservation = null;
            return FavoriteStatus.Unknown;
        }

        _lastObservation = (context.SessionRevision, context.SessionSourceId, match.Account, match.SongId);
        return match.Status;
    }

    public async Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected, MediaHotkeyBinding? shortcut,
        CancellationToken cancellationToken)
    {
        if (provider is null || context.Track is not { } track || shortcut is not { } binding || expected != FavoriteStatus.Liked ||
            _lastObservation is not { } previous || previous.Revision != context.SessionRevision ||
            !string.Equals(previous.Source, context.SessionSourceId, StringComparison.OrdinalIgnoreCase)) return false;

        var session = await provider.FindExtensionSessionAsync(context, cancellationToken);
        if (session is null) return false;
        var observation = await ObserveAsync(session, track, TimeSpan.Zero, cancellationToken);
        if (observation is not { } current || current.Account != previous.Account || current.SongId != previous.SongId ||
            !provider.IsCurrentExtensionSession(context, session)) return false;

        cancellationToken.ThrowIfCancellationRequested();
        if (current.Status == FavoriteStatus.NotLiked && !PlayerFavoriteShortcutSender.TrySendFavoriteShortcut(binding)) return false;

        _commandTrack = (current.Account, current.SongId);
        _hasCheckedConfirmation = false;
        return true;
    }

    private async Task<QqMusicFavoriteObservation?> ObserveAsync(GlobalSystemMediaTransportControlsSession session,
        TrackInfo track, TimeSpan? maximumVerificationAge, CancellationToken cancellationToken)
    {
        var canUseRestoredId = CanUseRestoredId(session);
        var observation = await Task.Run(() =>
        {
            var id = _currentSong.Read(canUseRestoredId, cancellationToken);
            return _index.ReadForNativeTrack(track, id, maximumVerificationAge, cancellationToken);
        }, cancellationToken);

        if (observation is not { } match ||
            !await MatchesCurrentTrackAsync(session, track, cancellationToken)) return null;

        var canConfirmRestoredId = CanUseRestoredId(session);
        var confirmedId = await Task.Run(() => _currentSong.Read(canConfirmRestoredId, cancellationToken), cancellationToken);
        return confirmedId == match.SongId ? match : null;
    }

    private static bool CanUseRestoredId(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo()?.PlaybackStatus is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened or
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped or
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

    private static async Task<bool> MatchesCurrentTrackAsync(GlobalSystemMediaTransportControlsSession session, TrackInfo track,
        CancellationToken cancellationToken)
    {
        var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (media is null ||
            !string.Equals(track.Title.Trim(), SmtcMusicSessionProvider.NormalizeMediaTitle(media.Title), StringComparison.OrdinalIgnoreCase) ||
            !QqMusicPlaylistIndex.ArtistsMatch(track.Artist, media.Artist) ||
            !string.Equals(track.Album.Trim(), media.AlbumTitle?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) return false;

        var timeline = session.GetTimelineProperties();
        return track.Duration <= TimeSpan.Zero || timeline is null || timeline.EndTime <= timeline.StartTime ||
            Math.Abs((track.Duration - timeline.EndTime).TotalSeconds) <= 2;
    }
}
