using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;

namespace TaskbarLyrics.App;

internal sealed record QueueSong(int Number, string Id, string Title, string Artist, int Seconds)
{
    public string Time => Seconds <= 0 ? "–:–" : $"{Seconds / 60}:{Seconds % 60:00}";
}

internal readonly record struct PlaybackQueue(string Source, QueueSong[] Songs)
{
    public int Find(TrackInfo? track, QueueSong? requested = null)
    {
        if (track is null || track.SourceApp != Source) return -1;
        if (!string.IsNullOrWhiteSpace(track.SongId))
        {
            var byId = Array.FindIndex(Songs, song => song.Id == track.SongId);
            if (byId >= 0) return byId;
        }
        // QQ sometimes reports identical metadata for two catalog entries.
        // Only disambiguate with a verified native row after an explicit play.
        if (Source == "QQMusic" && requested is not null && string.IsNullOrEmpty(track.SongId) &&
            !string.IsNullOrWhiteSpace(track.Artist) && track.Duration.TotalSeconds > 0 &&
            requested.Title.Trim().Equals(track.Title.Trim(), StringComparison.OrdinalIgnoreCase) &&
            QqMusicPlaylistIndex.ArtistsMatch(track.Artist, requested.Artist) &&
            Math.Abs(requested.Seconds - track.Duration.TotalSeconds) <= 3 &&
            Array.IndexOf(Songs, requested) is >= 0 and var requestedIndex) return requestedIndex;
        var byName = -1;
        for (int i = 0; i < Songs.Length; i++)
        {
            var song = Songs[i];
            if (!song.Title.Trim().Equals(track.Title.Trim(), StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.Artist) && !QqMusicPlaylistIndex.ArtistsMatch(track.Artist, song.Artist)))
                continue;
            if (song.Seconds > 0 && track.Duration.TotalSeconds > 0 &&
                Math.Abs(song.Seconds - track.Duration.TotalSeconds) > 3) continue;
            if (byName >= 0) return -1;
            byName = i;
        }
        return byName;
    }
}

// Read the local playing queue only. Do not substitute favorites, history or a
// previous session's saved playlist when the current source is unavailable.
internal sealed class PlaybackQueueReader
{
    private const int Limit = 20000;
    private static readonly string NetEasePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetEase", "CloudMusic", "webdata", "file", "playingList");
    private static readonly string QqPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Tencent", "QQMusic", "qmlist64.db");
    private readonly Lock _gate = new();
    private (string Source, long Size, DateTime Modified, PlaybackQueue Queue)? _cached;

    internal PlaybackQueue? Read(string source, CancellationToken token)
    {
        if (source is not ("QQMusic" or "Netease")) return null;
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(source == "QQMusic" ? QqPath : NetEasePath);
                if (!file.Exists || file.Length is <= 0 or > 33554432) return null;
                var modified = file.LastWriteTimeUtc;
                var size = file.Length;
                if (_cached is { } cache && cache.Source == source && cache.Size == size &&
                    cache.Modified == modified) return cache.Queue;
                PlaybackQueue? queue;
                if (source == "QQMusic")
                    queue = new QqMusicPlaylistIndex(file.FullName).ReadQueue(token);
                else
                {
                    using var stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    queue = FromNetEase(stream, token);
                }
                file.Refresh();
                if (queue is not { } snapshot || !file.Exists || file.LastWriteTimeUtc != modified || file.Length != size)
                    return null;
                _cached = (source, size, modified, snapshot);
                return snapshot;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or
                JsonException or InvalidOperationException or FormatException or OverflowException)
            {
                return null;
            }
        }
    }

    internal static PlaybackQueue? FromNetEase(Stream stream, CancellationToken token)
    {
        using var doc = JsonDocument.Parse(stream);
        if (!doc.RootElement.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array ||
            list.GetArrayLength() > Limit) return null;
        var items = new List<(int Order, QueueSong Song)>(list.GetArrayLength());
        var index = 0;
        foreach (var entry in list.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            var order = index++;
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (entry.TryGetProperty("displayOrder", out var sort) && sort.ValueKind == JsonValueKind.Number &&
                sort.TryGetInt32(out var value)) order = value;
            if (!entry.TryGetProperty("track", out var track) || track.ValueKind != JsonValueKind.Object ||
                !track.TryGetProperty("name", out var title) || title.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(title.GetString())) continue;
            var id = track.TryGetProperty("id", out var rawId) ? rawId.ToString() : "";
            var artist = track.TryGetProperty("artists", out var artists) && artists.ValueKind == JsonValueKind.Array
                ? string.Join(" / ", artists.EnumerateArray().Select(ArtistName).Where(a => !string.IsNullOrWhiteSpace(a))) : "";
            var duration = track.TryGetProperty("duration", out var ms) && ms.ValueKind == JsonValueKind.Number &&
                ms.TryGetInt32(out var d) ? d / 1000 : 0;
            items.Add((order, new(0, id, title.GetString()!, artist, duration)));
        }
        return new("Netease", items.OrderBy(entry => entry.Order)
            .Select((item, i) => item.Song with { Number = i + 1 }).ToArray());
    }

    private static string? ArtistName(JsonElement artist)
    {
        if (artist.ValueKind != JsonValueKind.Object) return null;
        if (artist.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(name.GetString())) return name.GetString();
        if (artist.TryGetProperty("alias", out var alias) && alias.ValueKind == JsonValueKind.Array)
            foreach (var item in alias.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    return item.GetString();
        return null;
    }

    internal static PlaybackQueue? FromQq(SqliteConnection db, CancellationToken token)
    {
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT Cat_textSongs FROM Cat WHERE Cat_nCatID = 985 AND Cat_nType = 0
                AND Cat_strCatName IN ('播放队列','播放隊列','播放佇列','Play Queue') LIMIT 2
            """;
        string ids;
        using (var row = query.ExecuteReader())
        {
            if (!row.Read()) return null;
            ids = row.IsDBNull(0) ? "" : row.GetString(0);
            if (row.Read()) return null;
        }
        var positions = new List<long>();
        foreach (var field in ids.AsSpan().Split(','))
        {
            token.ThrowIfCancellationRequested();
            var id = ids.AsSpan()[field].Trim();
            if (id.IsEmpty) continue;
            if (positions.Count >= Limit || !long.TryParse(id, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var local)) return null;
            positions.Add(local);
        }
        // json_each.key is the original list position, including duplicate entries.
        query.CommandText = """
            SELECT q.key, s.nWebID, s.wcsTitle, s.wcsAuthor, s.nDuration
            FROM json_each($queue) AS q JOIN SongInfo AS s ON s.dwSigID=q.value
            WHERE length(trim(s.wcsTitle))>0 ORDER BY q.key
            """;
        query.Parameters.AddWithValue("$queue", JsonSerializer.Serialize(positions));
        using var rows = query.ExecuteReader();
        var result = new List<QueueSong>(positions.Count);
        while (rows.Read())
        {
            token.ThrowIfCancellationRequested();
            if (result.Count >= Limit) return null;
            result.Add(new(rows.GetInt32(0) + 1, rows.IsDBNull(1) ? "" : rows.GetString(1),
                rows.GetString(2), rows.IsDBNull(3) ? "" : rows.GetString(3),
                rows.IsDBNull(4) ? 0 : rows.GetInt32(4)));
        }
        return new("QQMusic", result.ToArray());
    }
}
