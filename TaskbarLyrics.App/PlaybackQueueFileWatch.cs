using System.IO;

namespace TaskbarLyrics.App;

// Listen to the directory so replacing or temporarily deleting the file does not detach us.
// File callbacks only signal a change. The controller owns reads and UI dispatch.
internal sealed class PlaybackQueueFileWatch : IDisposable
{
    private readonly FileSystemWatcher _files;
    private readonly TimeProvider _clock;
    private readonly long _started;
    private readonly ITimer _debounce;
    private readonly ITimer _verification;
    private readonly Action _changed;
    private readonly Action _failed;
    private readonly Action _markDirty;
    private readonly object _gate = new();
    private readonly int _quietMs;
    private long? _first;
    private long _due;
    private long _nextAllowed;
    private bool _disposed;

    internal PlaybackQueueFileWatch(string path, bool sqlite, Action changed, Action failed,
        Action markDirty, TimeProvider clock)
    {
        _clock = clock;
        _started = clock.GetTimestamp();
        _changed = changed;
        _failed = failed;
        _markDirty = markDirty;
        _quietMs = sqlite ? 500 : 250;
        var name = Path.GetFileName(path);
        _files = new FileSystemWatcher(Path.GetDirectoryName(path)!, name)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        if (sqlite)
        {
            _files.Filters.Add(name + "-wal");
            _files.Filters.Add(name + "-journal");
        }
        var verify = PlaybackQueueCache.VerificationInterval;
        // NetEase also checks plugin availability halfway between full verifications.
        var period = sqlite ? verify : verify / 2;
        var ticks = 0;
        _debounce = clock.CreateTimer(Flush, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _verification = clock.CreateTimer(_ =>
        {
            if (sqlite || Interlocked.Increment(ref ticks) % 2 == 0) _markDirty();
            _changed();
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            _files.Changed += OnChange;
            _files.Created += OnChange;
            _files.Deleted += OnChange;
            _files.Renamed += OnChange;
            _files.Error += OnError;
            _files.EnableRaisingEvents = true;
            _verification.Change(period, period);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var now = (long)_clock.GetElapsedTime(_started).TotalMilliseconds;
            // Mark the cached list immediately, even if the window closes before the debounce fires.
            _markDirty();
            if (_first.HasValue && now >= _due) return;
            _first ??= now;
            // Coalesce bursts, but keep making progress during continuous writes.
            _due = Math.Max(_nextAllowed, Math.Min(now + _quietMs, _first.Value + 2000));
            _debounce.Change(TimeSpan.FromMilliseconds(Math.Max(0, _due - now)), Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush(object? state)
    {
        lock (_gate)
        {
            if (_disposed || _first is null) return;
            var now = (long)_clock.GetElapsedTime(_started).TotalMilliseconds;
            if (now < _due)
            {
                _debounce.Change(TimeSpan.FromMilliseconds(_due - now), Timeout.InfiniteTimeSpan);
                return;
            }
            _first = null;
            _nextAllowed = now + (_quietMs * 2);
        }
        _changed();
    }

    private void OnError(object sender, ErrorEventArgs e)
    {
        _markDirty();
        _failed();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _files.Dispose();
        _debounce.Dispose();
        _verification.Dispose();
    }
}
