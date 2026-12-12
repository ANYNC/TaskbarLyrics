using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TaskbarLyrics.App;

internal readonly record struct KugouTimelineSample(TimeSpan Position, TimeSpan Duration)
{
    internal uint? MixSongId { get; init; }
    internal const int MaximumDurationSeconds = 86_400;

    internal static bool NeedsSupplement(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated) =>
        start < TimeSpan.Zero || end <= start || end.TotalSeconds > MaximumDurationSeconds ||
        position < start || position > end || updated <= DateTimeOffset.UnixEpoch;

    internal static KugouTimelineSample? Create(double positionSeconds, double durationSeconds)
    {
        if (!double.IsFinite(positionSeconds) || positionSeconds < 0 || positionSeconds > MaximumDurationSeconds ||
            !double.IsFinite(durationSeconds) || durationSeconds < 0 || durationSeconds > MaximumDurationSeconds ||
            (durationSeconds > 0 && positionSeconds > durationSeconds + 2)) return null;

        if (durationSeconds > 0) positionSeconds = Math.Min(positionSeconds, durationSeconds);
        return new(TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(durationSeconds));
    }
}

internal readonly record struct KugouModuleBuild(uint Timestamp, int ImageSize);

// Build profiles from AF Media Bar (MIT). See Assets/ThirdParty/AF-Media-Bar.txt.
internal sealed record KugouTimelineLayout(int PositionOffset, int DurationOffset, int[] DurationChain, int DurationUnitsPerSecond,
    int? MixSongIdOffsetFromDuration = null)
{
    private static readonly KugouTimelineLayout Build27972 = new(0x3929D8, 0x023C9B68, [0x70, 0x30, 0, 0x24], 1);
    private static readonly KugouTimelineLayout Build27974 = Build27972 with { DurationOffset = 0x023C7B68 };
    private static readonly KugouTimelineLayout Build28014 = new(0x3949F8, 0x024363D8, [0x30, 0x118], 1000, 0x10);

    internal static KugouTimelineLayout? Match(KugouModuleBuild player, KugouModuleBuild host,
        Version playerVersion, Version hostVersion)
    {
        if (player == new KugouModuleBuild(0x6AC9EC86, 4_587_520) &&
            host == new KugouModuleBuild(0x6AE2B74C, 39_858_176)) return Build28014;
        if (playerVersion != new Version(1, 2, 0, 519)) return null;
        if (hostVersion == new Version(20, 1, 51, 27972)) return Build27972;
        return hostVersion == new Version(20, 1, 51, 27974) ? Build27974 : null;
    }
}

internal sealed class KugouTimelineReader : IDisposable
{
    private readonly object _gate = new();
    private Reader? _reader;
    private long _nextDiscoveryMilliseconds;
    private bool _disposed;

