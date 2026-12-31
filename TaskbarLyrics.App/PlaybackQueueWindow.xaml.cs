using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ContextMenu = System.Windows.Controls.ContextMenu;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MenuItem = System.Windows.Controls.MenuItem;
using SystemColors = System.Windows.SystemColors;

namespace TaskbarLyrics.App;

internal sealed class QueueScrollThumbHeightConverter : System.Windows.Data.IMultiValueConverter
{
    private const double MinThumbHeight = 28;

    public object Convert(object[] values, Type targetType, object parameter, System.Globalization.CultureInfo culture)
    {
        if (values is [double trackHeight, double viewport, double max] &&
            double.IsFinite(trackHeight) && double.IsFinite(viewport) && double.IsFinite(max) &&
            trackHeight > 0 && viewport > 0 && max > 0)
        {
            return Math.Clamp(trackHeight * (viewport / (viewport + max)), MinThumbHeight, Math.Max(MinThumbHeight, trackHeight));
        }

        return MinThumbHeight;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

internal sealed record QueueRow(QueueSong Song, bool Current, bool Playable)
{
    public string ArtistSeparator => string.IsNullOrEmpty(Song.Artist) ? "" : " · ";
    public string Label => string.IsNullOrEmpty(Song.Artist) ? Song.Title : $"{Song.Title} - {Song.Artist}";
}

internal partial class PlaybackQueueWindow : Window
{
    private readonly PlaybackQueueController _controller;
    private readonly DispatcherTimer _positionTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly LinearGradientBrush TopFadeMask = CreateFadeMask(top: true, bottom: false);
    private static readonly LinearGradientBrush BottomFadeMask = CreateFadeMask(top: false, bottom: true);
    private static readonly LinearGradientBrush BothFadeMask = CreateFadeMask(top: true, bottom: true);
    private readonly DispatcherTimer _scrollIdleTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
    private ContextMenu? _menu;
    private QueueRow[] _rows = [];
    private bool _locate = true;
    internal const double RowHeight = 34d;
    private const double WheelStepDip = 76d;
    private const double SmoothScrollSpeed = 18d;
    private const double SmoothScrollEpsilon = 0.35d;
    private const long ScrollHoverGraceMs = 120;
    private const double ActiveScrollMoveThreshold = 12d;
    private const double IdleScrollMoveThreshold = 2d;
    private System.Windows.Point _hoverSuppressOrigin;
    private long _lastScrollHoverTick;
    private bool _smoothScrollSubscribed;
    private double _smoothScrollTarget;
    private double _smoothScrollPosition;
    private double _smoothScrollLastApplied;
    private long _smoothScrollLastTicks;
    private bool _scrollbarHovered;
    private bool _scrollbarDragging;
    private bool _scrollActive;
    public static readonly DependencyProperty ShowKeyboardFocusProperty = DependencyProperty.Register(
        nameof(ShowKeyboardFocus), typeof(bool), typeof(PlaybackQueueWindow), new PropertyMetadata(false));

    public static readonly DependencyProperty IsScrollbarVisibleProperty = DependencyProperty.Register(
        nameof(IsScrollbarVisible), typeof(bool), typeof(PlaybackQueueWindow), new PropertyMetadata(false));

    public static readonly DependencyProperty SuppressRowHoverProperty = DependencyProperty.Register(
        nameof(SuppressRowHover), typeof(bool), typeof(PlaybackQueueWindow), new PropertyMetadata(false));

    public bool ShowKeyboardFocus
    {
        get => (bool)GetValue(ShowKeyboardFocusProperty);
        private set => SetValue(ShowKeyboardFocusProperty, value);
    }

    public bool IsScrollbarVisible
    {
        get => (bool)GetValue(IsScrollbarVisibleProperty);
        private set => SetValue(IsScrollbarVisibleProperty, value);
    }

    public bool SuppressRowHover
    {
        get => (bool)GetValue(SuppressRowHoverProperty);
        private set => SetValue(SuppressRowHoverProperty, value);
    }

