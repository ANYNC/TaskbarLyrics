using System.IO;

namespace TaskbarLyrics.App;

internal readonly record struct PlaylistFileStamp(DateTime LastWriteTime, DateTime CreationTime, long Length)
{
    internal static PlaylistFileStamp? Read(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.LastWriteTimeUtc, file.CreationTimeUtc, file.Length) : null;
    }
}

// One display snapshot per session. The adapter may share the database lock with favorites,
// but the long-lived registry must never own the song array.
internal sealed class PlaybackQueueCache(
    Func<PlaylistFileStamp?> readStamp, Func<CancellationToken, PlaybackQueue?> load,
    TimeProvider? clock = null, object? gate = null, string? path = null, bool sqlite = false)
{
    internal static readonly TimeSpan VerificationInterval = TimeSpan.FromSeconds(60);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = gate ?? new object();
    private PlaybackQueue? _queue;
    private PlaylistFileStamp _stamp;
    private long _verifiedAt;
    private int _dirty;

    internal IDisposable? Watch(Action changed, Action failed)
    {
        if (path is null) return null;
        // A write may preserve both length and timestamps. Keep the old array for equality checks.
        return new PlaybackQueueFileWatch(path, sqlite, changed, failed, () => Interlocked.Exchange(ref _dirty, 1), _clock);
    }

    internal PlaybackQueue? Read(CancellationToken token, bool force = false)
    {
        lock (_gate)
        {
            token.ThrowIfCancellationRequested();
            var previous = _queue;
            _queue = null;
            if (readStamp() is not { } stamp) return null;
            var dirty = Interlocked.Exchange(ref _dirty, 0) != 0;
            if (!force && !dirty && previous.HasValue && stamp == _stamp &&
                _clock.GetElapsedTime(_verifiedAt) < VerificationInterval)
                return _queue = previous;

            var loaded = load(token);
            token.ThrowIfCancellationRequested();
            if (loaded is not { } current || readStamp() != stamp) return null;

            _stamp = stamp;
            _verifiedAt = _clock.GetTimestamp();
            // An unrelated database write need not rebuild rows or invalidate the plugin probe.
            return _queue = previous is { } old && old.Songs.SequenceEqual(current.Songs) ? old : current;
        }
    }

    internal void Invalidate()
    {
        lock (_gate) _queue = null;
    }
}
