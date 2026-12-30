using System.Windows;
using System.Windows.Input;
using TaskbarLyrics.Core.Utilities;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace TaskbarLyrics.App;

public partial class LyricsControlPanelWindow
{
    private CancellationTokenSource? _playRequest;
    private (string Player, QueueSong Song)? _pendingPlay;
    internal Func<PlaybackQueue, QueueSong, bool, PlaybackQueueReader, CancellationToken, Task<PlayResult>>
        SendQueuePlay
    { get; set; } = QueuePlayback.SendAsync;

    private void SelectQueueRow(QueueSong song)
    {
        ++_scrollRevision;
        QueueList.SelectedItem = _selectedSong = song;
    }

    private bool HandleQueueKey(KeyEventArgs e)
    {
        if (QueueCard.Visibility != Visibility.Visible || QueueBody.Visibility != Visibility.Visible || _songMenu?.IsOpen == true) return false;
        var filter = QueueFilter.IsKeyboardFocusWithin;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            if (SearchBox.Visibility != Visibility.Visible) OnSearchQueue(this, new RoutedEventArgs());
            QueueFilter.Focus();
            QueueFilter.SelectAll();
            return true;
        }
        if (!filter && !QueueList.IsKeyboardFocusWithin) return false;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C && !filter &&
            QueueList.SelectedItem is QueueSong selected) { CopyQueueSong(selected); return true; }
        if (Keyboard.Modifiers != ModifierKeys.None ||
            (filter && e.Key is not (Key.Enter or Key.Up or Key.Down))) return false;
        if (e.Key == Key.Space)
        {
            if (!e.IsRepeat && PlayButton.IsEnabled) _execute(MediaHotkeyAction.TogglePlayPause);
            return true;
        }
        return NavigateQueue(e.Key, e.IsRepeat);
    }

    internal bool NavigateQueue(Key key, bool repeat = false)
    {
        if (_queue is not { } queue || QueueList.Items.Count == 0) return false;
        if (key == Key.Enter)
        {
            if (!repeat && QueueList.SelectedItem is QueueSong song) PlayQueueSong(queue, song);
            return true;
        }
        int index = QueueList.SelectedIndex;
        int next = key switch
        {
            Key.Up => index - 1,
            Key.Down => index + 1,
            Key.PageUp => index - _visibleRows,
            Key.PageDown => index + _visibleRows,
            Key.Home => 0,
            Key.End => QueueList.Items.Count - 1,
            _ => int.MinValue
        };
        if (next == int.MinValue) return false;
        var target = (QueueSong)QueueList.Items[Math.Clamp(next, 0, QueueList.Items.Count - 1)];
        SelectQueueRow(target);
        QueueList.ScrollIntoView(target);
        return true;
    }

    private void UpdateQueuePlayStatus()
    {
        bool busy = _pendingPlay != null;
        bool adjacent = _queueTrack?.SourceApp == "QQMusic";
        QueuePlayStatus.Visibility = busy || adjacent ? Visibility.Visible : Visibility.Collapsed;
        QueuePlayStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,
            busy ? "TranslationAccent" : "PanelSubtle");
        QueuePlayStatus.Text = Text.T(busy ? "UI_QueueSwitching" : "UI_QueueAdjacentHint");
    }

    private void PlayQueueSong(PlaybackQueue queue, QueueSong song)
    {
        if (_disposed || _queueActionRunning || _queueTrack?.SourceApp != queue.Source ||
            _pendingPlay == (queue.Source, song)) return;
        _playRequest?.Cancel();
        var request = _playRequest = new CancellationTokenSource();
        _pendingPlay = (queue.Source, song);
        UpdateQueuePlayStatus();
        TaskObserver.Observe(PlayQueueSongAsync(queue, song, request), "play queue song");
    }

    private async Task PlayQueueSongAsync(PlaybackQueue queue, QueueSong song, CancellationTokenSource request)
    {
        var token = request.Token;
        var result = PlayResult.Unavailable;
        try
        {
            var before = _queueTrack;
            var current = QueuePlayback.Matches(queue, song, before);
            result = await Task.Run(() => SendQueuePlay(queue, song, current, _queueReader, token), token);
            if (result == PlayResult.Sent)
            {
                result = PlayResult.Unconfirmed;
                for (var attempt = 0; attempt < 40; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    if (_playing && QueuePlayback.Matches(queue, song, _queueTrack, dispatched: _queueTrack != before))
                    {
                        _verifiedSong = song;
                        if (_queueOpen && _queue is { } snapshot && snapshot.Source == queue.Source)
                            PresentQueue(snapshot, _queueTrack);
                        result = PlayResult.Confirmed;
                        break;
                    }
                    await Task.Delay(200, token);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Log.Debug($"Queue playback failed: {ex.GetType().Name}"); }
        finally
        {
            if (_playRequest == request)
            {
                _playRequest = null;
                _pendingPlay = null;
                UpdateQueuePlayStatus();
            }
            request.Dispose();
        }
        if (token.IsCancellationRequested || _disposed) return;
        Log.Diagnostic("QUEUE_PLAY", $"Player={queue.Source} Row={song.Number} Result={result}");
        if (result == PlayResult.Changed) RefreshQueue();
        if (result != PlayResult.Confirmed && System.Windows.Application.Current is App app)
        {
            var key = result switch
            {
                PlayResult.Changed => "UI_QueueChanged",
                PlayResult.Unconfirmed => "UI_QueuePlayPending",
                PlayResult.BridgeOffline => "UI_QueueBridgeOffline",
                PlayResult.AdjacentOnly => "UI_QueueAdjacentOnly",
                PlayResult.Shuffle => "UI_QueueShuffle",
                _ => "UI_QueuePlayFailed"
            };
            _ = app.Dispatcher.BeginInvoke(new Action(() => app.ReportQueueAction(Text.T(key))));
        }
    }
}
