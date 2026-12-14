using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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
    private PlayerTarget? _target;
    private ModuleImage? _image;
    private long? _lastDiscovery;
    private bool _disposed;

    internal Task<KugouTimelineSample?> ReadAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed || !Environment.Is64BitProcess) return null;
                return Read(cancellationToken);
            }
        }, cancellationToken);

    internal void Reset()
    {
        lock (_gate)
        {
            _target = null;
            _lastDiscovery = null;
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

    private KugouTimelineSample? Read(CancellationToken cancellationToken)
    {
        if (_target is { } target && ReadSample(target) is { } current) return current;

        var now = _clock.GetTimestamp();
        if (_lastDiscovery is { } previous && _clock.GetElapsedTime(previous, now) < DiscoveryInterval) return null;
        _lastDiscovery = now;
        return Discover(cancellationToken);
    }

    private KugouTimelineSample? Discover(CancellationToken cancellationToken)
    {
        using var currentProcess = Process.GetCurrentProcess();
        var sessionId = currentProcess.SessionId;
        var processes = KugouPlayerWindow.GetProcesses();
        PlayerTarget? matched = null;
        KugouTimelineSample? sample = null;
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!KugouPlayerWindow.IsInSession(process, sessionId)) continue;

                try
                {
                    var module = process.Modules.Cast<ProcessModule>().FirstOrDefault(candidate =>
                        candidate.ModuleName.Equals(PlayerModuleName, StringComparison.OrdinalIgnoreCase));
                    if (module is null || ReadLayout(module.FileName, cancellationToken) is not { } layout) continue;

                    var target = new PlayerTarget(process.Id, module.BaseAddress.ToInt64(), layout);
                    if (ReadSample(target) is not { } candidate) continue;
                    if (matched is not null) return null;
                    matched = target;
                    sample = candidate;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
                {
                }
            }

            if (matched is { } targetMatch) _target = targetMatch;
            return sample;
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

    private KugouTimelineSample? ReadSample(PlayerTarget target)
    {
        using var process = PlayerProcessMemory.OpenRead(target.ProcessId);
        if (process.IsInvalid ||
            !PlayerProcessMemory.TryRead(process, target.ModuleBase + target.Layout.RootRva, _slot)) return null;

        var playerAddress = ReadInt64(_slot, 0);
        if (!PlayerProcessMemory.TryRead(process, playerAddress, _player) ||
            ReadInt64(_player, 0) != target.ModuleBase + target.Layout.PlayerVtableRva) return null;

        var songAddress = ReadInt64(_player, KugouPlayerModuleLayout.SongPointerOffset);
        if (!PlayerProcessMemory.TryRead(process, songAddress, _song) ||
            ReadInt64(_song, 0) != target.ModuleBase + target.Layout.SongVtableRva) return null;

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

    private sealed record ModuleImage(string Path, long Length, DateTime ModifiedUtc, KugouPlayerModuleLayout? Layout);
}
