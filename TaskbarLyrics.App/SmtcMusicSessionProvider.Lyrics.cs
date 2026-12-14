using System.Globalization;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

public sealed partial class SmtcMusicSessionProvider
{
    private string? _lastOfficialFailureDetail;

    internal string? LastOfficialFailureDetail => Volatile.Read(ref _lastOfficialFailureDetail);

    internal PlayerModuleDiagnostics? GetModuleDiagnostics(string? resolvedSource) => resolvedSource switch
    {
        "QQMusic" => QqMusicCurrentSongReader.Shared.GetDiagnostics(),
        "Kugou" => _kugouPlayerMemoryTimeline.GetDiagnostics(),
        _ => null
    };

    internal async Task<OfficialTrackIdentity?> ReadOfficialLyricSongIdAsync(TrackInfo track, CancellationToken cancellationToken)
    {
        var session = _activeSessionCache.Current;
        var revision = _activeSessionCache.Revision;
        if (session is null || ResolveSource(session.SourceAppUserModelId) != track.SourceApp)
        {
            Volatile.Write(ref _lastOfficialFailureDetail, "SessionMismatch");
            return null;
        }

        OfficialTrackIdentity? identity = null;
        if (track.SourceApp == "QQMusic")
        {
            var canUseRestoredId = QqMusicCurrentSongReader.CanUseRestoredId(session);
            var nativeId = await Task.Run(() =>
                QqMusicCurrentSongReader.Shared.Read(canUseRestoredId, cancellationToken), cancellationToken);
            if (nativeId is not { } value)
            {
                Volatile.Write(ref _lastOfficialFailureDetail, $"QQMusic.{QqMusicCurrentSongReader.Shared.GetDiagnostics().Status}");
                return null;
            }
            if (unchecked((uint)value) == 0)
            {
                Volatile.Write(ref _lastOfficialFailureDetail, "QQMusic.LowIdZero");
                return null;
            }
            identity = new(unchecked((uint)value).ToString(CultureInfo.InvariantCulture),
                value.ToString(CultureInfo.InvariantCulture), "QQMusic.Memory");
        }
        else if (track.SourceApp == "Kugou")
        {
            var songId = await _kugouPlayerMemoryTimeline.ReadLyricHashAsync(cancellationToken);
            if (songId is null)
            {
                var moduleDiag = _kugouPlayerMemoryTimeline.GetDiagnostics();
                var detail = moduleDiag.HasLyricHashLayout == false
                    ? "Kugou.HashLayoutUnsupported"
                    : $"Kugou.{moduleDiag.Status}";
                Volatile.Write(ref _lastOfficialFailureDetail, detail);
                return null;
            }
            identity = new(songId, null, "Kugou.Memory");
        }

        var media = await session.TryGetMediaPropertiesAsync().AsTask(cancellationToken);
        if (revision != _activeSessionCache.Revision || !ReferenceEquals(session, _activeSessionCache.Current) ||
            media is null || track.Title != NormalizeMediaTitle(media.Title) ||
            track.Artist != NormalizeMediaArtist(media.Artist) || track.Album != (media.AlbumTitle?.Trim() ?? ""))
        {
            Volatile.Write(ref _lastOfficialFailureDetail, "MediaMetadataMismatch");
            return null;
        }

        if (track.SourceApp != "Netease")
        {
            Volatile.Write(ref _lastOfficialFailureDetail, null);
            return identity;
        }

        var currentId = ExtractNeteaseSongId(media.Genres);
        if (currentId == track.SongId && ulong.TryParse(currentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0)
        {
            Volatile.Write(ref _lastOfficialFailureDetail, null);
            return new(currentId!, currentId, "Netease.SMTC");
        }

        Volatile.Write(ref _lastOfficialFailureDetail, "Netease.SmtcTagUnavailable");
        return null;
    }
}
