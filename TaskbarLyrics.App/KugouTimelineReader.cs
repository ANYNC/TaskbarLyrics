using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace TaskbarLyrics.App;

internal readonly record struct KugouTimelineSample(TimeSpan? Position, TimeSpan Duration, uint? MixSongId)
{
    internal const int MaximumDurationSeconds = 86_400;

    internal static bool NeedsSupplement(TimeSpan start, TimeSpan end, TimeSpan position, DateTimeOffset updated) =>
        start < TimeSpan.Zero || end <= start || end.TotalSeconds > MaximumDurationSeconds ||
        position < start || position > end || updated <= DateTimeOffset.UnixEpoch;
}

internal readonly record struct KugouPlaybackFile(string Hash, string Title, TimeSpan? Position, DateTime WrittenAtUtc)
{
    private const string TrackSeparator = " - ";
    private static readonly char[] ArtistSeparators = [',', '、', '，', '/'];

    internal static KugouPlaybackFile? Read(string path, long length, DateTime writtenAtUtc)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length != length || length is <= 0 or > 1024 * 1024) return null;
        using var reader = new StreamReader(file, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
        var inPlaybackState = false;
        string? hash = null;
        string? title = null;
        TimeSpan? position = null;
        var positionSeen = false;
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.AsSpan().Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                inPlaybackState = line.Equals("[PlaybackState]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            var separator = line.IndexOf('=');
            if (!inPlaybackState || separator <= 0) continue;
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (key.Equals("LastPlayingSongHash", StringComparison.OrdinalIgnoreCase))
            {
                if (hash is not null || value.Length != 32) return null;
                hash = value.ToString();
                if (!hash.All(Uri.IsHexDigit)) return null;
            }
            else if (key.Equals("LastPlayingTitleName", StringComparison.OrdinalIgnoreCase))
            {
                if (title is not null || value.IsEmpty) return null;
                title = value.ToString();
            }
            else if (key.Equals("LastPlayingSongPos", StringComparison.OrdinalIgnoreCase))
            {
                if (positionSeen) return null;
                positionSeen = true;
                if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds) &&
                    milliseconds <= KugouTimelineSample.MaximumDurationSeconds * 1000L)
                    position = TimeSpan.FromMilliseconds(milliseconds);
            }
        }

        return hash is not null && title is not null && file.Length == length && File.GetLastWriteTimeUtc(path) == writtenAtUtc
            ? new(hash.ToUpperInvariant(), title, position, writtenAtUtc)
            : null;
    }

    internal static bool MatchesTrack(string caption, string title, string artist)
    {
        if (title.Length == 0) return false;
        if (artist.Length == 0) return caption.Equals(title, StringComparison.OrdinalIgnoreCase);

        var suffix = TrackSeparator + title;
        return caption.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && MatchesArtist(caption[..^suffix.Length], artist);
    }

    internal static bool MatchesArtist(string artist, string expected)
    {
        var artists = artist.Split(ArtistSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var expectedArtists = expected.Split(ArtistSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return artists.Length > 0 && expectedArtists.Length > 0 &&
               (artists.SequenceEqual(expectedArtists, StringComparer.OrdinalIgnoreCase) ||
                (expectedArtists.Length == 1 && artists[0].Equals(expectedArtists[0], StringComparison.OrdinalIgnoreCase)));
    }
}

internal sealed class KugouTimelineReader(string profileDirectory, TimeProvider? clock = null) : IDisposable
{
    private static readonly TimeSpan MaximumCheckpointAge = TimeSpan.FromSeconds(40);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _settingsPath = Path.Combine(profileDirectory, "KuGou.ini");
    private readonly string _catalogPath = Path.Combine(profileDirectory, "KGMusicV3.db");
    private readonly object _gate = new();
    private (long Length, KugouPlaybackFile State)? _file;
    private (string Hash, string Title, string Artist, DateTime Modified, long CheckedAt, KugouCatalogTrack? Track)? _catalog;
    private (string Hash, TimeSpan Checkpoint, TimeSpan Position, long MeasuredAt, bool IsPlaying)? _position;
    private bool _disposed;

    internal static KugouTimelineReader CreateDefault() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8"));

    internal Task<KugouTimelineSample?> ReadAsync(string title, string artist, TimeSpan nativeDuration, bool isPlaying,
        CancellationToken cancellationToken) => Task.Run(() =>
    {
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _disposed ? null : Read(title.Trim(), artist.Trim(), nativeDuration, isPlaying, cancellationToken);
        }
    }, cancellationToken);

    private KugouTimelineSample? Read(string title, string artist, TimeSpan nativeDuration, bool isPlaying,
        CancellationToken cancellationToken)
    {
        try
        {
            if (ReadPlaybackFile() is not { } state) return null;
            if (!KugouPlaybackFile.MatchesTrack(state.Title, title, artist))
            {
                _position = null;
                return null;
            }
            var track = FindCatalogTrack(state, title, artist, cancellationToken);
            if (File.GetLastWriteTimeUtc(_settingsPath) != state.WrittenAtUtc) return null;

            var duration = track?.Duration ?? TimeSpan.Zero;
            if (nativeDuration > TimeSpan.Zero)
            {
                if (duration > TimeSpan.Zero && (duration - nativeDuration).Duration() > TimeSpan.FromSeconds(2)) return null;
                duration = nativeDuration;
            }

            var position = ReadPosition(state, duration, isPlaying);
            return position.HasValue || track.HasValue ? new(position, duration, track?.MixSongId) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private KugouPlaybackFile? ReadPlaybackFile()
    {
        var file = new FileInfo(_settingsPath);
        if (!file.Exists) return null;
        if (_file is { } cached && cached.Length == file.Length && cached.State.WrittenAtUtc == file.LastWriteTimeUtc)
            return cached.State;

        var state = KugouPlaybackFile.Read(_settingsPath, file.Length, file.LastWriteTimeUtc);
        _file = state is { } valid ? (file.Length, valid) : null;
        return state;
    }

    private KugouCatalogTrack? FindCatalogTrack(KugouPlaybackFile state, string title, string artist, CancellationToken cancellationToken)
    {
        var modified = File.GetLastWriteTimeUtc(_catalogPath);
        var now = _clock.GetTimestamp();
        if (_catalog is { } cached && cached.Hash == state.Hash && cached.Title == title && cached.Artist == artist &&
            ((cached.Track.HasValue && cached.Modified == modified) || _clock.GetElapsedTime(cached.CheckedAt, now) < TimeSpan.FromSeconds(1)))
            return cached.Track;

        KugouCatalogTrack? track;
        try { track = KugouTrackCatalog.Find(_catalogPath, state, title, artist, cancellationToken); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or SqliteException)
        {
            track = null;
        }
        _catalog = (state.Hash, title, artist, modified, now, track);
        return track;
    }

    private TimeSpan? ReadPosition(KugouPlaybackFile state, TimeSpan duration, bool isPlaying)
    {
        if (state.Position is not { } checkpoint ||
            (duration > TimeSpan.Zero && checkpoint > duration + TimeSpan.FromSeconds(2))) return null;

        var now = _clock.GetTimestamp();
        var position = checkpoint;
        if (_position is { } previous && previous.Hash == state.Hash && previous.Checkpoint == checkpoint)
        {
            position = previous.Position;
            if (previous.IsPlaying) position += _clock.GetElapsedTime(previous.MeasuredAt, now);
        }
        else if (isPlaying)
        {
            var age = _clock.GetUtcNow() - state.WrittenAtUtc;
            if (age < TimeSpan.Zero || age > MaximumCheckpointAge) return null;
            position += age;
        }

        var limit = duration > TimeSpan.Zero ? duration : TimeSpan.FromSeconds(KugouTimelineSample.MaximumDurationSeconds);
        if (position > limit) position = limit;
        _position = (state.Hash, checkpoint, position, now, isPlaying);
        return position;
    }

    internal void Reset()
    {
        lock (_gate)
        {
            _file = null;
            _catalog = null;
            _position = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Reset();
        }
    }
}
