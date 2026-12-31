using System.IO;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

// Owned by one open rail. A session change disposes this controller, including pending confirmations.
internal sealed class PlaybackQueueController(IPlaybackQueueCapability capability, PlayerExtensionContext context) : IDisposable
{
    internal IPlaybackQueueCapability? Capability { get; private set; } = capability;
    private PlayerExtensionContext _context = context;
    private CancellationTokenSource? _read;
    private CancellationTokenSource? _command;
    private bool _readingCommandResult;
    private bool _disposed;
    private IDisposable? _watch;
    private DispatcherTimer? _poll;
    private int _watchVersion;
    private bool _menuOpen;
    private bool _pending;
    private bool _retrying;

    internal QueueSnapshot? Snapshot { get; private set; }
    internal string? Status { get; private set; } = "UI_QueueLoading";
    internal bool Busy => _command is not null || _readingCommandResult;
    internal event Action<string?>? FeedbackChanged;
    internal event Action? Changed;
    internal event Action? Closed;

    // Called only after the owned window is visible. A cached reader never keeps a subscription.
    internal void StartMonitoring(Dispatcher dispatcher)
    {
        if (_disposed || _poll is not null) return;
        _poll = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        _poll.Tick += OnPoll;
        TryWatch();
        RequestRefresh();
    }

    private void TryWatch()
    {
        if (_poll is null || Capability is not { } reader) return;
        var dispatcher = _poll.Dispatcher;
        var version = ++_watchVersion;
        void Notify(bool failed) => dispatcher.InvokeAsync(() =>
        {
            if (_disposed || version != _watchVersion) return;
            if (failed)
            {
                StopWatching();
                _poll?.Start();
            }
            RequestRefresh();
        }, DispatcherPriority.Background);

        try { _watch = reader.Watch(() => Notify(false), () => Notify(true)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.ComponentModel.Win32Exception or System.Security.SecurityException)
        {
            Log.Debug($"Playback queue notifications unavailable: {ex.GetType().Name}");
        }
        if (_watch is null) _poll.Start();
        else _poll.Stop();
    }

    private void StopWatching()
    {
        ++_watchVersion;
        _watch?.Dispose();
        _watch = null;
    }

    private void OnPoll(object? sender, EventArgs e)
    {
        if (_watch is null) TryWatch();
        else _poll?.Stop();
        RequestRefresh();
    }

    internal void SetMenuOpen(bool open)
    {
        _menuOpen = open;
        if (!open && _pending) RequestRefresh();
    }

    private void RequestRefresh()
    {
        if (_disposed) return;
        if (_menuOpen || Busy || _read is not null)
        {
            _pending = true;
            return;
        }
        TaskObserver.Observe(RefreshAsync(), "refresh playback queue");
    }

    internal void Update(PlayerExtensionContext next)
    {
        var refresh = _context.Track != next.Track || _context.Order != next.Order ||
            _context.NativeTrackId != next.NativeTrackId || _context.IsPlaying != next.IsPlaying || _context.CanSeek != next.CanSeek;
        _context = next;
        if (!refresh || _poll is null) return;
        if (!Busy) CancelRead();
        RequestRefresh();
    }

    internal Task RefreshAsync() => RefreshAsync(afterCommand: false);

    private async Task RefreshAsync(bool afterCommand)
    {
        if (_disposed || _command is not null || _read is not null || Capability is not { } reader) return;
        _pending = false;
        using var read = new CancellationTokenSource();
        _read = read;
        _readingCommandResult = afterCommand;
        var source = _context;
        QueueSnapshot? result = null;
        try
        {
            result = await Task.Run(() => reader.ReadAsync(source, read.Token), read.Token);
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { return; }
        catch (Exception ex) { Log.Debug($"Playback queue read failed: {ex.GetType().Name}"); }
        finally
        {
            if (_read == read)
            {
                _read = null;
                _readingCommandResult = false;
            }
        }
        if (_disposed || read.IsCancellationRequested) return;
        if (_menuOpen && !afterCommand)
        {
            _pending = true;
            return;
        }
        ApplyRead(result?.Queue.Source == source.Track?.SourceApp ? result : null, afterCommand);
        if (_pending) RequestRefresh();
    }

    private void ApplyRead(QueueSnapshot? result, bool afterCommand)
    {
        // An atomic replace or an uncommitted SQLite write can leave a short gap.
        var retry = result is null && !_retrying && _watch is not null;
        _retrying = retry;
        if (retry) _poll?.Start();
        else if (_watch is not null) _poll?.Stop();
        // Preserve the snapshot identity held by menus and avoid rebuilding every row on an idle tick.
        if (Status is null && result is not null && Snapshot?.Matches(result) == true) return;
        // The player may still be replacing its file. Keep the last list read-only for one tick.
        Snapshot = (afterCommand || retry) && result is null && Snapshot is { } last
            ? new QueueSnapshot(last.Queue, -1, Limit: QueuePlayLimit.Refreshing)
            : result;
        Status = Snapshot is null ? "UI_QueueMissing" : null;
        Changed?.Invoke();
    }

    internal async Task ExecuteAsync(QueueSnapshot expected, QueueSong song, bool remove)
    {
        if (_disposed || Busy || Capability is not { } actions || !ReferenceEquals(Snapshot, expected) ||
            !expected.Queue.Songs.Contains(song) || !(remove ? expected.CanRemove(song) : expected.CanPlay(song))) return;
        CancelRead();
        var source = _context;
        using var command = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        _command = command;
        FeedbackChanged?.Invoke(remove ? "UI_QueueRemoving" : "UI_QueueSwitching");
        string? feedback = remove ? "UI_QueuePending" : "UI_QueuePlayPending";
        try
        {
            if (remove)
            {
                var result = await Task.Run(() => actions.RemoveAsync(source, expected, song, command.Token), command.Token);
                feedback = result switch
                {
                    QueueActionResult.Removed => "UI_QueueRemoved",
                    QueueActionResult.Changed => "UI_QueueChanged",
                    QueueActionResult.Offline => "UI_QueueBridgeOffline",
                    _ => "UI_QueuePending"
                };
            }
            else
            {
                var result = await Task.Run(() => actions.PlayAsync(source, expected, song, command.Token), command.Token);
                feedback = result switch
                {
                    PlayResult.Confirmed => null,
                    PlayResult.Changed => "UI_QueueChanged",
                    PlayResult.Unconfirmed => "UI_QueuePlayPending",
                    PlayResult.Shuffle => "UI_QueueShuffle",
                    PlayResult.AdjacentOnly => "UI_QueueAdjacentOnly",
                    PlayResult.BridgeOffline => "UI_QueueBridgeOffline",
                    _ => "UI_QueuePlayFailed"
                };
            }
        }
        catch (OperationCanceledException) when (command.IsCancellationRequested) { }
        catch (Exception e) { Log.Debug($"Playback queue command failed: {e.GetType().Name}"); }
        finally { _command = null; }
        if (_disposed) return;
        FeedbackChanged?.Invoke(feedback);
        await RefreshAsync(afterCommand: true);
    }

    private void CancelRead()
    {
        var read = _read;
        _read = null;
        _readingCommandResult = false;
        read?.Cancel();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatching();
        if (_poll is not null)
        {
            _poll.Stop();
            _poll.Tick -= OnPoll;
            _poll = null;
        }
        CancelRead();
        _command?.Cancel();
        Snapshot = null;
        Capability = null;
        Closed?.Invoke();
        FeedbackChanged = null;
        Changed = null;
        Closed = null;
    }
}