    internal PlaybackQueueWindow(PlaybackQueueController controller)
    {
        _controller = controller;
        InitializeComponent();
        BundledWpfFontService.ApplyTo(this);
        Music.Content = PlayerExtensionPanelRenderer.ListMusicIcon;
        EmptyIcon.Content = PlayerExtensionPanelRenderer.ListMusicIcon;
        SetPalette(NativeWindowTheme.IsLight);
        PreviewMouseDown += OnPreviewMouseDown;
        PreviewMouseMove += OnPreviewMouseMove;
        MouseLeave += OnWindowMouseLeave;
        Songs.PreviewMouseWheel += OnSongsPreviewMouseWheel;
        Songs.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnQueueScrollChanged));
        _scrollIdleTimer.Tick += OnScrollIdle;
        _controller.FeedbackChanged += ShowFeedback;
        _controller.Changed += Render;
        _controller.Closed += Close;
        _positionTimer.Tick += OnPositionTick;
        _feedbackTimer.Tick += HideFeedback;
        UpdateScrollbarVisibility();
        Render();
    }

    private static LinearGradientBrush CreateFadeMask(bool top, bool bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop(top ? Color.FromArgb(145, 0, 0, 0) : Colors.Black, 0.0));
        if (top) brush.GradientStops.Add(new GradientStop(Colors.Black, 0.06));
        if (bottom) brush.GradientStops.Add(new GradientStop(Colors.Black, 0.935));
        brush.GradientStops.Add(new GradientStop(bottom ? Color.FromArgb(135, 0, 0, 0) : Colors.Black, 1.0));
        brush.Freeze();
        return brush;
    }

    private void OnScrollbarMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _scrollbarHovered = true;
        UpdateScrollbarVisibility();
    }

    private void OnScrollbarMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _scrollbarHovered = false;
        UpdateScrollbarVisibility();
    }

    private void OnThumbDragStarted(object sender, DragStartedEventArgs e)
    {
        CancelSmoothScroll();
        _scrollbarDragging = true;
        BeginScrollHoverSuppression(Mouse.GetPosition(this), Environment.TickCount64);
        UpdateScrollbarVisibility();
    }

    private void OnThumbDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _scrollbarDragging = false;
        _hoverSuppressOrigin = Mouse.GetPosition(this);
        _lastScrollHoverTick = Environment.TickCount64;
        if (!_scrollbarHovered)
        {
            _scrollActive = true;
            _scrollIdleTimer.Stop();
            _scrollIdleTimer.Start();
        }
        UpdateScrollbarVisibility();
    }

    private void OnQueueScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateScrollFadeMask(e.OriginalSource as ScrollViewer);
        if (_smoothScrollSubscribed && Math.Abs(e.VerticalOffset - _smoothScrollLastApplied) > 1.5)
            CancelSmoothScroll();
        if (Math.Abs(e.VerticalChange) > 0.001 && e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
            BeginScrollHoverSuppression(Mouse.GetPosition(this), Environment.TickCount64);
        if (e.VerticalChange == 0 && !(e.VerticalOffset > 0 && !_scrollActive)) return;
        _scrollActive = true;
        _scrollIdleTimer.Stop();
        _scrollIdleTimer.Start();
        UpdateScrollbarVisibility();
    }

    private void OnSongsPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Scroller is not { ScrollableHeight: > 0 } scroller) return;
        BeginScrollHoverSuppression(e.GetPosition(this), Environment.TickCount64);
        var delta = -(e.Delta / 120d) * WheelStepDip;
        if (delta == 0) return;
        var baseOffset = _smoothScrollSubscribed ? _smoothScrollTarget : scroller.VerticalOffset;
        var nextTarget = Math.Clamp(baseOffset + delta, 0, scroller.ScrollableHeight);
        e.Handled = true;
        var currentPosition = _smoothScrollSubscribed ? _smoothScrollPosition : scroller.VerticalOffset;
        if (Math.Abs(nextTarget - currentPosition) < SmoothScrollEpsilon)
        {
            CancelSmoothScroll();
            scroller.ScrollToVerticalOffset(nextTarget);
            return;
        }
        _smoothScrollTarget = nextTarget;
        if (!_smoothScrollSubscribed)
        {
            _smoothScrollPosition = scroller.VerticalOffset;
            _smoothScrollLastApplied = scroller.VerticalOffset;
            _smoothScrollSubscribed = true;
            _smoothScrollLastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnSmoothScrollRendering;
        }
    }

    private void OnSmoothScrollRendering(object? sender, EventArgs e)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = (double)(now - _smoothScrollLastTicks) / System.Diagnostics.Stopwatch.Frequency;
        _smoothScrollLastTicks = now;
        StepSmoothScroll(dt);
    }

    internal bool StepSmoothScroll(double dtSeconds)
    {
        if (!_smoothScrollSubscribed) return false;
        if (Scroller is not { ScrollableHeight: > 0 } scroller)
        {
            CancelSmoothScroll();
            return false;
        }
        _smoothScrollTarget = Math.Clamp(_smoothScrollTarget, 0, scroller.ScrollableHeight);
        _smoothScrollPosition = Math.Clamp(_smoothScrollPosition, 0, scroller.ScrollableHeight);
        var remaining = _smoothScrollTarget - _smoothScrollPosition;
        var done = Math.Abs(remaining) <= SmoothScrollEpsilon;
        var next = done
            ? _smoothScrollTarget
            : _smoothScrollPosition + remaining * (1d - Math.Exp(-Math.Clamp(dtSeconds, 0.001, 0.05) * SmoothScrollSpeed));
        _smoothScrollPosition = next;
        _smoothScrollLastApplied = next;
        scroller.ScrollToVerticalOffset(next);
        if (done) CancelSmoothScroll();
        return !done;
    }

    private void CancelSmoothScroll()
    {
        if (!_smoothScrollSubscribed) return;
        _smoothScrollSubscribed = false;
        CompositionTarget.Rendering -= OnSmoothScrollRendering;
    }

    private void OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e) =>
        HandlePointerMove(e.GetPosition(this), Environment.TickCount64);

    private void OnWindowMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_scrollbarDragging) SuppressRowHover = false;
    }

    internal void BeginScrollHoverSuppression(System.Windows.Point origin, long nowTick)
    {
        _hoverSuppressOrigin = origin;
        _lastScrollHoverTick = nowTick;
        SuppressRowHover = true;
    }

    internal void HandlePointerMove(System.Windows.Point position, long nowTick)
    {
        if (!SuppressRowHover) return;
        if (_scrollbarDragging)
        {
            _hoverSuppressOrigin = position;
            return;
        }
        var dx = position.X - _hoverSuppressOrigin.X;
        var dy = position.Y - _hoverSuppressOrigin.Y;
        var threshold = (nowTick - _lastScrollHoverTick) < ScrollHoverGraceMs
            ? ActiveScrollMoveThreshold
            : IdleScrollMoveThreshold;
        if (dx * dx + dy * dy >= threshold * threshold)
            SuppressRowHover = false;
    }

    private static bool IsFromScrollBar(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ScrollBar) return true;
            source = source is FrameworkContentElement content
                ? content.Parent
                : VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    private static void UpdateScrollFadeMask(ScrollViewer? scroller)
    {
        if (scroller?.Template?.FindName("PART_ScrollContentPresenter", scroller) is not UIElement presenter) return;
        if (SystemParameters.HighContrast || scroller.ScrollableHeight <= 0)
        {
            presenter.OpacityMask = null;
            return;
        }
        var canScrollUp = scroller.VerticalOffset > 0.01;
        var canScrollDown = scroller.VerticalOffset < scroller.ScrollableHeight - 0.01;
        presenter.OpacityMask = (canScrollUp, canScrollDown) switch
        {
            (true, true) => BothFadeMask,
            (true, false) => TopFadeMask,
            (false, true) => BottomFadeMask,
            _ => null
        };
    }

    private void OnScrollIdle(object? sender, EventArgs e)
    {
        _scrollIdleTimer.Stop();
        _scrollActive = false;
        UpdateScrollbarVisibility();
    }

    private void UpdateScrollbarVisibility() =>
        IsScrollbarVisible = SystemParameters.HighContrast || _scrollbarHovered || _scrollbarDragging || _scrollActive;

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        ShowKeyboardFocus = false;
        if (!_scrollbarDragging && !IsFromScrollBar(e.OriginalSource as DependencyObject))
            SuppressRowHover = false;
    }

    private void OnPositionTick(object? sender, EventArgs e)
    {
        if (_host is not null) FollowHost();
    }

    private void ShowFeedback(string? key)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => ShowFeedback(key));
            return;
        }
        if (_closed) return;
        _feedbackTimer.Stop();
        if (key is null)
        {
            Feedback.Visibility = Visibility.Collapsed;
            return;
        }
        ManagePlugins.Visibility = key == "UI_QueueBridgeOffline" ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = Text.T(key);
        Feedback.Visibility = Visibility.Visible;
        if (!_controller.Busy) _feedbackTimer.Start();
    }

    private void OpenPlugins(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is App app) app.ShowNeteasePlugins();
    }

    private void HideFeedback(object? sender, EventArgs e)
    {
        _feedbackTimer.Stop();
        Feedback.Visibility = Visibility.Collapsed;
    }

    internal void SetPalette(bool light)
    {
        var high = SystemParameters.HighContrast;
        var fg = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(28, 29, 32) : Color.FromRgb(246, 247, 248));
        var sub = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(98, 103, 113) : Color.FromRgb(169, 173, 181));
        var artistSub = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromArgb(204, 98, 103, 113) : Color.FromArgb(200, 169, 173, 181));
        Resources["PanelForeground"] = fg;
        Resources["PanelSubtle"] = sub;
        Resources["ArtistSubtle"] = artistSub;
        Resources["CurrentForeground"] = high ? SystemColors.HighlightTextBrush : fg;
        Resources["CurrentSubtle"] = high ? SystemColors.HighlightTextBrush : sub;
        Resources["CurrentArtistSubtle"] = high ? SystemColors.HighlightTextBrush : artistSub;
        Resources["Highlight"] = high ? SystemColors.HighlightBrush : new SolidColorBrush(light ? Color.FromArgb(23, 0, 0, 0) : Color.FromArgb(33, 255, 255, 255));
        Resources["Hover"] = high ? SystemColors.WindowBrush : new SolidColorBrush(light ? Color.FromArgb(15, 0, 0, 0) : Color.FromArgb(23, 255, 255, 255));
        Resources["InputSurface"] = high ? SystemColors.WindowBrush : new SolidColorBrush(light ? Color.FromArgb(14, 0, 0, 0) : Color.FromArgb(20, 255, 255, 255));
        Resources["SeparatorSubtle"] = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromArgb(100, 98, 103, 113) : Color.FromArgb(105, 169, 173, 181));
        Resources["MenuSurface"] = high ? SystemColors.WindowBrush : new SolidColorBrush(light ? Color.FromRgb(249, 249, 250) : Color.FromRgb(44, 45, 49));
        Resources["MenuBorder"] = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(40, 255, 255, 255));
        Resources["ScrollbarThumb"] = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromArgb(50, 0, 0, 0) : Color.FromArgb(60, 255, 255, 255));
        Resources["ScrollbarThumbHover"] = high ? SystemColors.HighlightBrush : new SolidColorBrush(light ? Color.FromArgb(100, 0, 0, 0) : Color.FromArgb(115, 255, 255, 255));
        Resources["ResizeGrip"] = high ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromArgb(46, 0, 0, 0) : Color.FromArgb(56, 255, 255, 255));
        Resources["ResizeGripHover"] = high ? SystemColors.HighlightBrush : new SolidColorBrush(light ? Color.FromArgb(108, 0, 0, 0) : Color.FromArgb(128, 255, 255, 255));
    }

    internal static QueueRow[] FilterRows(QueueSnapshot snapshot, string query)
    {
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return snapshot.Queue.Songs.Where(song => terms.All(term =>
            song.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            song.Artist.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            (term.StartsWith('#') && term[1..] == song.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            .Select(song => new QueueRow(song, song == snapshot.CurrentSong, snapshot.CanPlay(song))).ToArray();
    }

    private void Render()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(Render);
            return;
        }
        if (_closed) return;
        var snapshot = _controller.Snapshot;
        var status = _controller.Status;
        Locate.IsEnabled = snapshot?.CurrentSong is not null;
        if (snapshot is null)
        {
            _rows = [];
            Songs.ItemsSource = null;
            Empty.Text = Text.T(status ?? "UI_QueueMissing");
            EmptyState.Visibility = Visibility.Visible;
            Count.Text = "";
            CountBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var rows = FilterRows(snapshot, Filter.Text.Trim());
        var total = snapshot.Queue.Songs.Length;
        Count.Text = string.IsNullOrWhiteSpace(Filter.Text) ? total.ToString(System.Globalization.CultureInfo.CurrentCulture) : $"{rows.Length} / {total}";
        CountBadge.Visibility = string.IsNullOrEmpty(Count.Text) ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = rows.Length == 0 ? Text.T(total == 0 ? "UI_QueueEmpty" : "UI_QueueNoMatch") : "";
        EmptyState.Visibility = string.IsNullOrEmpty(Empty.Text) ? Visibility.Collapsed : Visibility.Visible;
        if (!_rows.SequenceEqual(rows))
        {
            var selected = (Songs.SelectedItem as QueueRow)?.Song;
            var previous = Songs.SelectedIndex;
            var scroller = Scroller;
            var offset = scroller?.VerticalOffset ?? 0;
            _rows = rows;
            Songs.ItemsSource = rows;
            if (selected is not null && rows.Length > 0)
            {
                var index = Array.FindIndex(rows, row => row.Song == selected);
                Songs.SelectedIndex = index >= 0 ? index : Math.Min(previous, rows.Length - 1);
            }
            CancelSmoothScroll();
            scroller?.ScrollToVerticalOffset(offset);
        }
        if (_locate && rows.Length > 0)
        {
            var index = Array.FindIndex(rows, row => row.Current);
            _locate = false;
            Songs.SelectedIndex = index;
            Songs.ApplyTemplate();
            CancelSmoothScroll();
            Scroller?.ScrollToVerticalOffset(Math.Max(0, (index - 1) * RowHeight));
        }
    }

    private ScrollViewer? Scroller => Songs.Template?.FindName("RowsScroll", Songs) as ScrollViewer;

    private void OnLocate(object sender, RoutedEventArgs e)
    {
        OnBack(sender, e);
        _locate = true;
        Render();
        Songs.Focus();
    }

    private void OnSearch(object sender, RoutedEventArgs e)
    {
        SetSearch(true);
        Filter.Focus();
        Filter.SelectAll();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        SetSearch(false);
        Filter.Clear();
        Songs.Focus();
    }

    private void SetSearch(bool search)
    {
        SearchField.Visibility = Back.Visibility = search ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = search && Filter.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Heading.Visibility = Locate.Visibility = Search.Visibility = search ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(CountBadge, search ? Dock.Right : Dock.Left);
        CountBadge.Margin = search ? new Thickness(0) : new Thickness(7, 0, 0, 0);
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        Filter.Clear();
        Filter.Focus();
    }

    private void OnFilter(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = SearchField.IsVisible && Filter.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Songs.SelectedIndex = -1;
        Render();
        if (_rows.Length > 0)
        {
            Songs.SelectedIndex = 0;
            Songs.ScrollIntoView(_rows[0]);
        }
    }

    private void OnQueueKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) ShowKeyboardFocus = true;
        if (e.Key == Key.Escape)
        {
            if (_resizingHeight)
            {
                ResizeGrip.CancelDrag();
                e.Handled = true;
                return;
            }
            if (SearchField.IsVisible) OnBack(sender, e);
            else Close();
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) OnSearch(sender, e);
        else if (Filter.IsKeyboardFocused && e.Key is Key.Up or Key.Down && Songs.Items.Count > 0)
        {
            Songs.SelectedIndex = Math.Max(Songs.SelectedIndex, 0);
            Songs.Focus();
            (Songs.ItemContainerGenerator.ContainerFromIndex(Songs.SelectedIndex) as ListBoxItem)?.Focus();
        }
        else if (Songs.SelectedItem is QueueRow selected && (Songs.IsKeyboardFocusWithin || Filter.IsKeyboardFocused))
        {
            if (e.Key == Key.Enter && Keyboard.FocusedElement is not Button)
            {
                if (!e.IsRepeat) Play(selected);
            }
            else if (Filter.IsKeyboardFocused) return;
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.C) Copy(selected);
            else if (e.Key == Key.Apps || (e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
                ShowMenu(selected, Songs.ItemContainerGenerator.ContainerFromItem(selected) as FrameworkElement ?? Songs, false);
            else return;
        }
        else return;
        e.Handled = true;
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: QueueRow row }) Play(row);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListBoxItem { DataContext: QueueRow row } item &&
            item.Template.FindName("More", item) is Button { IsMouseOver: false } &&
            item.Template.FindName("PlayButton", item) is Button { IsMouseOver: false }) Play(row);
    }

    private void Play(QueueRow row)
    {
        if (_controller.Busy || _controller.Snapshot is not { } snapshot) return;
        if (!snapshot.CanPlay(row.Song))
        {
            ShowFeedback(snapshot.PlayHint(row.Song));
            return;
        }
        TaskObserver.Observe(_controller.ExecuteAsync(snapshot, row.Song, false), "play queue song");
    }

    private void OnRowMenu(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: QueueRow row } item) ShowMenu(row, item, true);
        e.Handled = true;
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: QueueRow row } button) ShowMenu(row, button, false);
    }

    private void ShowMenu(QueueRow row, FrameworkElement anchor, bool pointer)
    {
        if (_controller.Snapshot is not { } snapshot) return;
        Songs.SelectedItem = row;
        if (_menu is not null) _menu.IsOpen = false;
        var menu = _menu = BuildMenu(snapshot, row);
        menu.Closed += OnMenuClosed;
        menu.PlacementTarget = anchor;
        menu.Placement = pointer ? PlacementMode.MousePoint : PlacementMode.Bottom;
        menu.IsOpen = true;
        _controller.SetMenuOpen(menu.IsOpen);
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        menu.Closed -= OnMenuClosed;
        if (!ReferenceEquals(_menu, menu)) return;
        _menu = null;
        _controller.SetMenuOpen(false);
        if (!_closed && _host is not null) CheckActivation(sender, e);
    }

    internal ContextMenu BuildMenu(QueueSnapshot snapshot, QueueRow row)
    {
        var menu = new ContextMenu
        {
            FontFamily = FontFamily,
            Background = (System.Windows.Media.Brush)Resources["MenuSurface"],
            Foreground = (System.Windows.Media.Brush)Resources["PanelForeground"],
            FontSize = 13, MinWidth = 164, Padding = new Thickness(5),
            Template = (ControlTemplate)FindResource("QueuePopup"),
            BorderBrush = (System.Windows.Media.Brush)Resources["MenuBorder"], BorderThickness = new Thickness(1)
        };
        menu.Resources["Hover"] = Resources["Hover"];
        void Add(string label, string icon, Action execute, bool enabled = true)
        {
            var item = new MenuItem
            {
                Style = (Style)FindResource("QueueMenuItem"),
                Header = Text.T(label), IsEnabled = enabled, Foreground = menu.Foreground,
                Icon = new ContentControl
                {
                    Content = FindResource(icon), ContentTemplate = (DataTemplate)FindResource("RowGlyph"),
                    Foreground = menu.Foreground, Focusable = false
                }
            };
            if (enabled) item.Click += (_, _) => execute();
            menu.Items.Add(item);
        }
        Add("UI_Play", "Play", () => TaskObserver.Observe(_controller.ExecuteAsync(snapshot, row.Song, false), "play queue song"),
            snapshot.CanPlay(row.Song) && !_controller.Busy);
        Add("UI_QueueCopy", "Copy", () => Copy(row));
        Add("UI_QueueRemove", "Trash2", () => TaskObserver.Observe(_controller.ExecuteAsync(snapshot, row.Song, true), "remove queue song"),
            snapshot.CanRemove(row.Song) && !_controller.Busy);
        return menu;
    }

    private static void Copy(QueueRow row)
    {
        try { System.Windows.Clipboard.SetText(row.Label); }
        catch (ExternalException) { Log.Debug("Clipboard busy while copying queue entry."); }
    }

    protected override void OnClosed(EventArgs e)
    {
        _positionTimer.Stop();
        _feedbackTimer.Stop();
        _scrollIdleTimer.Stop();
        CancelSmoothScroll();
        StopResizeDrag();
        FloatingPanelAnimation.Fade(Surface, visible: false, immediate: true);
        PreviewMouseDown -= OnPreviewMouseDown;
        PreviewMouseMove -= OnPreviewMouseMove;
        MouseLeave -= OnWindowMouseLeave;
        Songs.PreviewMouseWheel -= OnSongsPreviewMouseWheel;
        Songs.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnQueueScrollChanged));
        if (_menu is not null) _menu.IsOpen = false;
        _positionTimer.Tick -= OnPositionTick;
        _feedbackTimer.Tick -= HideFeedback;
        _scrollIdleTimer.Tick -= OnScrollIdle;
        _menu = null;
        _rows = [];
        Songs.ItemsSource = null;
        _controller.FeedbackChanged -= ShowFeedback;
        _controller.Changed -= Render;
        _controller.Closed -= Close;
        ReleaseMaterial();
        base.OnClosed(e);
    }
}
