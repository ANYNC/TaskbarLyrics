using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

public sealed class QueueCurrentRowConverter : System.Windows.Data.IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [int row, int current] && row == current;
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class LyricsControlPanelWindow
{
    private const double PlaybackHeight = 124;
    private const double QueueGap = 8;
    private const double QueueHeader = 40;
    private const double QueueHeadingsHeight = 24;
    private const double QueueBottomInset = 8;
    private const double RowHeight = 34;
    private readonly PlaybackQueueReader _queueReader = new();
    private readonly DispatcherTimer _queueRefresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private CancellationTokenSource? _queueRead;
    private PlaybackQueue? _queue;
    private TrackInfo? _queueTrack;
    private int _queueIndex = -1;
    private QueueSong? _selectedSong;
    private QueueSong? _verifiedSong;
    private QueueSong? _lastPressedSong;
    private int _visibleRows = 5;
    private bool _queueExpanded = true;
    private bool _queueOpen;
    private int _scrollRevision;
    private IFloatingPanelMaterial? _queueMaterial;

    internal void StartQueue(double workHeight)
    {
        _queueOpen = true;
        var chrome = PlaybackHeight + QueueGap + QueueHeader + QueueHeadingsHeight + QueueBottomInset;
        _visibleRows = Math.Clamp((int)((workHeight - chrome - 48) / RowHeight), 0, 5);
        UpdateQueueVisibility();
    }

    private void UpdateQueueVisibility()
    {
        if (!_queueOpen) return;
        if (!_extensions.State.IsVisible || _queueTrack?.SourceApp is not ("Netease" or "QQMusic"))
        {
            QueueCard.Visibility = Visibility.Collapsed;
            Height = PlaybackHeight;
            _queueRefresh.Stop();
            CancelRead();
            CloseSearch();
            _queueEdit?.Cancel();
            _playRequest?.Cancel();
            return;
        }
        QueueCard.Visibility = Visibility.Visible;
        ApplyQueueSize();
        if (QueueBody.Visibility == Visibility.Visible)
        {
            _queueRefresh.Start();
            RefreshQueue();
        }
    }

    private void StopQueue()
    {
        if (_songMenu is not null) _songMenu.IsOpen = false;
        _queueOpen = false;
        ClearEditStatus();
        _selectedSong = _lastPressedSong = null;
        _queueRefresh.Stop();
        CancelRead();
        _scrollRevision++;
        CloseSearch();
    }

    private void CancelRead()
    {
        _queueRead?.Cancel();
        _queueRead = null;
    }

    private void ApplyQueueSize()
    {
        var expanded = _queueExpanded && _visibleRows > 0;
        QueueCard.Height = expanded ? QueueHeader + QueueHeadingsHeight + RowHeight * _visibleRows + QueueBottomInset : QueueHeader;
        Height = PlaybackHeight + QueueGap + QueueCard.Height;
        QueueBody.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        SearchQueue.Visibility = LocateQueue.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        ExpandQueue.IsEnabled = _visibleRows > 0;
        var hint = Text.T(expanded ? "UI_QueueCollapse" : "UI_QueueExpand");
        ExpandQueue.ToolTip = hint;
        AutomationProperties.SetName(ExpandQueue, hint);
        FoldGlyph.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        FoldGlyph.RenderTransform = new RotateTransform(expanded ? 0 : 180);
    }

    private void OnExpandQueue(object sender, RoutedEventArgs e)
    {
        if (!CanInteract) return;
        SetExpanded(!_queueExpanded);
        UpdateOpenPlacement();
    }

    internal void SetExpanded(bool expanded)
    {
        _queueExpanded = expanded;
        ApplyQueueSize();
        if (!expanded)
        {
            _queueRefresh.Stop();
            CancelRead();
            CloseSearch();
        }
        else if (_queueOpen)
        {
            _queueRefresh.Start();
            RefreshQueue();
        }
    }

    private void UpdateQueueTrack(TrackInfo? track)
    {
        var previous = _queueTrack;
        _queueTrack = track;
        if (previous?.SourceApp != track?.SourceApp)
        {
            if (track != null) _queueEdit?.Cancel();
            ClearEditStatus();
            UpdateQueuePlayStatus();
            _verifiedSong = null;
            if (track != null && _pendingPlay is { } pending && pending.Player != track.SourceApp)
                _playRequest?.Cancel();
            _selectedSong = _lastPressedSong = null;
            CancelRead();
            _queue = null;
            _queueIndex = -1;
            QueueList.ItemsSource = null;
            QueueCount.Text = "";
            CloseSearch();
            UpdateQueueVisibility();
            if (_queueOpen && CanInteract) UpdateOpenPlacement();
        }
        else if (_verifiedSong is not null && previous != track)
        {
            _verifiedSong = null;
        }
        if (!_queueOpen || QueueCard.Visibility != Visibility.Visible || QueueBody.Visibility != Visibility.Visible) return;
        if (_queue is { } snapshot) PresentQueue(snapshot, track);
        RefreshQueue();
    }

    private void OnQueueRefresh(object? sender, EventArgs args)
    {
        if (_queueOpen && CanInteract && _queueRead is null && _songMenu?.IsOpen != true) RefreshQueue(recheck: true);
    }

    private void RefreshQueue(bool recheck = false)
    {
        if (_disposed || !_queueOpen || QueueCard.Visibility != Visibility.Visible || QueueBody.Visibility != Visibility.Visible) return;
        if (_queueEdit is { IsCancellationRequested: false }) return;
        if (_queueTrack?.SourceApp is not ("Netease" or "QQMusic"))
        {
            ShowQueueMessage("UI_QueueMissing");
            return;
        }
        if (_queueRead is not null) return;
        if (_queue is null) ShowQueueMessage("UI_QueueLoading");
        var request = _queueRead = new CancellationTokenSource();
        TaskObserver.Observe(ReadQueueAsync(_queueTrack.SourceApp, request, recheck), "read playback queue");
    }

    private async Task ReadQueueAsync(string source, CancellationTokenSource request, bool recheck)
    {
        try
        {
            var result = await Task.Run(() => _queueReader.Read(source, request.Token), request.Token);
            if (_disposed || !_queueOpen || _queueRead != request || request.IsCancellationRequested ||
                _queueTrack?.SourceApp != source) return;
            if (result is not { } snapshot)
            {
                // A player may be replacing its file while the panel is open.
                if (_queue is null) ShowQueueMessage("UI_QueueMissing");
                return;
            }
            if (recheck && ReferenceEquals(_queue?.Songs, snapshot.Songs)) return;
            PresentQueue(snapshot, _queueTrack);
            Log.Diagnostic("PLAY_QUEUE", $"Player={source} Count={snapshot.Songs.Length} Current={_queueIndex + 1}");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (_queueRead == request) _queueRead = null;
            request.Dispose();
        }
    }

    private void ShowQueueMessage(string resource)
    {
        QueueMessage.Text = Text.T(resource);
        QueueCount.Text = "";
        LocateQueue.IsEnabled = false;
        QueueList.ItemsSource = null;
    }

    internal void PresentQueue(PlaybackQueue snapshot, TrackInfo? track)
    {
        _queue = snapshot;
        _queueIndex = snapshot.Find(track, _verifiedSong);
        if (_queueIndex < 0 || snapshot.Songs[_queueIndex] != _verifiedSong) _verifiedSong = null;
        LocateQueue.IsEnabled = _queueIndex >= 0;
        FilterQueue(keepPosition: _selectedSong is not null || QueueFilter.Text.Length != 0);
    }

    private void FilterQueue(bool keepPosition = false)
    {
        if (_queue is not { } snapshot) return;
        var query = QueueFilter.Text.Trim();
        var current = _queueIndex >= 0 ? snapshot.Songs[_queueIndex] : null;
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = query.Length == 0 ? snapshot.Songs : snapshot.Songs.Where(s => terms.All(term =>
            s.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            s.Artist.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            (term.StartsWith('#') && term[1..] == s.Number.ToString(CultureInfo.InvariantCulture)))).ToArray();
        QueueCount.Text = query.Length == 0 ? rows.Length.ToString(CultureInfo.CurrentCulture) :
            $"{rows.Length} / {snapshot.Songs.Length}";
        QueueMessage.Text = rows.Length > 0 ? "" :
            Text.T(query.Length == 0 ? "UI_QueueEmpty" : "UI_QueueNoMatch");
        QueueList.Tag = current?.Number;
        var sameRows = QueueList.ItemsSource is QueueSong[] previous && (ReferenceEquals(previous, rows) || previous.SequenceEqual(rows));
        if (!sameRows) QueueList.ItemsSource = rows;
        var index = _selectedSong is null ? -1 : Array.IndexOf(rows, _selectedSong);
        if (index < 0)
        {
            _selectedSong = null;
            index = query.Length != 0 && rows.Length > 0 ? 0 : current is null ? -1 : Array.IndexOf(rows, current);
        }
        QueueList.SelectedIndex = index;
        if (!keepPosition || !sameRows) ScrollQueue(index);
    }

    private void ScrollQueue(int index)
    {
        var revision = ++_scrollRevision;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_disposed || revision != _scrollRevision || QueueBody.Visibility != Visibility.Visible) return;
            QueueList.ApplyTemplate();
            if (QueueList.Template.FindName("RowsScroll", QueueList) is ScrollViewer scroller)
                scroller.ScrollToVerticalOffset(Math.Max(0, index - (_visibleRows > 2 ? 1 : 0)));
        }));
    }

    private void OnLocateQueue(object sender, RoutedEventArgs e)
    {
        _selectedSong = null;
        CloseSearch();
        QueueList.SelectedIndex = _queueIndex;
        ScrollQueue(_queueIndex);
        QueueList.Focus();
    }

    private void OnSearchQueue(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Visibility == Visibility.Visible) { CloseSearch(); return; }
        SearchBox.Visibility = Visibility.Visible;
        QueuePlayStatus.Opacity = 0;
        SearchQueue.Tag = "accent";
        SearchGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TranslationAccent");
        QueueFilter.Focus();
    }

    private void CloseSearch()
    {
        if (SearchBox.Visibility != Visibility.Visible) return;
        SearchBox.Visibility = Visibility.Collapsed;
        QueuePlayStatus.Opacity = 1;
        QueueFilter.Clear();
        SearchQueue.Tag = null;
        SearchGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "PanelForeground");
    }

    private void OnFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        _selectedSong = _lastPressedSong = null;
        SearchHint.Visibility = QueueFilter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterQueue();
    }
}
