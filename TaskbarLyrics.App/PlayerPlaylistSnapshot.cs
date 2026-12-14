using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace TaskbarLyrics.App;

internal static class PlayerPlaylistSnapshot
{
    internal const int MaximumDatabaseBytes = 32 * 1024 * 1024;
    internal static ReadOnlySpan<byte> SqliteHeader => "SQLite format 3\0"u8;

    internal static T? Read<T>(string path, Func<byte[], CancellationToken, bool> decode,
        Func<SqliteConnection, T?> query, CancellationToken cancellationToken) where T : struct
    {
        cancellationToken.ThrowIfCancellationRequested();
        var modified = File.GetLastWriteTimeUtc(path);
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length is < 512 or > MaximumDatabaseBytes) return null;

        var snapshot = new byte[(int)file.Length];
        try
        {
            file.ReadExactly(snapshot);
            if (file.Length != snapshot.Length || File.GetLastWriteTimeUtc(path) != modified ||
                !decode(snapshot, cancellationToken)) return null;

            return ReadDecoded(snapshot, query);
        }
        finally { CryptographicOperations.ZeroMemory(snapshot); }
    }

    internal static T ReadDecoded<T>(byte[] snapshot, Func<SqliteConnection, T> query)
    {
        var pinned = GCHandle.Alloc(snapshot, GCHandleType.Pinned);
        try
        {
            using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
            connection.Open();
            var handle = connection.Handle!;
            var result = raw.sqlite3_deserialize(handle, "main", pinned.AddrOfPinnedObject(), snapshot.Length, snapshot.Length,
                raw.SQLITE_DESERIALIZE_READONLY);
            SqliteException.ThrowExceptionForRC(result, handle);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;";
            command.ExecuteNonQuery();
            return query(connection);
        }
        finally { pinned.Free(); }
    }
}
