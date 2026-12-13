using Microsoft.Data.Sqlite;

namespace TaskbarLyrics.App;

internal readonly record struct KugouCatalogTrack(uint MixSongId, TimeSpan Duration);

internal static class KugouTrackCatalog
{
    internal static KugouCatalogTrack? Find(string path, KugouPlaybackFile state, string title, string artist,
        CancellationToken cancellationToken) => KugouPlaylistDatabase.Read<KugouCatalogTrack>(path,
        connection => Find(connection, state, title, artist, cancellationToken), cancellationToken);

    private static KugouCatalogTrack? Find(SqliteConnection connection, KugouPlaybackFile state, string title, string artist,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        var tables = ReadTables(command);
        var candidateIds = FindIds(command, tables, state.Hash, cancellationToken);
        if (candidateIds.Count == 0) return null;

        uint? resolvedId = null;
        var duration = TimeSpan.Zero;
        var conflictingDurations = false;
        foreach (var (table, columns) in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!columns.Contains("SongName") && !columns.Contains("TitleName")) continue;

            var songName = Column(columns, "SongName");
            var titleName = Column(columns, "TitleName");
            command.CommandText = $"""
                SELECT MixSongID, {songName}, {titleName}, {Column(columns, "Singer", "Artist", "MusicFileArtist")},
                    {Column(columns, "MusicFileDuration", "Duration")}
                FROM {Quote(table)}
                WHERE trim({songName}) = $title COLLATE NOCASE OR trim({titleName}) = $caption COLLATE NOCASE
                """;
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$caption", state.Title);
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (rows.GetValue(0) is not long rawId || rawId is <= 0 or > uint.MaxValue ||
                    !candidateIds.Contains((uint)rawId)) continue;

                var captionMatches = rows.GetValue(2) is string caption && KugouPlaybackFile.MatchesTrack(caption.Trim(), title, artist);
                var tagsMatch = rows.GetValue(1) is string song && song.Trim().Equals(title, StringComparison.OrdinalIgnoreCase) &&
                    rows.GetValue(3) is string singer && KugouPlaybackFile.MatchesArtist(singer, artist);
                if (!captionMatches && !tagsMatch) continue;
                if (resolvedId is { } previous && previous != (uint)rawId) return null;
                resolvedId = (uint)rawId;

                if (rows.GetValue(4) is not long milliseconds || milliseconds is <= 0 or
                    > KugouTimelineSample.MaximumDurationSeconds * 1000L) continue;
                var candidate = TimeSpan.FromMilliseconds(milliseconds);
                if (duration == TimeSpan.Zero) duration = candidate;
                else if ((duration - candidate).Duration() > TimeSpan.FromSeconds(2)) conflictingDurations = true;
            }
        }

        return resolvedId is { } id ? new(id, conflictingDurations ? TimeSpan.Zero : duration) : null;
    }

    private static List<(string Name, HashSet<string> Columns)> ReadTables(SqliteCommand command)
    {
        command.CommandText = """
            SELECT name FROM sqlite_schema WHERE type = 'table' AND
                (name IN ('MusicVersionsInfos', 'DownloadItem', 'ShareFileItems', 'RecentlyPlayedItem', 'CompletionSongInfos')
                 OR name GLOB 'PlayQueueAssistItem_*')
            ORDER BY CASE WHEN name GLOB 'PlayQueueAssistItem_*' THEN 0 WHEN name = 'RecentlyPlayedItem' THEN 1 ELSE 2 END, name
            """;
        var names = new List<string>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) names.Add(rows.GetString(0));

        var tables = new List<(string, HashSet<string>)>();
        foreach (var name in names)
        {
            command.CommandText = "SELECT name FROM pragma_table_info($table)";
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$table", name);
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var rows = command.ExecuteReader();
            while (rows.Read()) columns.Add(rows.GetString(0));
            if (columns.Contains("MixSongID")) tables.Add((name, columns));
        }
        return tables;
    }

    private static HashSet<uint> FindIds(SqliteCommand command, List<(string Name, HashSet<string> Columns)> tables,
        string hash, CancellationToken cancellationToken)
    {
        var bytes = Convert.FromHexString(hash);
        var ids = new HashSet<uint>();
        foreach (var (table, columns) in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hashColumns = columns.Where(name => name.Equals("MD5", StringComparison.OrdinalIgnoreCase) ||
                (name.EndsWith("Hash", StringComparison.OrdinalIgnoreCase) && !name.Contains("MV", StringComparison.OrdinalIgnoreCase)))
                .Select(Quote).ToArray();
            if (hashColumns.Length == 0) continue;

            var filter = string.Join(" OR ", hashColumns.Select(column => $"{column} = $hex COLLATE NOCASE OR {column} = $bytes"));
            command.CommandText = $"SELECT DISTINCT MixSongID FROM {Quote(table)} WHERE {filter}";
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$hex", hash);
            command.Parameters.AddWithValue("$bytes", bytes);
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (rows.GetValue(0) is long rawId && rawId is > 0 and <= uint.MaxValue) ids.Add((uint)rawId);
            }
        }
        return ids;
    }

    private static string Column(HashSet<string> columns, params string[] alternatives) =>
        alternatives.FirstOrDefault(columns.Contains) is { } found ? Quote(found) : "NULL";

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
