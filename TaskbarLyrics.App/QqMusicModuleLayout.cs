using System.Buffers.Binary;
using System.IO;
using System.Reflection.PortableExecutable;

namespace TaskbarLyrics.App;

internal readonly record struct QqMusicModuleLayout(
    int PlayingIdRva, int RestoredIdRva, int LowIdRva, PlayerModuleVersion Version)
{
    private const int NoReference = 0;
    private const int AmbiguousReference = -1;
    private static readonly PlayerModuleVersion[] AllowedVersions = [];

    private static ReadOnlySpan<short> Getter =>
    [
        0x59, 0x8B, 0xE5, 0x5D, 0xC3, 0xB8, -1, -1, -1, -1, 0x8B, 0x4D, 0xF4, 0x64,
        0x89, 0x0D, 0x00, 0x00, 0x00, 0x00, 0x59, 0x8B, 0xE5, 0x5D, 0xC3, 0x68, -1, -1,
        -1, -1
    ];

    private static ReadOnlySpan<short> Initializer =>
    [
        0x83, 0x3D, -1, -1, -1, -1, 0xFF, 0x75, -1, 0xB9, -1, -1, -1, -1,
        0xC7, 0x45, 0xFC, 0x00, 0x00, 0x00, 0x00, 0xE8, -1, -1, -1, -1, 0x68, -1,
        -1, -1, -1, 0xE8
    ];

    private static ReadOnlySpan<short> LowId2192 =>
    [
        0x8D, 0x4D, 0xD4, 0x0F, 0x57, 0xC0, 0xA3, -1, -1, -1, -1, 0x66, 0x0F, 0x13, 0x05,
        -1, -1, -1, -1, 0x0F, 0x28, 0x05, -1, -1, -1, -1, 0x0F, 0x29, 0x05,
        -1, -1, -1, -1, 0x0F, 0x57
    ];

    private static ReadOnlySpan<short> LowId2290 =>
    [
        0x0F, 0x57, 0xC0, 0x89, 0x45, 0xE4, 0x66, 0x0F, 0x13, 0x05, -1, -1, -1, -1,
        0x0F, 0x28, 0x05, -1, -1, -1, -1, 0x0F, 0x11, 0x05, -1, -1, -1, -1,
        0xC7, 0x45, 0xE8, 0x0F, 0x00, 0x00, 0x00
    ];

    private static ReadOnlySpan<short> RestoreCopy =>
    [
        0x85, 0xFF, 0x74, -1, 0x81, 0xFE, -1, -1, -1, -1, 0x74, -1, 0x56, 0xB9,
        -1, -1, -1, -1, 0xE8, -1, -1, -1, -1, 0xBE, 0x01, 0x00, 0x00, 0x00,
        0xEB, -1, 0x8B, 0x45, 0xF0
    ];

    private static ReadOnlySpan<short> RestoreUse =>
    [
        0x0F, 0x85, -1, -1, -1, -1, 0xB9, -1, -1, -1, -1, 0xC6, 0x45, 0xFC,
        0x01, 0xE8, -1, -1, -1, -1, 0x68, -1, -1, -1, -1, 0xE8, -1, -1,
        -1, -1, 0x68
    ];

    internal static QqMusicModuleLayout? Resolve(Stream image, CancellationToken cancellationToken)
    {
        using var reader = new PEReader(image, PEStreamOptions.LeaveOpen);
        var headers = reader.PEHeaders;
        if (headers.CoffHeader.Machine != Machine.I386 || headers.PEHeader is not { Magic: PEMagic.PE32 } pe) return null;
        var version = new PlayerModuleVersion(headers.CoffHeader.TimeDateStamp, pe.SizeOfImage);
        if (!version.IsAllowed(AllowedVersions)) return null;

        var codeHeader = headers.SectionHeaders.FirstOrDefault(section => section.Name == ".text");
        var data = headers.SectionHeaders.FirstOrDefault(section => section.Name == ".data");
        if ((codeHeader.SectionCharacteristics & SectionCharacteristics.MemExecute) == 0 ||
            (data.SectionCharacteristics & SectionCharacteristics.MemWrite) == 0 ||
            data.VirtualAddress <= 0 || data.VirtualSize <= 0 ||
            (long)data.VirtualAddress + data.VirtualSize > pe.SizeOfImage) return null;

        var code = reader.GetSectionData(codeHeader.VirtualAddress).GetContent().AsSpan();
        var playing = FindReference(code, pe.ImageBase, data, Getter, 6, sizeof(long), [(26, -4)], cancellationToken);
        var initialized = FindReference(code, pe.ImageBase, data, Initializer, 10, sizeof(long), [(2, -4)], cancellationToken);
        var restored = FindReference(code, pe.ImageBase, data, RestoreCopy, 6, sizeof(long), [(14, 0)], cancellationToken);
        var used = FindReference(code, pe.ImageBase, data, RestoreUse, 7, sizeof(long), [], cancellationToken);
        var low = FindLowId(code, pe.ImageBase, data, cancellationToken);
        return playing > 0 && playing == initialized &&
            restored > 0 && restored == used && restored != playing &&
            low > 0 ? new(playing, restored, low, version) : null;
    }

    private static int FindLowId(ReadOnlySpan<byte> code, ulong imageBase, SectionHeader data, CancellationToken cancellationToken)
    {
        var first = FindReference(code, imageBase, data, LowId2192, 15, sizeof(uint), [(7, 8), (29, 16)], cancellationToken);
        var second = FindReference(code, imageBase, data, LowId2290, 10, sizeof(uint), [(24, 8)], cancellationToken);
        if (first == AmbiguousReference || second == AmbiguousReference || (first > 0 && second > 0 && first != second))
            return AmbiguousReference;

        return Math.Max(first, second);
    }

    internal bool MatchesLoadedHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < 0x40 || !header[..2].SequenceEqual("MZ"u8)) return false;
        var pe = BinaryPrimitives.ReadInt32LittleEndian(header[0x3c..]);
        return pe >= 0x40 && pe <= header.Length - 0x54 &&
            header.Slice(pe, 4).SequenceEqual("PE\0\0"u8) &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[(pe + 4)..]) == (ushort)Machine.I386 &&
            BinaryPrimitives.ReadInt32LittleEndian(header[(pe + 8)..]) == Version.TimeStamp &&
            BinaryPrimitives.ReadUInt16LittleEndian(header[(pe + 24)..]) == (ushort)PEMagic.PE32 &&
            BinaryPrimitives.ReadInt32LittleEndian(header[(pe + 0x50)..]) == Version.ImageSize;
    }

    private static int FindReference(ReadOnlySpan<byte> code, ulong imageBase, SectionHeader data, ReadOnlySpan<short> pattern,
        int operand, int fieldSize, ReadOnlySpan<(int Offset, int Delta)> relatedOperands, CancellationToken cancellationToken)
    {
        Span<byte> prefix = stackalloc byte[pattern.IndexOf((short)-1)];
        for (var i = 0; i < prefix.Length; i++) prefix[i] = (byte)pattern[i];

        var resolved = NoReference;
        while (code.Length >= pattern.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offset = code.IndexOf(prefix);
            if (offset < 0 || offset > code.Length - pattern.Length) break;

            var candidate = code.Slice(offset, pattern.Length);
            code = code[(offset + 1)..];
            if (!Matches(candidate, pattern)) continue;

            var address = BinaryPrimitives.ReadUInt32LittleEndian(candidate[operand..]);
            var rva = address - (long)imageBase;
            if (rva < data.VirtualAddress || rva + fieldSize > (long)data.VirtualAddress + data.VirtualSize ||
                !HasRelatedAddresses(candidate, address, relatedOperands)) continue;

            if (resolved != NoReference) return AmbiguousReference;
            resolved = (int)rva;
        }

        return resolved;
    }

    private static bool Matches(ReadOnlySpan<byte> code, ReadOnlySpan<short> pattern)
    {
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] >= 0 && code[i] != pattern[i]) return false;
        }

        return true;
    }

    private static bool HasRelatedAddresses(ReadOnlySpan<byte> code, uint address, ReadOnlySpan<(int Offset, int Delta)> operands)
    {
        foreach (var (offset, delta) in operands)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(code[offset..]) != (long)address + delta) return false;
        }

        return true;
    }
}
