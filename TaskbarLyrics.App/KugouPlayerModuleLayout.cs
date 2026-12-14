using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using System.Reflection.PortableExecutable;

namespace TaskbarLyrics.App;

internal readonly record struct KugouPlayerModuleLayout(int RootRva, int PlayerVtableRva, int SongVtableRva)
{
    internal const int SongPointerOffset = 0x30;
    internal const int DurationOffset = 0x118;
    internal const int PositionOffset = 0x120;
    internal const int MixSongIdOffset = 0x128;
    internal int? LyricRecordVtableRva { get; init; }
    internal PlayerModuleVersion Version { get; init; }

    // The singleton loads, compares-and-exchanges, and stores the same RIP-relative pointer.
    private static ReadOnlySpan<short> Singleton =>
    [
        0x48, 0x8B, 0x05, -1, -1, -1, -1, 0xBB, 0x01, 0x00, 0x00, 0x00, 0x48, 0x3B,
        0xC3, 0x77, -1, 0x33, 0xC0, 0xF0, 0x48, 0x0F, 0xB1, 0x1D, -1, -1, -1, -1,
        0x75, -1, 0x8D, 0x4B, 0x47, 0xE8, -1, -1, -1, -1, 0x48, 0x89, 0x44, 0x24,
        0x30, 0x48, 0x85, 0xC0, 0x74, 0x0D, 0x48, 0x8B, 0xC8, 0xE8, -1, -1, -1, -1,
        0x48, 0x8B, 0xD8, 0xEB, 0x02, 0x33, 0xDB, 0xE8, -1, -1, -1, -1, 0x48, 0x8B,
        0xD3, 0x48, 0x8B, 0xC8, 0xE8, -1, -1, -1, -1, 0x48, 0x89, 0x1D, -1, -1,
        -1, -1
    ];

    private static ReadOnlySpan<short> RootConstructor =>
    [
        0x48, 0x89, 0x5C, 0x24, 0x18, 0x48, 0x89, 0x4C, 0x24, 0x08, 0x57, 0x48, 0x83, 0xEC,
        0x20, 0x48, 0x8B, 0xF9, 0x48, 0x8D, 0x15, -1, -1, -1, -1, 0xE8, -1, -1,
        -1, -1, 0x90, 0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x07, 0x48,
        0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x47, 0x20, 0x33, 0xDB, 0x88, 0x5F,
        0x28, 0xB9, 0x60, 0x03, 0x00, 0x00, 0xE8, -1, -1, -1, -1, 0x48, 0x89, 0x44,
        0x24, 0x38, 0x48, 0x85, 0xC0, 0x74, 0x0A, 0x48, 0x8B, 0xC8, 0xE8, -1, -1, -1,
        -1, 0xEB, 0x03, 0x48, 0x8B, 0xC3, 0x48, 0x89, 0x47, 0x30
    ];

    private static ReadOnlySpan<short> SongVtableSetup =>
    [
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x06,
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x46, 0x08
    ];

    // The audio record resets four interface tables before releasing its playback state.
    private static ReadOnlySpan<short> LyricRecordVtableReset =>
    [
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x01,
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x41, 0x08,
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x41, 0x10,
        0x48, 0x8D, 0x05, -1, -1, -1, -1, 0x48, 0x89, 0x41, 0x18,
        0x48, 0x81, 0xC1, 0xD8, 0x00, 0x00, 0x00,
        0x48, 0xC7, 0x41, 0x08, 0x00, 0x00, 0x00, 0x00, 0xFF, 0x15, -1, -1, -1, -1,
        0x90, 0x48, 0x8B, 0x8F, 0xD0, 0x00, 0x00, 0x00, 0x48, 0x85, 0xC9
    ];

    internal static KugouPlayerModuleLayout? Resolve(byte[] image, CancellationToken cancellationToken = default)
    {
        try
        {
            using var reader = new PEReader(new MemoryStream(image, writable: false));
            var headers = reader.PEHeaders;
            if (headers.CoffHeader.Machine != Machine.Amd64 || headers.PEHeader is not { Magic: PEMagic.PE32Plus } pe)
                return null;
            var sections = headers.SectionHeaders;
            return Resolve(image, sections, cancellationToken) is { } layout ? layout with
            {
                LyricRecordVtableRva = FindLyricRecordVtable(image, sections, cancellationToken),
                Version = new(headers.CoffHeader.TimeDateStamp, pe.SizeOfImage)
            } : null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    private static KugouPlayerModuleLayout? Resolve(ReadOnlySpan<byte> image, ImmutableArray<SectionHeader> sections,
        CancellationToken cancellationToken)
    {
        ReadOnlySpan<byte> start = [0x48, 0x8B, 0x05];
        KugouPlayerModuleLayout? resolved = null;
        foreach (var section in sections)
        {
            var code = GetExecutableSection(image, section);
            var scanned = 0;
            while (code.Length - scanned >= Singleton.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var match = code[scanned..].IndexOf(start);
                if (match < 0) break;

                var offset = scanned + match;
                scanned = offset + 1;
                if (!Matches(code[offset..], Singleton)) continue;

                var layout = ResolveCandidate(image, sections, code[offset..], section.VirtualAddress + offset);
                if (layout is null) continue;
                if (resolved is { } existing && existing != layout.Value) return null;
                resolved = layout;
            }
        }

        return resolved;
    }

    private static int? FindLyricRecordVtable(ReadOnlySpan<byte> image, ImmutableArray<SectionHeader> sections,
        CancellationToken cancellationToken)
    {
        const int releaseOffset = 43;
        ReadOnlySpan<byte> release = [0x48, 0x81, 0xC1, 0xD8, 0x00, 0x00, 0x00, 0x48, 0xC7, 0x41, 0x08];
        int? resolved = null;
        foreach (var section in sections)
        {
            var code = GetExecutableSection(image, section);
            var scanned = releaseOffset;
            while (scanned < code.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var match = code[scanned..].IndexOf(release);
                if (match < 0) break;

                var offset = scanned + match - releaseOffset;
                scanned += match + 1;
                if (!Matches(code[offset..], LyricRecordVtableReset)) continue;

                var rva = ReadRipTarget(code, section.VirtualAddress, offset + 3);
                if (!IsVtable(sections, rva)) continue;
                if (resolved is { } previous && previous != rva) return null;
                resolved = (int)rva;
            }
        }

        return resolved;
    }

    private static KugouPlayerModuleLayout? ResolveCandidate(ReadOnlySpan<byte> image,
        ImmutableArray<SectionHeader> sections, ReadOnlySpan<byte> singleton, int singletonRva)
    {
        var slot = ReadRipTarget(singleton, singletonRva, 3);
        if (slot != ReadRipTarget(singleton, singletonRva, 24) ||
            slot != ReadRipTarget(singleton, singletonRva, 82) ||
            !sections.Any(section => HasAnyFlag(section, SectionCharacteristics.MemWrite) &&
                                     ContainsVirtualRange(section, slot, sizeof(long))))
            return null;

        var rootRva = ReadRipTarget(singleton, singletonRva, 52);
        var root = GetCode(image, sections, rootRva, RootConstructor.Length);
        if (!Matches(root, RootConstructor)) return null;

        var songRva = ReadRipTarget(root, rootRva, 81);
        var playerVtable = ReadRipTarget(root, rootRva, 34);
        if (!IsVtable(sections, playerVtable)) return null;

        var songVtable = FindSongVtable(image, sections, songRva);
        return songVtable is { } song && playerVtable != song ? new((int)slot, (int)playerVtable, song) : null;
    }

    private static int? FindSongVtable(ReadOnlySpan<byte> image, ImmutableArray<SectionHeader> sections, long constructorRva)
    {
        // Register saves vary across builds, but both vtable stores are near the constructor entry.
        const int constructorPrefixBytes = 80;
        var code = GetCode(image, sections, constructorRva, constructorPrefixBytes);
        int? resolved = null;
        for (var offset = 0; offset + SongVtableSetup.Length <= code.Length; offset++)
        {
            if (!Matches(code[offset..], SongVtableSetup)) continue;
            var primary = ReadRipTarget(code, constructorRva, offset + 3);
            var secondary = ReadRipTarget(code, constructorRva, offset + 13);
            if (primary == secondary || !IsVtable(sections, primary) || !IsVtable(sections, secondary)) continue;
            if (resolved is { } previous && previous != primary) return null;
            resolved = (int)primary;
        }

        return resolved;
    }

    private static ReadOnlySpan<byte> GetCode(ReadOnlySpan<byte> image, ImmutableArray<SectionHeader> sections,
        long rva, int length)
    {
        foreach (var section in sections)
        {
            var relative = rva - section.VirtualAddress;
            if (!HasAnyFlag(section, SectionCharacteristics.MemExecute) || relative < 0 ||
                relative + length > section.SizeOfRawData) continue;

            var offset = section.PointerToRawData + relative;
            if (offset >= 0 && offset + length <= image.Length) return image.Slice((int)offset, length);
        }

        return [];
    }

    private static ReadOnlySpan<byte> GetExecutableSection(ReadOnlySpan<byte> image, SectionHeader section) =>
        HasAnyFlag(section, SectionCharacteristics.MemExecute) && section.PointerToRawData >= 0 &&
        section.SizeOfRawData > 0 && section.PointerToRawData <= image.Length - section.SizeOfRawData
            ? image.Slice(section.PointerToRawData, section.SizeOfRawData)
            : [];

    private static bool IsVtable(ImmutableArray<SectionHeader> sections, long rva) =>
        sections.Any(section => HasAnyFlag(section, SectionCharacteristics.MemRead) &&
                                !HasAnyFlag(section, SectionCharacteristics.MemWrite | SectionCharacteristics.MemExecute) &&
                                ContainsVirtualRange(section, rva, sizeof(long)));

    private static bool HasAnyFlag(SectionHeader section, SectionCharacteristics flags) =>
        (section.SectionCharacteristics & flags) != 0;

    private static bool ContainsVirtualRange(SectionHeader section, long rva, int length) =>
        rva >= section.VirtualAddress && rva + length <= (long)section.VirtualAddress + section.VirtualSize;

    private static long ReadRipTarget(ReadOnlySpan<byte> code, long codeRva, int offset) =>
        codeRva + offset + sizeof(int) + BinaryPrimitives.ReadInt32LittleEndian(code[offset..]);

    private static bool Matches(ReadOnlySpan<byte> code, ReadOnlySpan<short> pattern)
    {
        if (code.Length < pattern.Length) return false;
        for (var index = 0; index < pattern.Length; index++)
        {
            if (pattern[index] >= 0 && code[index] != pattern[index]) return false;
        }

        return true;
    }
}
