using System.Globalization;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

public sealed partial class SmtcMusicSessionProvider
{
    internal async Task<string?> ReadOfficialLyricSongIdAsync(TrackInfo track, CancellationToken cancellationToken)
    {
        var session = _activeSessionCache.Current;
        var revision = _activeSessionCache.Revision;
        if (session is null || ResolveSource(session.SourceAppUserModelId) != track.SourceApp)
        {
            return null;
        }

        string? songId = null;
        if (track.SourceApp == "QQMusic")
        {
            var canUseRestoredId = QqMusicCurrentSongReader.CanUseRestoredId(session);
            var nativeId = await Task.Run(() =>
                QqMusicCurrentSongReader.Shared.Read(canUseRestoredId, cancellationToken), cancellationToken);
            if (nativeId is not { } value || unchecked((uint)value) == 0) return null;
            songId = unchecked((uint)value).ToString(CultureInfo.InvariantCulture);
        }
        else if (track.SourceApp == "Kugou")
        {
            songId = await _kugouPlayerMemoryTimeline.ReadLyricHashAsync(cancellationToken);
            if (songId is null) return null;
        }

        var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (revision != _activeSessionCache.Revision || !ReferenceEquals(session, _activeSessionCache.Current) ||
            media is null || track.Title != NormalizeMediaTitle(media.Title) ||
            track.Artist != NormalizeMediaArtist(media.Artist) || track.Album != (media.AlbumTitle?.Trim() ?? ""))
        {
            return null;
        }

        if (track.SourceApp != "Netease") return songId;

        var currentId = ExtractNeteaseSongId(media.Genres);
        return currentId == track.SongId && ulong.TryParse(currentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0
            ? currentId : null;
    }
}
