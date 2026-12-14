using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class KugouPlayerMemoryTimelineTests
{
    private const int PeOffset = 0x80;
    private const int OptionalHeaderSize = 0xF0;
    private const int TextRaw = 0x200;
    private const int TextRva = 0x1000;
    private const int RootConstructorOffset = 0x120;
    private const int SongConstructorOffset = 0x260;
    private const int SingletonOffset = 0x420;
    private const int LyricRecordResetOffset = 0x620;
    private const int PlayerVtableRva = 0x2030;
    private const int SongVtableRva = 0x2060;
    private const long AudioRecordVtable = 0x170000;

    private static readonly byte[] Singleton = Convert.FromHexString(
        "488B0500000000BB01000000483BC3770033C0F0480FB11D0000000075008D4B47E80000000048894424304885C0740D" +
        "488BC8E800000000488BD8EB0233DBE800000000488BD3488BC8E80000000048891D00000000");

    private static readonly byte[] PlayerConstructor = Convert.FromHexString(
        "48895C241848894C2408574883EC20488BF9488D1500000000E80000000090488D0500000000488907488D0500000000" +
        "4889472033DB885F28B960030000E80000000048894424384885C0740A488BC8E800000000EB03488BC348894730");

    private static readonly byte[] SongVtableSetup = Convert.FromHexString(
        "488D0500000000488906488D050000000048894608");

    private static readonly byte[] LyricRecordVtableReset = Convert.FromHexString(
        "488D0500000000488901488D050000000048894108488D050000000048894110488D050000000048894118" +
        "4881C1D800000048C7410800000000FF150000000090488B8FD00000004885C9");

    [Theory]
    [InlineData(0x40, 0x160, 32204446u, "055A804B8A3CCC05240D08F8FF1F7DE8")]
    [InlineData(0x40, 0x200, 40118502u, "1F97FA48A523AD3514367D1C82869B05")]
    [InlineData(0, 0x480, 64473829u, "A6D04F0DD7EDB72941815938393B7E7E")]
    [InlineData(0x190, 0x1B0, 64473829u, "A6D04F0DD7EDB72941815938393B7E7E")]
    public void FindsTheTypedPlaybackRecordAcrossTheObservedWindows(int ownerSlot, int currentSlot, uint songId, string expectedHash)
    {
        var memory = CreatePlaybackMemory(currentSlot, songId, expectedHash, ownerSlot);

        Assert.Equal(expectedHash, KugouPlayerMemoryTimeline.ReadPlaybackLyricHash(
            ReadMemory(memory), 0x10000, 0x20000, songId, AudioRecordVtable).Hash);
    }

    [Theory]
    [InlineData(32204446u, 40118502u, "055A804B8A3CCC05240D08F8FF1F7DE8", "HashNotFound")]
    [InlineData(32204446u, 32204446u, "00000000000000000000000000000000", "HashNotFound")]
    [InlineData(32204446u, 32204446u, "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF", "HashNotFound")]
    [InlineData(0u, 0u, "055A804B8A3CCC05240D08F8FF1F7DE8", "SongIdUnavailable")]
    [InlineData(uint.MaxValue, uint.MaxValue, "055A804B8A3CCC05240D08F8FF1F7DE8", "SongIdUnavailable")]
    public void RejectsAStaleTrackEmptyHashOrUninitializedSongId(uint songId, uint recordId, string hash, string status)
    {
        var memory = CreatePlaybackMemory(0x200, recordId, hash);

        Assert.Equal((null, status), KugouPlayerMemoryTimeline.ReadPlaybackLyricHash(
            ReadMemory(memory), 0x10000, 0x20000, songId, AudioRecordVtable));
    }

    [Fact]
    public void RejectsAnUnrelatedRecordEvenWhenItsIdAndHashFieldsMatch()
    {
        var memory = CreatePlaybackMemory(0x480, 64473829, "A6D04F0DD7EDB72941815938393B7E7E", ownerSlot: 0);
        BinaryPrimitives.WriteInt64LittleEndian(memory[0x50000], AudioRecordVtable + sizeof(long));

        Assert.Null(KugouPlayerMemoryTimeline.ReadPlaybackLyricHash(
            ReadMemory(memory), 0x10000, 0x20000, 64473829, AudioRecordVtable).Hash);
    }

    [Fact]
    public void RejectsATrackChangeEvenWhenTheSongPointerIsReused()
    {
        var memory = CreatePlaybackMemory(0x200, 32204446, "055A804B8A3CCC05240D08F8FF1F7DE8");
        memory[0x20000 + 0x128] = BitConverter.GetBytes(40118502L);

        Assert.Equal((null, "HashVerificationFailed"), KugouPlayerMemoryTimeline.ReadPlaybackLyricHash(
            ReadMemory(memory), 0x10000, 0x20000, 32204446, AudioRecordVtable));
    }

    private static Dictionary<long, byte[]> CreatePlaybackMemory(int currentSlot, uint songId, string hash, int ownerSlot = 0x40)
    {
        var current = new byte[0x7C];
        BinaryPrimitives.WriteInt64LittleEndian(current, AudioRecordVtable);
        Convert.FromHexString(hash).CopyTo(current, 0x53);
        BinaryPrimitives.WriteUInt32LittleEndian(current.AsSpan(0x78), songId);
        var stale = (byte[])current.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(stale.AsSpan(0x78), 88953843);
        var player = new byte[0x488];
        var audio = new byte[0x208];
        BinaryPrimitives.WriteInt64LittleEndian(player.AsSpan(0x30), 0x20000);
        BinaryPrimitives.WriteInt64LittleEndian(player.AsSpan(0x48), 0x40000);
        if (ownerSlot != 0) BinaryPrimitives.WriteInt64LittleEndian(player.AsSpan(ownerSlot), 0x30000);
        var owner = ownerSlot == 0 ? player : audio;
        BinaryPrimitives.WriteInt64LittleEndian(owner.AsSpan(currentSlot), 0x50000);
        var memory = new Dictionary<long, byte[]>
        {
            [0x10000] = player,
            [0x10000 + 0x30] = BitConverter.GetBytes(0x20000L),
            [0x20000 + 0x128] = BitConverter.GetBytes((long)songId),
            [0x30000] = audio,
            [(ownerSlot == 0 ? 0x10000 : 0x30000) + currentSlot] = BitConverter.GetBytes(0x50000L),
            [0x40000] = stale,
            [0x50000] = current
        };
        if (ownerSlot != 0) memory[0x10000 + ownerSlot] = BitConverter.GetBytes(0x30000L);
        return memory;
    }

    private static Func<long, byte[], bool> ReadMemory(Dictionary<long, byte[]> memory) => (address, buffer) =>
    {
        if (!memory.TryGetValue(address, out var value) || value.Length != buffer.Length) return false;
        value.CopyTo(buffer, 0);
        return true;
    };

    [Theory]
    [InlineData(0x3020, 31)]
    [InlineData(0x3180, 45)]
    public void ResolvesTheRootAndBothVtablesWithDifferentConstructorPrologues(int rootRva, int songVtablesOffset)
    {
        var dll = CreateImage(songVtablesOffset);
        WriteSingleton(dll, SingletonOffset, rootRva);

        Assert.Equal(new KugouPlayerModuleLayout(rootRva, PlayerVtableRva, SongVtableRva),
            KugouPlayerModuleLayout.Resolve(dll));
    }

    [Theory]
    [InlineData(0x01234567, 0x5000, 0x2100)]
    [InlineData(0x07654321, 0x6000, 0x2180)]
    public void LocatesTheLyricRecordByItsInstructionsAcrossModuleFingerprints(int timestamp, int imageSize, int vtableRva)
    {
        var dll = CreateImage();
        BinaryPrimitives.WriteInt32LittleEndian(dll.AsSpan(PeOffset + 8), timestamp);
        BinaryPrimitives.WriteInt32LittleEndian(dll.AsSpan(PeOffset + 24 + 56), imageSize);
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteLyricRecordReset(dll, LyricRecordResetOffset, vtableRva);

        var layout = Assert.IsType<KugouPlayerModuleLayout>(KugouPlayerModuleLayout.Resolve(dll));
        Assert.Equal(new PlayerModuleVersion(timestamp, imageSize), layout.Version);
        Assert.Equal(vtableRva, layout.LyricRecordVtableRva);
    }

    [Theory]
    [InlineData(0x2180)]
    [InlineData(0x3020)]
    public void UnverifiedLyricRecordLayoutLeavesTheTimelineLayoutAvailable(int vtableRva)
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteLyricRecordReset(dll, LyricRecordResetOffset, vtableRva);
        if (vtableRva == 0x2180) WriteLyricRecordReset(dll, LyricRecordResetOffset + 0x80, 0x2100);

        var layout = Assert.IsType<KugouPlayerModuleLayout>(KugouPlayerModuleLayout.Resolve(dll));
        Assert.Equal(0x3020, layout.RootRva);
        Assert.Null(layout.LyricRecordVtableRva);
    }

    [Fact]
    public void RejectsADifferentRootBetweenTheLoadAndStore()
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteRelativeAddress(dll, SingletonOffset + 82, 0x3030);

        Assert.Null(KugouPlayerModuleLayout.Resolve(dll));
    }

    [Fact]
    public void RejectsTwoDistinctRootsWithValidConstructors()
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteSingleton(dll, SingletonOffset + 0x100, 0x3040);

        Assert.Null(KugouPlayerModuleLayout.Resolve(dll));
    }

    [Fact]
    public void IgnoresSingletonsThatDoNotConstructTheExpectedSongObject()
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteRelativeAddress(dll, RootConstructorOffset + 81, TextRva + 0x640);

        Assert.Null(KugouPlayerModuleLayout.Resolve(dll));
    }

    [Fact]
    public void RejectsAVtableInAWritableSection()
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        WriteRelativeAddress(dll, SongConstructorOffset + 34, 0x3040);

        Assert.Null(KugouPlayerModuleLayout.Resolve(dll));
    }

    [Fact]
    public void RejectsAnX86OrTruncatedModule()
    {
        var dll = CreateImage();
        WriteSingleton(dll, SingletonOffset, 0x3020);
        BinaryPrimitives.WriteUInt16LittleEndian(dll.AsSpan(PeOffset + 4), 0x014C);

        Assert.Null(KugouPlayerModuleLayout.Resolve(dll));
        Assert.Null(KugouPlayerModuleLayout.Resolve(dll[..0x90]));
    }

    [Fact]
    public void ConvertsTicksAndMillisecondsFromTheSameSample()
    {
        var sample = Assert.IsType<KugouTimelineSample>(
            KugouPlayerMemoryTimeline.CreateSample(328000, 738980000, 40118502));

        Assert.Equal(TimeSpan.FromMilliseconds(73898), sample.Position);
        Assert.Equal(TimeSpan.FromSeconds(328), sample.Duration);
        Assert.Equal(40118502u, sample.MixSongId);
    }

    [Theory]
    [InlineData(0, 0L)]
    [InlineData(86_400_001, 0L)]
    [InlineData(1000, -1L)]
    [InlineData(1000, 30_000_001L)]
    public void RejectsFieldsOutsideTheTrack(int durationMilliseconds, long positionTicks) =>
        Assert.Null(KugouPlayerMemoryTimeline.CreateSample(durationMilliseconds, positionTicks, 0));

    [Fact]
    public void ClampsAValidEndOfTrackSampleAndAllowsTracksWithoutAnId()
    {
        var sample = Assert.IsType<KugouTimelineSample>(
            KugouPlayerMemoryTimeline.CreateSample(1000, 10_100_000, 0));

        Assert.Equal(sample.Duration, sample.Position);
        Assert.Null(sample.MixSongId);
    }

    private static byte[] CreateImage(int songVtablesOffset = 31)
    {
        var image = new byte[0xE00];
        "MZ"u8.CopyTo(image);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(0x3C), PeOffset);
        "PE\0\0"u8.CopyTo(image.AsSpan(PeOffset));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(PeOffset + 4), 0x8664);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(PeOffset + 6), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(PeOffset + 20), OptionalHeaderSize);
        var optional = PeOffset + 24;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(optional), 0x020B);
        var table = optional + OptionalHeaderSize;
        WriteSection(image, table, ".text", TextRva, TextRaw, 0x800, 0x60000020);
        WriteSection(image, table + 40, ".rdata", 0x2000, 0xA00, 0x200, 0x40000040);
        WriteSection(image, table + 80, ".data", 0x3000, 0xC00, 0x200, 0xC0000040);

        PlayerConstructor.CopyTo(image, TextRaw + RootConstructorOffset);
        var songVtables = SongConstructorOffset + songVtablesOffset;
        SongVtableSetup.CopyTo(image, TextRaw + songVtables);
        WriteRelativeAddress(image, RootConstructorOffset + 34, PlayerVtableRva);
        WriteRelativeAddress(image, RootConstructorOffset + 81, TextRva + SongConstructorOffset);
        WriteRelativeAddress(image, songVtables + 3, SongVtableRva);
        WriteRelativeAddress(image, songVtables + 13, SongVtableRva + 0x30);
        return image;
    }

    private static void WriteSingleton(byte[] image, int offset, int rootRva)
    {
        Singleton.CopyTo(image, TextRaw + offset);
        WriteRelativeAddress(image, offset + 3, rootRva);
        WriteRelativeAddress(image, offset + 24, rootRva);
        WriteRelativeAddress(image, offset + 52, TextRva + RootConstructorOffset);
        WriteRelativeAddress(image, offset + 82, rootRva);
    }

    private static void WriteLyricRecordReset(byte[] image, int offset, int vtableRva)
    {
        LyricRecordVtableReset.CopyTo(image, TextRaw + offset);
        WriteRelativeAddress(image, offset + 3, vtableRva);
        WriteRelativeAddress(image, offset + 13, vtableRva + 8);
        WriteRelativeAddress(image, offset + 24, vtableRva + 16);
        WriteRelativeAddress(image, offset + 35, vtableRva + 24);
    }

    private static void WriteSection(byte[] image, int offset, string name, int rva, int raw, int size, uint characteristics)
    {
        Encoding.ASCII.GetBytes(name).CopyTo(image, offset);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 8), size);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 12), rva);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 16), size);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 20), raw);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(offset + 36), characteristics);
    }

    private static void WriteRelativeAddress(byte[] image, int codeOffset, int targetRva) =>
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(TextRaw + codeOffset),
            targetRva - (TextRva + codeOffset + sizeof(int)));
}
