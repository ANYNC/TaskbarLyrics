using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TaskbarLyrics.Core.Utilities;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using Button = System.Windows.Controls.Button;

namespace TaskbarLyrics.App;

public partial class LyricsControlPanelWindow
{
    private ContextMenu? _songMenu;
    private bool _queueActionRunning;
    private CancellationTokenSource? _queueEdit;
    private int _editFeedback;
    internal Func<PlaybackQueue, QueueSong, PlaybackQueueReader, CancellationToken,
        Task<(QueueActionResult Result, PlaybackQueue? Queue)>> RemoveQueueItem
    { get; set; } = QueueRemoval.ExecuteAsync;

    private void OnQueueMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: QueueSong song } item) return;
        if (e.ChangedButton != MouseButton.Left) { _lastPressedSong = null; e.Handled = true; return; }
        if (item.Template.FindName("SongMore", item) is Button { IsMouseOver: true } ||
            item.Template.FindName("SongPlay", item) is Button { IsMouseOver: true })
        { _lastPressedSong = null; return; }
        e.Handled = true;
        if (!CanInteract) return;
        PressQueueRow(song, e.ClickCount);
    }

    internal void PressQueueRow(QueueSong song, int count)
    {
        var activate = count == 2 && song == _lastPressedSong;
        _lastPressedSong = count == 1 ? song : null;
        SelectQueueRow(song);
        QueueList.Focus();
        if (activate && _queue is { } queue) PlayQueueSong(queue, song);
    }

    private void OnQueuePlay(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (CanInteract && sender is Button { DataContext: QueueSong song } && _queue is { } queue)
        {
            SelectQueueRow(song);
            PlayQueueSong(queue, song);
        }
    }

    private void OnQueueRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (sender is ListBoxItem { DataContext: QueueSong song } item) ShowRowMenu(song, item, true);
    }

    private void OnQueueMore(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: QueueSong song } button) ShowRowMenu(song, button, false);
    }

    private void ShowRowMenu(QueueSong song, FrameworkElement anchor, bool rightClick)
    {
        if (!CanInteract || _queueActionRunning || _queue is not { } queue) return;
        SelectQueueRow(song);
        if (_songMenu is not null) _songMenu.IsOpen = false;
        var menu = _songMenu = BuildQueueMenu(song, queue);
        menu.PlacementTarget = anchor;
        menu.Placement = rightClick ? PlacementMode.MousePoint : PlacementMode.Bottom;
        menu.Closed += (_, _) => { if (_songMenu == menu) _songMenu = null; };
        menu.IsOpen = true;
    }

    internal ContextMenu BuildQueueMenu(QueueSong song, PlaybackQueue queue)
    {
        var light = NativeWindowTheme.IsLight;
        var menu = new ContextMenu
        {
            MinWidth = 182,
            MaxWidth = 320,
            FontSize = 13,
            Padding = new Thickness(5),
            Template = (ControlTemplate)FindResource("QueuePopup"),
            Foreground = (Brush)FindResource("PanelForeground"),
            Background = new SolidColorBrush(light ? Color.FromRgb(249, 249, 250) : Color.FromRgb(44, 45, 49)),
            BorderBrush = (Brush)FindResource("PanelActionHover"),
            BorderThickness = new Thickness(1)
        };
        menu.Resources["PanelActionHover"] = FindResource("PanelActionHover");
        void Add(string label, string icon, Action action, string? hint = null, bool enabled = true)
        {
            var option = new MenuItem
            {
                Header = Text.T(label),
                Foreground = menu.Foreground,
                Style = (Style)FindResource("QueueMenuItem"),
                IsEnabled = enabled,
                ToolTip = hint is null ? null : Text.T(hint),
                Icon = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse(icon),
                    Stroke = menu.Foreground,
                    StrokeThickness = 1.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round
                }
            };
            ToolTipService.SetShowOnDisabled(option, true);
            if (enabled) option.Click += (_, _) => action();
            menu.Items.Add(option);
        }
        Add("UI_Play", "M3,1 L14,8 L3,15 Z", () => PlayQueueSong(queue, song), "UI_QueuePlayHint");
        Add("UI_QueueShowNative", "M14,7 A6,6 0 1 1 2,7 A6,6 0 1 1 14,7 M6,7 H10 M8,5 V9",
            () => LocateQueueSong(queue, song));
        Add("UI_QueueCopy", "M5,5 H14 V15 H5 Z M2,11 H1 V1 H10 V2", () => CopyQueueSong(song));
        var supported = QueueRemoval.CanRemove(queue, song);
        var hint = queue.Source != "Netease" ? "UI_QueueRemoveUnsupported" :
            !supported ? "UI_QueueRemoveAmbiguous" : "UI_QueueRemoveHint";
        Add(supported ? "UI_QueueRemove" : "UI_QueueRemoveDisabled",
            "M1,4 H15 M6,4 V1 H10 V4 M3,4 L4,15 H12 L13,4 M6,7 V12 M10,7 V12",
            () => RemoveQueueSong(queue, song), hint, supported && _playRequest is null);
        return menu;
    }

    private static void CopyQueueSong(QueueSong song)
    {
        try { System.Windows.Clipboard.SetText(string.IsNullOrEmpty(song.Artist) ? song.Title : $"{song.Title} - {song.Artist}"); }
        catch (ExternalException) { Log.Debug("Clipboard busy while copying queue entry."); }
    }

    private void LocateQueueSong(PlaybackQueue queue, QueueSong song)
    {
        if (_disposed || _queueActionRunning || _queueTrack?.SourceApp != queue.Source) return;
        _playRequest?.Cancel();
        _queueActionRunning = true;
        HidePanel(immediate: true);
        TaskObserver.Observe(LocateQueueSongAsync(queue, song), "locate queue song");
    }

    private async Task LocateQueueSongAsync(PlaybackQueue queue, QueueSong song)
    {
        try
        {
            var result = await NativePlaybackQueue.LocateAsync(queue, song, _queueReader);
            if (_disposed) return;
            var message = result switch
            {
                QueueActionResult.Changed => "UI_QueueChanged",
                QueueActionResult.Located => null,
                _ => "UI_QueueManual"
            };
            if (message is not null && System.Windows.Application.Current is App app)
                _ = app.Dispatcher.BeginInvoke(new Action(() => app.ReportQueueAction(Text.T(message))));
            Log.Diagnostic("PLAY_QUEUE", $"Player={queue.Source} Locate={result}");
        }
        finally { _queueActionRunning = false; }
    }

    private void ClearEditStatus()
    {
        ++_editFeedback;
        QueueCount.Visibility = Visibility.Visible;
        QueueEditStatus.Visibility = Visibility.Collapsed;
    }

    private void EditStatus(string key, string? hint = null)
    {
        ++_editFeedback;
        QueueCount.Visibility = Visibility.Collapsed;
        QueueEditStatus.Text = Text.T(key);
        QueueEditStatus.ToolTip = Text.T(hint ?? key);
        QueueEditStatus.Visibility = Visibility.Visible;
    }

    private void RemoveQueueSong(PlaybackQueue queue, QueueSong song)
    {
        if (_disposed || _queueActionRunning || _playRequest != null ||
            !QueueRemoval.CanRemove(queue, song) || _queueTrack?.SourceApp != queue.Source) return;
        var request = _queueEdit = new CancellationTokenSource();
        _queueActionRunning = true;
        CancelRead();
        EditStatus("UI_QueueRemoving");
        TaskObserver.Observe(RemoveQueueSongAsync(queue, song, request), "remove queue song");
    }

    private async Task RemoveQueueSongAsync(PlaybackQueue queue, QueueSong song, CancellationTokenSource request)
    {
        var token = request.Token;
        var outcome = QueueActionResult.Unconfirmed;
        try
        {
            var change = await Task.Run(() => RemoveQueueItem(queue, song, _queueReader, token), token);
            if (_disposed || token.IsCancellationRequested || _queueTrack?.SourceApp != queue.Source) return;
            outcome = change.Result;
            if (outcome == QueueActionResult.Removed)
            {
                if (change.Queue is { } updated && QueueRemoval.RemovedOnly(queue, song, updated))
                    PresentAfterRemoval(updated, song);
                else outcome = QueueActionResult.Unconfirmed;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception e) { Log.Debug($"Queue removal failed: {e.GetType().Name}"); }
        finally
        {
            _queueEdit = null;
            _queueActionRunning = false;
            request.Dispose();
        }
        if (_disposed || _queueTrack?.SourceApp != queue.Source) return;
        Log.Diagnostic("PLAY_QUEUE", $"Player={queue.Source} RemoveRow={song.Number} Result={outcome}");
        if (outcome != QueueActionResult.Removed) RefreshQueue();
        switch (outcome)
        {
            case QueueActionResult.Removed: EditStatus("UI_QueueRemoved", "UI_QueueRemoveHint"); break;
            case QueueActionResult.Changed: EditStatus("UI_QueueRefreshHint", "UI_QueueChanged"); break;
            case QueueActionResult.Offline: EditStatus("UI_QueueOffline", "UI_QueueBridgeOffline"); break;
            default: EditStatus("UI_QueueNotVerified", "UI_QueuePending"); break;
        }
        var revision = _editFeedback;
        await Task.Delay(outcome == QueueActionResult.Removed ? 2100 : 4500);
        if (!_disposed && revision == _editFeedback) ClearEditStatus();
    }

    private void PresentAfterRemoval(PlaybackQueue updated, QueueSong song)
    {
        var selected = QueueList.SelectedItem as QueueSong;
        var oldRow = QueueList.SelectedIndex;
        var scroller = QueueList.Template?.FindName("RowsScroll", QueueList) as ScrollViewer;
        var offset = scroller?.VerticalOffset ?? 0;
        _lastPressedSong = null;
        _selectedSong = selected == null || selected == song ? null :
            updated.Songs.FirstOrDefault(row => row.Id == selected.Id);
        PresentQueue(updated, _queueTrack);
        // Keep the filtered viewport anchored; select the next available row,
        // while the blue highlight continues to follow playback independently.
        if (_selectedSong is null && oldRow >= 0 && QueueList.Items.Count > 0)
            SelectQueueRow((QueueSong)QueueList.Items[Math.Min(oldRow, QueueList.Items.Count - 1)]);
        ++_scrollRevision;
        scroller?.ScrollToVerticalOffset(offset);
    }
}
