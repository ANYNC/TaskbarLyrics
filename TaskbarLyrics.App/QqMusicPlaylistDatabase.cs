using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace TaskbarLyrics.App;

internal static class QqMusicPlaylistDatabase
{
    private const uint RoundDelta = 0x9E3779B9;
    // The desktop playlist database uses a shared format key, independent of the logged-in account.
    private static ReadOnlySpan<uint> FormatKey => [0xD7C8C022u, 0x5063E79Cu, 0xF1862B12u, 0x7BD16B3Bu];

    internal static bool TryDecode(byte[] snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (snapshot.AsSpan().StartsWith(PlayerPlaylistSnapshot.SqliteHeader)) return true;

        for (var pageSize = 512; pageSize <= 65_536 && pageSize <= snapshot.Length; pageSize *= 2)
        {
            if (snapshot.Length % pageSize != 0) continue;
            cancellationToken.ThrowIfCancellationRequested();
            var firstPage = snapshot.AsSpan(0, pageSize).ToArray();
            try
            {
                DecodePage(firstPage);
                if (!firstPage.AsSpan().StartsWith(PlayerPlaylistSnapshot.SqliteHeader)) continue;
                var headerPageSize = BinaryPrimitives.ReadUInt16BigEndian(firstPage.AsSpan(16));
                if ((headerPageSize == 1 ? 65_536 : headerPageSize) != pageSize) continue;

                firstPage.CopyTo(snapshot, 0);
                for (var offset = pageSize; offset < snapshot.Length; offset += pageSize)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    DecodePage(snapshot.AsSpan(offset, pageSize));
                }
                return true;
            }
            finally { CryptographicOperations.ZeroMemory(firstPage); }
        }

        return false;
    }

    private static void DecodePage(Span<byte> page)
    {
        // SQLite pages in this format use little-endian XXTEA words on Windows.
        var words = MemoryMarshal.Cast<byte, uint>(page);
        var key = FormatKey;
        var sum = unchecked((uint)(6 + 52 / words.Length) * RoundDelta);
        var next = words[0];
        while (sum != 0)
        {
            var selector = (int)((sum >> 2) & 3);
            for (var index = words.Length - 1; index >= 0; index--)
            {
                var previous = words[index == 0 ? words.Length - 1 : index - 1];
                var mix = unchecked(((previous >> 5 ^ next << 2) + (next >> 3 ^ previous << 4)) ^
                    ((sum ^ next) + (key[(index & 3) ^ selector] ^ previous)));
                next = words[index] = unchecked(words[index] - mix);
            }
            sum = unchecked(sum - RoundDelta);
        }
    }
}
