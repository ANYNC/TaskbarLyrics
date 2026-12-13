using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace TaskbarLyrics.App;

internal static class KugouPlaylistDatabase
{
    private static ReadOnlySpan<byte> SqliteHeader => PlayerPlaylistSnapshot.SqliteHeader;
    private static ReadOnlySpan<byte> FormatHeader => [0, 64, 32, 32];
    private static ReadOnlySpan<byte> FormatKey =>
        [0x1D, 0x61, 0x31, 0x45, 0xB2, 0x47, 0xBF, 0x7F, 0x3D, 0x18, 0x96, 0x72, 0x14, 0x4F, 0xE4, 0xBF];

    internal static T? Read<T>(string path, Func<SqliteConnection, T?> query, CancellationToken cancellationToken) where T : struct =>
        PlayerPlaylistSnapshot.Read(path, TryDecode, query, cancellationToken);

    // KuGou's first page stores part of the SQLite header outside the encrypted payload.
    internal static bool TryDecode(byte[] bytes, CancellationToken cancellationToken)
    {
        var data = bytes.AsSpan();
        if (data.Length < 512) return false;
        if (data.StartsWith(SqliteHeader)) return true;
        if (!data.Slice(20, 4).SequenceEqual(FormatHeader)) return false;

        var pageSize = (int)BinaryPrimitives.ReadUInt16BigEndian(data[16..]);
        if (pageSize == 1) pageSize = 65_536;
        if (pageSize < 512 || (pageSize & (pageSize - 1)) != 0 || data.Length % pageSize != 0) return false;

        Span<byte> storedHeader = stackalloc byte[8];
        data.Slice(16, 8).CopyTo(storedHeader);
        data.Slice(8, 8).CopyTo(data[16..]);
        var decoded = new byte[pageSize];
        using var aes = Aes.Create();
        for (var offset = 0; offset < data.Length; offset += pageSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = data.Slice(offset, pageSize);
            var pageNumber = (uint)(offset / pageSize + 1);
            var start = offset == 0 ? SqliteHeader.Length : 0;
            DecodePage(aes, pageNumber, page[start..], decoded.AsSpan(start));
            if (start != 0)
            {
                if (!decoded.AsSpan(start, 8).SequenceEqual(storedHeader)) return false;
                SqliteHeader.CopyTo(decoded);
            }
            decoded.CopyTo(page);
        }
        return true;
    }

    // MD5 derives the page key and IV in KuGou's file format. Substituting another hash makes the file unreadable.
    [SuppressMessage("Security", "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The installed player uses MD5 in its existing playlist file format. This reader provides no security guarantees through MD5.")]
    private static void DecodePage(Aes aes, uint pageNumber, ReadOnlySpan<byte> source, Span<byte> destination)
    {
        Span<byte> seed = stackalloc byte[24];
        FormatKey.CopyTo(seed);
        BinaryPrimitives.WriteUInt32LittleEndian(seed[16..], pageNumber);
        BinaryPrimitives.WriteUInt32LittleEndian(seed[20..], 0x546C4173);
        Span<byte> key = stackalloc byte[16];
        MD5.HashData(seed, key);
        aes.SetKey(key);

        var state = pageNumber + 1;
        for (var offset = 0; offset < 16; offset += 4)
        {
            state = unchecked(0x9EF4 * state - 0x7FFFFF07 * (state / 0xCE26));
            if ((state & 0x80000000) != 0) state = unchecked(state + 0x7FFFFF07);
            BinaryPrimitives.WriteUInt32LittleEndian(seed[offset..], state);
        }
        Span<byte> iv = stackalloc byte[16];
        MD5.HashData(seed[..16], iv);
        aes.DecryptCbc(source, iv, destination, PaddingMode.None);
    }
}
