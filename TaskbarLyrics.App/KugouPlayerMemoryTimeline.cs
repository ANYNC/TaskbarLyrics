using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32.SafeHandles;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal sealed class KugouPlayerMemoryTimeline(TimeProvider? clock = null) : IDisposable
{
    private const string PlayerModuleName = "kugou.dll";
    private const int MaximumModuleBytes = 64 * 1024 * 1024;
    private static readonly TimeSpan DiscoveryInterval = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly byte[] _slot = new byte[sizeof(long)];
    private readonly byte[] _player = new byte[KugouPlayerModuleLayout.SongPointerOffset + sizeof(long)];
    private readonly byte[] _song = new byte[KugouPlayerModuleLayout.MixSongIdOffset + sizeof(uint)];
    private readonly byte[] _verifiedSong = new byte[KugouPlayerModuleLayout.MixSongIdOffset -
                                                     KugouPlayerModuleLayout.DurationOffset + sizeof(uint)];
    private const int PlayerRecordWindowSize = 0x488;
    private const int ReferencedRecordWindowSize = 0x208;
    private const int LyricHashOffset = 0x53;
    private const int LyricHashSongIdOffset = 0x78;
    private PlayerTarget? _target;
    private ModuleImage? _image;
    private long? _lastDiscovery;
    private string _targetStatus = "NotProbed";
    private string _lastTimelineStatus = "NotProbed";
    private bool _disposed;

    internal PlayerModuleDiagnostics GetDiagnostics()
    {
        lock (_gate)
        {
            var layout = _target?.Layout ?? _image?.Layout;
            var fingerprint = layout is { Version: { ImageSize: > 0 } version }
                ? $"0x{version.TimeStamp:X8}/0x{version.ImageSize:X}"
                : null;
            return new PlayerModuleDiagnostics(
                PlayerModuleName,
                _lastTimelineStatus,
                fingerprint,
                HasLyricHashLayout: layout is { } found ? found.LyricRecordVtableRva.HasValue : null);
        }
    }

    internal Task<KugouTimelineSample?> ReadAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed) return null;
                if (OpenCurrentSong(cancellationToken) is not { } current)
                {
                    _lastTimelineStatus = _targetStatus;
                    return null;
                }

                using var process = current.Handle;
                var sample = ReadSample(process, current.PlayerAddress, current.SongAddress);
                _lastTimelineStatus = sample.HasValue ? "Ready" : "TimelineReadFailed";
                return sample;
            }
        }, cancellationToken);

    internal Task<(string? Hash, string Status)> ReadLyricHashAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed) return (null, "Disposed");
                if (OpenCurrentSong(cancellationToken) is not { } current) return (null, _targetStatus);

                using var process = current.Handle;
                if (current.Target.Layout.LyricRecordVtableRva is not { } vtableRva)
                    return (null, "HashLayoutMismatch");

                var songId = BinaryPrimitives.ReadUInt32LittleEndian(_song.AsSpan(KugouPlayerModuleLayout.MixSongIdOffset));
                return ReadPlaybackLyricHash((address, buffer) => PlayerProcessMemory.TryRead(process, address, buffer),
                    current.PlayerAddress, current.SongAddress, songId, current.Target.ModuleBase + vtableRva);
            }
        }, cancellationToken);

    internal static (string? Hash, string Status) ReadPlaybackLyricHash(
        Func<long, byte[], bool> read, long player, long song, uint songId, long recordVtable)
    {
        if (songId is 0 or uint.MaxValue) return (null, "SongIdUnavailable");

        var slots = new byte[PlayerRecordWindowSize];
        if (!read(player, slots)) return (null, "HashReadFailed");

        var pointer = new byte[sizeof(long)];
        var record = new byte[LyricHashSongIdOffset + sizeof(uint)];
        var checkedRecords = new HashSet<long>();
        var hash = ReadFromSlots(player, slots);
        if (hash is null)
        {
            // The record can be held directly by the player or one of its referenced objects.
            var checkedOwners = new HashSet<long> { player };
            var referencedSlots = new byte[ReferencedRecordWindowSize];
            for (var offset = 0; offset < slots.Length; offset += sizeof(long))
            {
                var owner = ReadInt64(slots, offset);
                if (!IsRecordPointer(owner) || !checkedOwners.Add(owner) || !read(owner, referencedSlots)) continue;

                hash = ReadFromSlots(owner, referencedSlots);
                if (hash is null) continue;
                if (ReadPointer(player + offset) != owner) return (null, "HashVerificationFailed");
                break;
            }
        }

        // The player can switch tracks in place, even if the song pointer stays the same.
        if (hash is null) return (null, "HashNotFound");
        if (ReadPointer(player + KugouPlayerModuleLayout.SongPointerOffset) != song ||
            !read(song + KugouPlayerModuleLayout.MixSongIdOffset, pointer) ||
            BinaryPrimitives.ReadUInt32LittleEndian(pointer) != songId)
            return (null, "HashVerificationFailed");

        return (hash, "Ready");

        string? ReadFromSlots(long owner, byte[] recordSlots)
        {
            for (var offset = 0; offset < recordSlots.Length; offset += sizeof(long))
            {
                var track = ReadInt64(recordSlots, offset);
                if (!IsRecordPointer(track) || !checkedRecords.Add(track) ||
                    !read(track, record) || ReadInt64(record, 0) != recordVtable ||
                    BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(LyricHashSongIdOffset)) != songId)
                    continue;

                var candidate = record.AsSpan(LyricHashOffset, 16);
                if (candidate.ContainsAnyExcept((byte)0) && candidate.ContainsAnyExcept(byte.MaxValue) &&
                    ReadPointer(owner + offset) == track)
                    return Convert.ToHexString(candidate);
            }

            return null;
        }

        static bool IsRecordPointer(long address) => address is >= 0x10000 and < 0x800000000000 && address % sizeof(long) == 0;
        long ReadPointer(long address) => read(address, pointer) ? BinaryPrimitives.ReadInt64LittleEndian(pointer) : 0;
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _target = null;
            _lastDiscovery = null;
            _targetStatus = "NotProbed";
            _lastTimelineStatus = "NotProbed";
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _target = null;
            _image = null;
        }
    }

    private CurrentSong? OpenCurrentSong(CancellationToken cancellationToken)
    {
        if (!Environment.Is64BitProcess)
        {
            _targetStatus = "UnsupportedArch";
            return null;
        }

        if (_target is { } cached)
        {
            if (TryOpenSong(cached) is { } current) return current;
            _target = null;
            _targetStatus = "SongReadFailed";
        }
        var now = _clock.GetTimestamp();
        if (_lastDiscovery is { } previous && _clock.GetElapsedTime(previous, now) < DiscoveryInterval) return null;
        _lastDiscovery = now;
        if (DiscoverTarget(cancellationToken) is not { } target) return null;
        if (TryOpenSong(target) is not { } discovered)
        {
            _targetStatus = "SongReadFailed";
            return null;
        }

        _target = target;
        return discovered;
    }

    private PlayerTarget? DiscoverTarget(CancellationToken cancellationToken)
    {
        using var currentProcess = Process.GetCurrentProcess();
        var sessionId = currentProcess.SessionId;
        var processes = KugouPlayerWindow.GetProcesses();
        PlayerTarget? matched = null;
        var sawProcess = false;
        var sawModule = false;
        var sawLayout = false;
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!KugouPlayerWindow.IsInSession(process, sessionId)) continue;
                sawProcess = true;

                try
                {
                    var module = process.Modules.Cast<ProcessModule>().FirstOrDefault(candidate =>
                        candidate.ModuleName.Equals(PlayerModuleName, StringComparison.OrdinalIgnoreCase));
                    if (module is null) continue;
                    sawModule = true;
                    if (ReadLayout(module.FileName, cancellationToken) is not { } layout) continue;
                    sawLayout = true;

                    var target = new PlayerTarget(process.Id, module.BaseAddress.ToInt64(), layout);
                    using var handle = PlayerProcessMemory.OpenRead(target.ProcessId);
                    if (!TryReadCurrentSong(handle, target, out _, out _)) continue;
                    if (matched is not null)
                    {
                        _targetStatus = "AmbiguousProcess";
                        return null;
                    }
                    matched = target;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
                {
                }
            }

            if (matched is null)
            {
                _targetStatus = !sawProcess ? "ProcessNotFound"
                    : !sawModule ? "ModuleNotFound"
                    : !sawLayout ? "LayoutMismatch"
                    : "SongReadFailed";
            }
            return matched;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private KugouPlayerModuleLayout? ReadLayout(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length is <= 0 or > MaximumModuleBytes) return null;
        if (_image is { } cached && cached.Path == path && cached.Length == info.Length &&
            cached.ModifiedUtc == info.LastWriteTimeUtc) return cached.Layout;

        var layout = KugouPlayerModuleLayout.Resolve(File.ReadAllBytes(path), cancellationToken);
        _image = new ModuleImage(path, info.Length, info.LastWriteTimeUtc, layout);
        Log.Diagnostic("KUGOU-MEMORY",
            $"ModuleResolved Path='{path}' RootRva={(layout is { } found ? "0x" + found.RootRva.ToString("X", CultureInfo.InvariantCulture) : "none")}");
        return layout;
    }

    private CurrentSong? TryOpenSong(PlayerTarget target)
    {
        var process = PlayerProcessMemory.OpenRead(target.ProcessId);
        if (TryReadCurrentSong(process, target, out var playerAddress, out var songAddress))
            return new(target, process, playerAddress, songAddress);
        process.Dispose();
        return null;
    }

    private KugouTimelineSample? ReadSample(SafeProcessHandle process, long playerAddress, long songAddress)
    {
        // Recheck the current object and identity fields. The position is free to advance.
        if (!PlayerProcessMemory.TryRead(process, songAddress + KugouPlayerModuleLayout.DurationOffset, _verifiedSong) ||
            !MatchesField(KugouPlayerModuleLayout.DurationOffset, sizeof(int)) ||
            !MatchesField(KugouPlayerModuleLayout.MixSongIdOffset, sizeof(uint)) ||
            !PlayerProcessMemory.TryRead(process, playerAddress + KugouPlayerModuleLayout.SongPointerOffset, _slot) ||
            ReadInt64(_slot, 0) != songAddress)
            return null;

        return CreateSample(
            BinaryPrimitives.ReadInt32LittleEndian(_song.AsSpan(KugouPlayerModuleLayout.DurationOffset)),
            ReadInt64(_song, KugouPlayerModuleLayout.PositionOffset),
            BinaryPrimitives.ReadUInt32LittleEndian(_song.AsSpan(KugouPlayerModuleLayout.MixSongIdOffset)));
    }

    private bool TryReadCurrentSong(SafeProcessHandle process, PlayerTarget target, out long player, out long song)
    {
        player = song = 0;
        if (process.IsInvalid || !TryReadPointer(process, target.ModuleBase + target.Layout.RootRva, out player) ||
            !PlayerProcessMemory.TryRead(process, player, _player) ||
            ReadInt64(_player, 0) != target.ModuleBase + target.Layout.PlayerVtableRva) return false;

        song = ReadInt64(_player, KugouPlayerModuleLayout.SongPointerOffset);
        return PlayerProcessMemory.TryRead(process, song, _song) &&
            ReadInt64(_song, 0) == target.ModuleBase + target.Layout.SongVtableRva;
    }

    private bool TryReadPointer(SafeProcessHandle process, long address, out long pointer)
    {
        var read = PlayerProcessMemory.TryRead(process, address, _slot);
        pointer = read ? ReadInt64(_slot, 0) : 0;
        return read && pointer != 0;
    }

    private bool MatchesField(int offset, int length) =>
        _song.AsSpan(offset, length).SequenceEqual(
            _verifiedSong.AsSpan(offset - KugouPlayerModuleLayout.DurationOffset, length));

    internal static KugouTimelineSample? CreateSample(int durationMilliseconds, long positionTicks, uint mixSongId)
    {
        if (durationMilliseconds <= 0 || durationMilliseconds > KugouTimelineSample.MaximumDurationSeconds * 1000L ||
            positionTicks < 0) return null;

        var duration = TimeSpan.FromMilliseconds(durationMilliseconds);
        if (positionTicks > duration.Ticks + 2 * TimeSpan.TicksPerSecond) return null;
        return new(TimeSpan.FromTicks(Math.Min(positionTicks, duration.Ticks)), duration, mixSongId == 0 ? null : mixSongId);
    }

    private static long ReadInt64(ReadOnlySpan<byte> value, int offset) =>
        BinaryPrimitives.ReadInt64LittleEndian(value[offset..]);

    private readonly record struct PlayerTarget(int ProcessId, long ModuleBase, KugouPlayerModuleLayout Layout);

    private readonly record struct CurrentSong(PlayerTarget Target, SafeProcessHandle Handle, long PlayerAddress, long SongAddress);

    private sealed record ModuleImage(string Path, long Length, DateTime ModifiedUtc, KugouPlayerModuleLayout? Layout);
}