    internal Task<KugouTimelineSample?> ReadAsync(string title, string artist, TimeSpan nativeDuration,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed || !Environment.Is64BitProcess || title.Length == 0) return null;
            if (_reader?.Read(title, artist, nativeDuration) is { } sample) return sample;
            CloseReader();
            var now = Environment.TickCount64;
            if (now < _nextDiscoveryMilliseconds) return null;
            _nextDiscoveryMilliseconds = now + 1000;
            try { return Discover(title, artist, nativeDuration, cancellationToken); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or UnauthorizedAccessException) { return null; }
        }
    }, cancellationToken);

    private KugouTimelineSample? Discover(string title, string artist, TimeSpan nativeDuration, CancellationToken cancellationToken)
    {
        using var current = Process.GetCurrentProcess();
        var sessionId = current.SessionId;
        var processes = KugouPlayerWindow.GetProcesses();
        Reader? matched = null;
        KugouTimelineSample? sample = null;
        try
        {
            foreach (var process in processes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!KugouPlayerWindow.IsInSession(process, sessionId)) continue;
                var window = KugouPlayerWindow.Find(new HashSet<int> { process.Id },
                    caption => KugouPlayerWindow.MatchesTrack(caption, title, artist));
                if (window == 0) continue;

                var candidate = Reader.TryOpen(process, window);
                if (candidate?.Read(title, artist, nativeDuration) is not { } reading)
                {
                    candidate?.Dispose();
                    continue;
                }

                if (matched is not null)
                {
                    candidate.Dispose();
                    return null;
                }

                matched = candidate;
                sample = reading;
            }

            _reader = matched;
            matched = null;
            return sample;
        }
        finally
        {
            matched?.Dispose();
            foreach (var process in processes) process.Dispose();
        }
    }

    internal void Reset()
    {
        lock (_gate)
        {
            CloseReader();
            _nextDiscoveryMilliseconds = 0;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            CloseReader();
        }
    }

    private void CloseReader()
    {
        _reader?.Dispose();
        _reader = null;
    }

    private sealed class Reader(SafeProcessHandle handle, int pid, nint window,
        nint positionBase, nint durationBase, KugouTimelineLayout layout) : IDisposable
    {
        internal static Reader? TryOpen(Process process, nint window)
        {
            SafeProcessHandle? handle = null;
            try
            {
                // Read-only handle. Module discovery is restricted to the matched player process.
                const uint processVmRead = 0x0010;
                handle = OpenProcess(processVmRead, false, process.Id);
                if (handle.IsInvalid) return null;
                var modules = process.Modules.Cast<ProcessModule>().ToArray();
                var player = modules.FirstOrDefault(module => module.ModuleName.Equals("kgplayer.dll", StringComparison.OrdinalIgnoreCase));
                var host = modules.FirstOrDefault(module => module.ModuleName.Equals("kugou.dll", StringComparison.OrdinalIgnoreCase));
                if (player is null || host is null || !TryReadBuild(handle, player, out var playerBuild) ||
                    !TryReadBuild(handle, host, out var hostBuild)) return null;

                var layout = KugouTimelineLayout.Match(playerBuild, hostBuild, VersionOf(player), VersionOf(host));
                if (layout is null || layout.PositionOffset > player.ModuleMemorySize - sizeof(long) ||
                    layout.DurationOffset > host.ModuleMemorySize - sizeof(long)) return null;

                var reader = new Reader(handle, process.Id, window, player.BaseAddress, host.BaseAddress, layout);
                handle = null;
                return reader;
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or IOException)
            {
                return null;
            }
            finally { handle?.Dispose(); }
        }

        internal KugouTimelineSample? Read(string title, string artist, TimeSpan nativeDuration)
        {
            var before = KugouPlayerWindow.ReadCaption(window, pid);
            if (!KugouPlayerWindow.MatchesTrack(before, title, artist) ||
                !TryReadInt64(handle, positionBase + layout.PositionOffset, out var positionBits)) return null;

            var durationAddress = ResolveDurationAddress();
            var durationUnits = durationAddress != 0 && TryReadInt32(handle, durationAddress, out var units) ? units : 0;
            var duration = nativeDuration > TimeSpan.Zero ? nativeDuration.TotalSeconds :
                (double)Math.Max(durationUnits, 0) / layout.DurationUnitsPerSecond;
            var mixSongId = ReadMixSongId(durationAddress, durationUnits);
            if (!string.Equals(before, KugouPlayerWindow.ReadCaption(window, pid), StringComparison.Ordinal)) return null;
            return KugouTimelineSample.Create(BitConverter.Int64BitsToDouble(positionBits), duration) is { } sample
                ? sample with { MixSongId = mixSongId }
                : null;
        }

        private uint? ReadMixSongId(nint durationAddress, int durationUnits)
        {
            if (layout.MixSongIdOffsetFromDuration is not { } idOffset || durationAddress == 0 ||
                durationUnits <= 0 || (double)durationUnits / layout.DurationUnitsPerSecond > KugouTimelineSample.MaximumDurationSeconds)
                return null;

            // The active track can change while SMTC and the main window are updating independently.
            var address = durationAddress + idOffset;
            return TryReadInt32(handle, address, out var value) && value != 0 &&
                   durationAddress == ResolveDurationAddress() && TryReadInt32(handle, address, out var confirmed) && confirmed == value
                ? unchecked((uint)value) : null;
        }

        private nint ResolveDurationAddress()
        {
            var address = durationBase + layout.DurationOffset;
            foreach (var offset in layout.DurationChain)
            {
                if (!TryReadInt64(handle, address, out var pointer) || pointer <= 0) return 0;
                address = (nint)pointer + offset;
            }

            return address;
        }

        private static bool TryReadBuild(SafeProcessHandle handle, ProcessModule module, out KugouModuleBuild build)
        {
            build = default;
            var imageBase = module.BaseAddress;
            if (!TryReadInt32(handle, imageBase, out var mz) || (mz & 0xFFFF) != 0x5A4D ||
                !TryReadInt32(handle, imageBase + 0x3C, out var peOffset) ||
                peOffset < 0x40 || peOffset > module.ModuleMemorySize - 0x54) return false;

            var pe = imageBase + peOffset;
            if (!TryReadInt32(handle, pe, out var signature) || signature != 0x4550 ||
                !TryReadInt32(handle, pe + 0x18, out var magic) || (magic & 0xFFFF) != 0x20B ||
                !TryReadInt32(handle, pe + 8, out var timestamp) ||
                !TryReadInt32(handle, pe + 0x50, out var imageSize) || imageSize != module.ModuleMemorySize) return false;

            build = new(unchecked((uint)timestamp), imageSize);
            return true;
        }

        private static Version VersionOf(ProcessModule module)
        {
            var version = module.FileVersionInfo;
            return new(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart, version.FilePrivatePart);
        }

        public void Dispose() => handle.Dispose();
    }

    private static bool TryReadInt64(SafeProcessHandle handle, nint address, out long value) =>
        ReadProcessMemory(handle, address, out value, sizeof(long), out var read) && read == sizeof(long);

    private static bool TryReadInt32(SafeProcessHandle handle, nint address, out int value) =>
        ReadProcessMemory(handle, address, out value, sizeof(int), out var read) && read == sizeof(int);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, int processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle handle, nint address, out long value, nuint size, out nuint read);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(SafeProcessHandle handle, nint address, out int value, nuint size, out nuint read);
}
