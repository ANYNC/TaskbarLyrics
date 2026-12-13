using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace TaskbarLyrics.App;

internal sealed class KugouFavoriteIndex(string profileDirectory)
{
    internal static KugouFavoriteIndex CreateDefault() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8"));

    internal FavoriteStatus Read(uint mixSongId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (mixSongId == 0) return FavoriteStatus.Unknown;

        var settingsPath = Path.Combine(profileDirectory, "KuGou.ini");
        var databasePath = Path.Combine(profileDirectory, "playlistV3.db");
        try
        {
            var account = ReadAccount(settingsPath);
            if (account is null) return FavoriteStatus.Unknown;
            var status = KugouPlaylistDatabase.Read<FavoriteStatus>(databasePath,
                connection => ReadMembership(connection, account.Value, mixSongId), cancellationToken);
            return status is { } known && ReadAccount(settingsPath) == account ? known : FavoriteStatus.Unknown;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or CryptographicException)
        {
            return FavoriteStatus.Unknown;
        }
    }

    private static long? ReadAccount(string settingsPath)
    {
        using var stream = File.Open(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 1024 * 1024) return null;
        using var reader = new StreamReader(stream, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
        var isCollectSection = false;
        long? account = null;
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.AsSpan().Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
                isCollectSection = line.Equals("[Collect]", StringComparison.OrdinalIgnoreCase);
            var separator = line.IndexOf('=');
            if (!isCollectSection || separator < 0 ||
                !line[..separator].Trim().Equals("LastUserId", StringComparison.OrdinalIgnoreCase)) continue;

            if (account.HasValue || !long.TryParse(line[(separator + 1)..].Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out var id) || id <= 0) return null;
            account = id;
        }
        return account;
    }

    private static FavoriteStatus ReadMembership(SqliteConnection connection, long account, uint mixSongId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CloudListID FROM CloudListTable
            WHERE UserID = $account AND CloudListType = 1 AND ServerListType = 1
              AND CloudListName IN ('我喜欢', '我喜歡');
            """;
        command.Parameters.AddWithValue("$account", account);

        long listId;
        using (var reader = command.ExecuteReader())
        {
            if (!reader.Read() || reader.GetValue(0) is not long id || id <= 0 || reader.Read())
                return FavoriteStatus.Unknown;
            listId = id;
        }

        var tableName = "CloudList_" + listId.ToString(CultureInfo.InvariantCulture);
        command.Parameters.Clear();
        command.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name=$table;";
        command.Parameters.AddWithValue("$table", tableName);
        if (command.ExecuteScalar() is null) return FavoriteStatus.Unknown;

        command.Parameters.Clear();
        command.CommandText = $"PRAGMA quick_check('{tableName}');";
        if (!Equals(command.ExecuteScalar(), "ok")) return FavoriteStatus.Unknown;

        command.CommandText = $"SELECT EXISTS(SELECT 1 FROM \"{tableName}\" WHERE MixSongID = $mix);";
        command.Parameters.AddWithValue("$mix", (long)mixSongId);
        return command.ExecuteScalar() is 1L ? FavoriteStatus.Liked : FavoriteStatus.NotLiked;
    }
}
