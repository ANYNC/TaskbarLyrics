using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32.SafeHandles;
using Windows.Media.Control;

namespace TaskbarLyrics.App;

internal sealed class QqMusicCurrentSongReader(TimeProvider? timeProvider = null)
{
    internal static QqMusicCurrentSongReader Shared { get; } = new();
    private static readonly TimeSpan DiscoveryInterval = TimeSpan.FromSeconds(1);
    private const int MaximumModuleBytes = 32 * 1024 * 1024;

    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly byte[] _header = new byte[512];
    private readonly byte[] _id = new byte[sizeof(long)];
    private readonly byte[] _low = new byte[sizeof(uint)];
    private PlayerTarget? _target;
    private ModuleImage? _image;
    private long? _lastDiscovery;
    private string _lastStatus = "NotProbed";
    private string? _lastIdSlot;

    internal PlayerModuleDiagnostics GetDiagnostics()
    {
        lock (_gate)
        {
            var layout = _target?.Layout ?? _image?.Layout;
            var fingerprint = layout is { Version: { ImageSize: > 0 } version }
                ? $"0x{version.TimeStamp:X8}/0x{version.ImageSize:X}"
                : null;
            return new PlayerModuleDiagnostics(
                "QQMusic.dll",
                _lastStatus,
                fingerprint,
                IdSlot: _lastIdSlot);
        }
    }

    internal static bool CanUseRestoredId(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo()?.PlaybackStatus is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened or
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped or
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;

    // Call on a background worker because discovery reads the module image.
    internal long? Read(bool canUseRestoredId, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Environment.Is64BitProcess)
            {
                _lastStatus = "UnsupportedArch";
                _lastIdSlot = null;
                return null;
            }

            if (_target is not { } target || !TryOpenTarget(target, out var process))
            {
                var now = _clock.GetTimestamp();
                if (_lastDiscovery is { } previous && _clock.GetElapsedTime(previous, now) < DiscoveryInterval)
                    return null;

                _lastDiscovery = now;
                _target = Discover(cancellationToken);
                if (_target is not { } discovered) return null;
                if (!TryOpenTarget(discovered, out process))
                {
                    _lastStatus = "HeaderMismatch";
                    _lastIdSlot = null;
                    return null;
                }
                target = discovered;
            }

            using (process)
            {
                var songId = ReadSongId(process, target, canUseRestoredId, out var idSlot);
                if (songId.HasValue && ReadSongId(process, target, canUseRestoredId, out _) == songId)
                {
                    _lastStatus = "Ready";
                    _lastIdSlot = idSlot;
                    return songId;
                }

                _lastStatus = "ReadFailed";
                _lastIdSlot = null;
                return null;
            }
        }
    }

    private PlayerTarget? Discover(CancellationToken cancellationToken)
    {
        var processes = Process.GetProcessesByName("QQMusic");
        try
        {
            using var current = Process.GetCurrentProcess();
            var sessionId = current.SessionId;
            var candidates = processes.Where(process => process.SessionId == sessionId).Take(2).ToArray();
            if (candidates.Length != 1)
            {
                _lastStatus = candidates.Length == 0 ? "ProcessNotFound" : "AmbiguousProcess";
                _lastIdSlot = null;
                return null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var player = candidates[0];
            var module = player.Modules.Cast<ProcessModule>().FirstOrDefault(candidate =>
                candidate.ModuleName.Equals("QQMusic.dll", StringComparison.OrdinalIgnoreCase));
            if (module is null)
            {
                _lastStatus = "ModuleNotFound";
                _lastIdSlot = null;
                return null;
            }
            if (ReadLayout(module.FileName, cancellationToken) is not { } layout)
            {
                _lastStatus = "LayoutMismatch";
                _lastIdSlot = null;
                return null;
            }
            if (module.ModuleMemorySize != layout.Version.ImageSize)
            {
                _lastStatus = "HeaderMismatch";
                _lastIdSlot = null;
                return null;
            }

            return new(player.Id, module.BaseAddress.ToInt64(), layout);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
                                   InvalidOperationException or BadImageFormatException)
        {
            _lastStatus = "ReadFailed";
            _lastIdSlot = null;
            return null;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private QqMusicModuleLayout? ReadLayout(string path, CancellationToken cancellationToken)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is <= 0 or > MaximumModuleBytes) return null;
        var length = file.Length;
        var modified = file.LastWriteTimeUtc;
        if (_image is { } cached && cached.Path == path && cached.Length == length && cached.ModifiedUtc == modified)
            return cached.Layout;

        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length != length) return null;
        var layout = QqMusicModuleLayout.Resolve(stream, cancellationToken);
        if (stream.Length != length || File.GetLastWriteTimeUtc(path) != modified) return null;
        _image = new(path, length, modified, layout);
        return layout;
    }

    private bool TryOpenTarget(PlayerTarget target, out SafeProcessHandle process)
    {
        process = PlayerProcessMemory.OpenRead(target.ProcessId);
        if (!process.IsInvalid && PlayerProcessMemory.TryRead(process, target.BaseAddress, _header) &&
            target.Layout.MatchesLoadedHeader(_header)) return true;

        process.Dispose();
        return false;
    }

    private long? ReadSongId(SafeProcessHandle process, PlayerTarget target, bool canUseRestoredId, out string? idSlot)
    {
        idSlot = null;
        if (!PlayerProcessMemory.TryRead(process, target.BaseAddress + target.Layout.PlayingIdRva, _id)) return null;
        var playingId = BinaryPrimitives.ReadInt64LittleEndian(_id);
        long restoredId = 0;
        if (playingId == 0 && canUseRestoredId)
        {
            if (!PlayerProcessMemory.TryRead(process, target.BaseAddress + target.Layout.RestoredIdRva, _id)) return null;
            restoredId = BinaryPrimitives.ReadInt64LittleEndian(_id);
        }

        if (!PlayerProcessMemory.TryRead(process, target.BaseAddress + target.Layout.LowIdRva, _low)) return null;
        var selected = SelectSongId(playingId, restoredId, BinaryPrimitives.ReadUInt32LittleEndian(_low), canUseRestoredId);
        if (selected.HasValue)
        {
            idSlot = playingId == 0 && canUseRestoredId ? "Restored" : "Playing";
        }
        return selected;
    }

    internal static long? SelectSongId(long playingId, long restoredId, uint lowId, bool canUseRestoredId)
    {
        var candidate = playingId == 0 && canUseRestoredId ? restoredId : playingId;
        return candidate > 0 && lowId != 0 && unchecked((uint)candidate) == lowId ? candidate : null;
    }

    private readonly record struct PlayerTarget(int ProcessId, long BaseAddress, QqMusicModuleLayout Layout);
    private sealed record ModuleImage(string Path, long Length, DateTime ModifiedUtc, QqMusicModuleLayout? Layout);
}
