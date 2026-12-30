using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;
using TaskbarLyrics.Core.Utilities;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Color = System.Windows.Media.Color;
using SystemColors = System.Windows.SystemColors;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace TaskbarLyrics.App;

public partial class LyricsControlPanelWindow : Window, IDisposable
{
    public static readonly DependencyProperty ShowKeyboardFocusProperty = DependencyProperty.Register(
        nameof(ShowKeyboardFocus), typeof(bool), typeof(LyricsControlPanelWindow), new PropertyMetadata(false));
    public bool ShowKeyboardFocus
    {
        get => (bool)GetValue(ShowKeyboardFocusProperty);
        private set => SetValue(ShowKeyboardFocusProperty, value);
    }

    private readonly Action<MediaHotkeyAction> _execute;
    private readonly Action<TimeSpan> _seek;
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private readonly DispatcherTimer _hoverTimer;
    private FloatingMaterialCompositor? _compositor;
    private IFloatingPanelMaterial? _material;
    private IFloatingPanelMaterial? _extensionMaterial;
    private bool _retryMaterialOnNextOpen;
    private double _materialBrightness = AppSettings.DefaultEmbeddedPanelBrightness;
    private double _materialTintOpacity = AppSettings.DefaultEmbeddedPanelTintOpacity;
    private double _materialBlurAmount = AppSettings.DefaultEmbeddedPanelBlurAmount;
    private Window? _hoverSource;
    private Rect _hoverSourceBounds;
    private long? _hoverLeftAt;
    private bool _canDismissOnDeactivate;
    private bool _disposed;
    private bool _seeking;
    private bool _playing;
    private string _trackIdentity = string.Empty;
    private string _seekIdentity = string.Empty;
    private TimeSpan _duration;
    private TimeSpan? _pendingSeek;
    private long _pendingSeekStarted;
    private TimeSpan _position;
    private bool _canSeek;
    private (Rect Anchor, Rect WorkArea, CoverPosition CoverPosition)? _placement;
    private readonly PlayerExtensionController _extensions;
    private DateTimeOffset _lastTimelinePaintUtc;
    private int _showVersion;
    private CancellationTokenSource? _showCancellation;
    internal bool IsOpening { get; private set; }
    internal bool IsClosing { get; private set; }
    private bool CanInteract => IsVisible && !IsOpening && !IsClosing && !_disposed;
    internal event EventHandler? Hiding;
    internal event EventHandler? Hidden;

    internal LyricsControlPanelWindow(Action<MediaHotkeyAction> execute, Action<TimeSpan> seek,
        PlayerExtensionController? extensions = null)
    {
        InitializeComponent();
        _execute = execute;
        _seek = seek;
        _extensions = extensions ?? new PlayerExtensionController(PlayerExtensionRegistry.Empty);
        _extensions.Changed += PaintPlayerExtensions;
        BundledWpfFontService.ApplyTo(this);
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(50) };
        _hoverTimer.Tick += OnHoverTick;
        _queueRefresh.Tick += OnQueueRefresh;
        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        IsVisibleChanged += OnPanelVisibilityChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewMouseDown += OnPreviewMouseDown;
        NativeWindowTheme.ThemeChanged += OnThemeChanged;
        SeekSlider.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnSeekStarted), true);
        SeekSlider.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnSeekFinished), true);
        ApplyTheme();
        PaintPlayerExtensions();
    }

    internal void UpdateTrack(TrackInfo? track, bool isPlaying, string? coverDataUri,
        string? fallbackIconDataUri, bool translationEnabled, PlayerSourceBadge sourceBadge)
    {
        if (_disposed) return;
        var identity = track is null ? string.Empty : LyricSyncService.BuildStableTrackIdentity(track);
        var trackChanged = _trackIdentity != identity;
        if (trackChanged || _queueTrack?.SourceApp != track?.SourceApp || _queueTrack?.SongId != track?.SongId)
        {
            _trackIdentity = identity;
            _seeking = false;
            _pendingSeek = null;
            UpdateQueueTrack(track);
        }
        var title = track is null ? Text.T("UI_NothingPlaying") : string.IsNullOrEmpty(track.Title) ? Text.T("UI_UnknownSong") : track.Title;
        var artist = track is null ? Text.T("UI_NoMediaIsCurrentlyPlaying") : string.IsNullOrEmpty(track.Artist) ? Text.T("UI_UnknownArtist") : track.Artist;
        if (TitleText.Text != title) TitleText.Text = title;
        if (ArtistText.Text != artist) ArtistText.Text = artist;
        SourceText.Text = sourceBadge.DisplayName ?? string.Empty;
        SourceRow.Visibility = SourceText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        PreviousButton.IsEnabled = PlayButton.IsEnabled = NextButton.IsEnabled = track is not null;
        UpdateArtwork(coverDataUri, fallbackIconDataUri, sourceBadge);
        PaintPlayback(isPlaying);
    }

    internal void ConfigurePlayerExtensions(AppSettings settings) => _extensions.Configure(settings);

    private string? _coverUri;
    private string? _sourceUri;
    private void UpdateArtwork(string? cover, string? fallback, PlayerSourceBadge badge)
    {
        var uri = string.IsNullOrEmpty(cover) ? fallback : cover;
        if (_coverUri != uri)
        {
            _coverUri = uri;
            TaskObserver.Observe(LoadCoverAsync(uri, fallback), "taskbar panel artwork");
        }
        if (_sourceUri != badge.IconDataUri)
        {
            _sourceUri = badge.IconDataUri;
            TaskObserver.Observe(LoadSourceAsync(_sourceUri), "taskbar panel source icon");
        }
        SourceMark.Background = badge.UsesDefaultIcon ? Brushes.WhiteSmoke : Brushes.Transparent;
    }

    private async Task LoadCoverAsync(string? uri, string? fallback)
    {
        var image = await PanelImageSource.LoadAsync(uri) ?? await PanelImageSource.LoadAsync(fallback);
        if (!_disposed && _coverUri == uri)
        {
            CoverBrush.ImageSource = image;
            var fallbackVisibility = image is null ? Visibility.Visible : Visibility.Collapsed;
            CoverFallbackBackdrop.Visibility = fallbackVisibility;
            CoverFallback.Visibility = fallbackVisibility;
        }
    }

    private async Task LoadSourceAsync(string? uri)
    {
        var image = await PanelImageSource.LoadAsync(uri);
        if (!_disposed && _sourceUri == uri)
        {
            SourceIcon.Source = image;
            SourceFallback.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal void UpdateTimeline(TimeSpan position, TimeSpan duration, bool isPlaying, bool canSeek)
    {
        if (_disposed) return;
        _position = position;
        _duration = duration;
        _canSeek = canSeek;
        _playing = isPlaying;
        if (!CanInteract || DateTimeOffset.UtcNow - _lastTimelinePaintUtc < TimeSpan.FromMilliseconds(250)) return;
        PaintTimeline();
    }

    private void PaintTimeline()
    {
        _lastTimelinePaintUtc = DateTimeOffset.UtcNow;
        PaintPlayback(_playing);
        SeekSlider.IsEnabled = PreviousButton.IsEnabled && _canSeek && _duration > TimeSpan.Zero;
        if (!SeekSlider.IsEnabled) { _seeking = false; _pendingSeek = null; }
        if (!_seeking && CanApplyTimeline(_position)) SeekSlider.Value = _duration > TimeSpan.Zero
            ? Math.Clamp(_position.TotalMilliseconds / _duration.TotalMilliseconds * 1000, 0, 1000) : 0;
        PaintTime();
    }

    private void PaintPlayback(bool playing)
    {
        _playing = playing;
        PlayGlyph.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PauseGlyph.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(PlayButton, playing ? Text.T("UI_Pause") : Text.T("UI_Play"));
    }

    internal void TrackHoverSource(Window source, Rect boundsPx)
    {
        _canDismissOnDeactivate = false;
        _hoverSource = source;
        _hoverSourceBounds = boundsPx;
        _hoverLeftAt = null;
        _hoverTimer.Start();
    }

    internal void ConfigureMaterial(double brightness, double tintOpacity, double blurAmount)
    {
        if (_disposed) return;
        _materialBrightness = brightness;
        _materialTintOpacity = tintOpacity;
        _materialBlurAmount = blurAmount;
        _material?.Configure(NativeWindowTheme.IsLight, brightness, tintOpacity, blurAmount);
        _extensionMaterial?.Configure(NativeWindowTheme.IsLight, brightness, tintOpacity, blurAmount);
        _queueMaterial?.Configure(NativeWindowTheme.IsLight, brightness, tintOpacity, blurAmount);
    }

    private void OnHoverTick(object? sender, EventArgs e)
    {
        if (_songMenu?.IsOpen == true) { _hoverLeftAt = null; return; }
        if (_hoverSource is not { IsVisible: true } source) { HidePanel(immediate: true); return; }
        if (!GetCursorPos(out var cursor)) return;
        var point = new Point(cursor.X, cursor.Y);
        var hoveredRoot = GetAncestor(WindowFromPoint(cursor), 2);
        var sourceRoot = GetAncestor(new WindowInteropHelper(source).Handle, 2);
        var panelRoot = new WindowInteropHelper(this).Handle;
        var panelBounds = NativeWindowInteraction.GetScreenBounds(this);
        if (hoveredRoot == sourceRoot && _hoverSourceBounds.Contains(point) ||
            hoveredRoot == panelRoot && panelBounds.Contains(point) ||
            IsInExtensionBridge(panelBounds, panelRoot, point) ||
            IsActive && Mouse.LeftButton == MouseButtonState.Pressed)
        { _hoverLeftAt = null; return; }
        _hoverLeftAt ??= Environment.TickCount64;
        if (Environment.TickCount64 - _hoverLeftAt >= 200) HidePanel();
    }

    private bool IsInExtensionBridge(Rect panelBounds, IntPtr panelRoot, Point point)
    {
        if (PlayerExtensions.Visibility != Visibility.Visible || !panelBounds.Contains(point)) return false;
        var scale = TaskbarNativeMethods.GetDpiForWindow(panelRoot) / 96.0;
        if (scale <= 0) return false;
        var bottomCardsTop = panelBounds.Bottom - PlaybackHeight * scale;
        if (point.Y >= bottomCardsTop - QueueGap * scale && point.Y < bottomCardsTop) return true;
        var bridgeLeft = panelBounds.Left + Surface.Width * scale;
        var bridgeRight = bridgeLeft + PlayerExtensions.Margin.Left * scale;
        return point.X >= bridgeLeft && point.X <= bridgeRight;
    }

    internal async Task ShowNearAsync(Rect anchor, DisplayMonitor display, CoverPosition coverPosition, bool activate = true)
    {
        if (_disposed) return;
        var version = ++_showVersion;
        _showCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _showCancellation = cancellation;
        IsOpening = true;
        IsClosing = false;
        _canDismissOnDeactivate = false;
        try
        {
            // Preserve cancellation when a source click arrives while preparation is queued.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (_disposed || version != _showVersion) return;
            ApplyTheme();
            AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenApp"));
            var work = display.WorkArea;
            var area = new Rect(work.Left, work.Top, work.Width, work.Height);
            _placement = (anchor, area, coverPosition);
            var scale = display.PixelsPerDip;
            StartQueue(area.Height / Math.Max(scale, 0.5));
            var logicalWidth = double.IsFinite(Width) ? Width : ActualWidth;
            var logicalHeight = double.IsFinite(Height) ? Height : ActualHeight;
            var approximate = LyricsControlPanelPlacement.Place(anchor, area, new Size(logicalWidth * scale, logicalHeight * scale), scale, coverPosition);
            Left = approximate.X / scale; Top = approximate.Y / scale;
            Show();
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeWindowInteraction.SetClickThrough(hwnd, true);
            VisualRoot.IsHitTestVisible = false;
            scale = TaskbarNativeMethods.GetDpiForWindow(hwnd) / 96.0;
            if (scale <= 0) scale = display.PixelsPerDip;
            logicalWidth = double.IsFinite(Width) ? Width : ActualWidth;
            logicalHeight = double.IsFinite(Height) ? Height : ActualHeight;
            var size = new Size(logicalWidth * scale, logicalHeight * scale);
            var position = LyricsControlPanelPlacement.Place(anchor, area, size, scale, coverPosition);
            var zOrderTarget = Topmost ? TaskbarNativeMethods.HWND_TOPMOST : TaskbarNativeMethods.HWND_TOP;
            TaskbarNativeMethods.SetWindowPos(hwnd, zOrderTarget, (int)Math.Round(position.X), (int)Math.Round(position.Y),
                (int)Math.Round(size.Width), (int)Math.Round(size.Height), TaskbarNativeMethods.SWP_NOACTIVATE);
            if (_retryMaterialOnNextOpen)
            {
                _material?.Dispose();
                _material = null;
                _extensionMaterial?.Dispose();
                _extensionMaterial = null;
                _queueMaterial?.Dispose();
                _queueMaterial = null;
                _retryMaterialOnNextOpen = false;
            }
            _material ??= CreateMaterial();
            var showQueue = QueueCard.Visibility == Visibility.Visible;
            if (showQueue)
            {
                _queueMaterial ??= CreateMaterial();
                _ = EnableWindow(_queueMaterial.Handle, false);
            }
            // The material is decorative and must not receive focus or control input.
            _ = EnableWindow(_material.Handle, false);
            var showExtension = PlayerExtensions.Visibility == Visibility.Visible;
            if (showExtension)
            {
                _extensionMaterial ??= CreateMaterial();
                _ = EnableWindow(_extensionMaterial.Handle, false);
            }
            else
            {
                _extensionMaterial?.SetVisible(false, immediate: true);
            }
            await Task.WhenAll(
                PrepareMaterialAsync(GetPlaybackBounds(position, scale, size.Height), scale, hwnd, cancellation.Token),
                showQueue
                    ? PrepareMaterialAsync(GetQueueBounds(position, scale), scale, hwnd, cancellation.Token, MaterialPart.Queue)
                    : Task.CompletedTask,
                showExtension
                    ? PrepareMaterialAsync(GetExtensionBounds(position, scale, size.Height), scale, hwnd, cancellation.Token, MaterialPart.Tools)
                    : Task.CompletedTask);
            if (_disposed || version != _showVersion) return;
            if (Math.Abs(Width * scale - size.Width) > 0.5 || Math.Abs(Height * scale - size.Height) > 0.5)
                UpdateOpenPlacement();
            if (!_material.EnsureBelow(hwnd)) throw new InvalidOperationException("Cannot position taskbar panel material.");
            _material.SetVisible(true);
            if (QueueCard.Visibility == Visibility.Visible && _queueMaterial?.EnsureBelow(hwnd) == true)
                _queueMaterial.SetVisible(true);
            ShowExtensionMaterial(hwnd);
            NativeWindowInteraction.SetClickThrough(hwnd, false);
            VisualRoot.IsHitTestVisible = true;
            PaintTimeline();
            FadeTo(1);
            _canDismissOnDeactivate = activate;
            if (activate) Activate();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch { if (version == _showVersion) HidePanel(immediate: true); throw; }
        finally
        {
            if (ReferenceEquals(_showCancellation, cancellation)) _showCancellation = null;
            if (version == _showVersion) IsOpening = false;
        }
    }

    private void UpdateOpenPlacement()
    {
        if (_placement is not { } placement || _material is null) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var scale = TaskbarNativeMethods.GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0) return;

        var size = new Size(Width * scale, Height * scale);
        var position = LyricsControlPanelPlacement.Place(placement.Anchor, placement.WorkArea, size, scale, placement.CoverPosition);
        TaskbarNativeMethods.SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(position.X), (int)Math.Round(position.Y),
            (int)Math.Round(size.Width), (int)Math.Round(size.Height), TaskbarNativeMethods.SWP_NOZORDER | TaskbarNativeMethods.SWP_NOACTIVATE);
        _material.Position(GetPlaybackBounds(position, scale, size.Height), scale, hwnd);
        if (QueueCard.Visibility == Visibility.Visible)
        {
            _queueMaterial ??= CreateMaterial();
            _ = EnableWindow(_queueMaterial.Handle, false);
            _queueMaterial.Configure(NativeWindowTheme.IsLight, _materialBrightness, _materialTintOpacity, _materialBlurAmount);
            _queueMaterial.Position(GetQueueBounds(position, scale), scale, hwnd);
            if (!IsOpening && _queueMaterial.EnsureBelow(hwnd)) _queueMaterial.SetVisible(true);
        }
        else _queueMaterial?.SetVisible(false, immediate: true);
        if (PlayerExtensions.Visibility == Visibility.Visible)
        {
            if (_extensionMaterial is null)
            {
                _extensionMaterial = CreateMaterial();
                _ = EnableWindow(_extensionMaterial.Handle, false);
            }
            _extensionMaterial.Configure(NativeWindowTheme.IsLight, _materialBrightness, _materialTintOpacity, _materialBlurAmount);
            _extensionMaterial.Position(GetExtensionBounds(position, scale, size.Height), scale, hwnd);
        }
        if (!IsOpening) ShowExtensionMaterial(hwnd);
    }

    internal Rect GetPlaybackBounds(Point position, double scale, double height) =>
        new(position.X, position.Y + height - PlaybackHeight * scale, Surface.Width * scale, PlaybackHeight * scale);

    internal Rect GetQueueBounds(Point position, double scale) =>
        new(position.X, position.Y, Width * scale, QueueCard.Height * scale);

    internal Rect GetExtensionBounds(Point position, double scale, double height) =>
        new(position.X + (Surface.Width + PlayerExtensions.Margin.Left) * scale,
            position.Y + height - PlaybackHeight * scale, PlayerExtensions.Width * scale, PlaybackHeight * scale);

    private void ShowExtensionMaterial(IntPtr hwnd)
    {
        if (_extensionMaterial is not { } material) return;
        if (PlayerExtensions.Visibility != Visibility.Visible)
        {
            material.SetVisible(false, immediate: true);
            return;
        }
        if (material.EnsureBelow(hwnd)) material.SetVisible(true);
    }

    private enum MaterialPart { Playback, Tools, Queue }

    private async Task PrepareMaterialAsync(Rect bounds, double scale, IntPtr hwnd, CancellationToken cancellationToken,
        MaterialPart part = MaterialPart.Playback)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var appearance = (Light: NativeWindowTheme.IsLight, Brightness: _materialBrightness,
                TintOpacity: _materialTintOpacity, BlurAmount: _materialBlurAmount);
            var material = (part switch
            {
                MaterialPart.Tools => _extensionMaterial,
                MaterialPart.Queue => _queueMaterial,
                _ => _material
            })!;
            material.Configure(appearance.Light, appearance.Brightness, appearance.TintOpacity, appearance.BlurAmount);
            material.Position(bounds, scale, hwnd);
            using var preparation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            // A deadline selects the ordinary themed surface; it is not an opening delay.
            preparation.CancelAfter(TimeSpan.FromMilliseconds(250));
            try
            {
                await material.PrepareAsync(preparation.Token).WaitAsync(preparation.Token);
            }
            catch (Exception ex) when ((ex is OperationCanceledException && !cancellationToken.IsCancellationRequested) ||
                ex is COMException or InvalidOperationException or NotSupportedException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _retryMaterialOnNextOpen |= ex is OperationCanceledException;
                material.Dispose();
                var fallback = new FloatingMaterialFallbackWindow();
                if (part == MaterialPart.Tools) _extensionMaterial = fallback;
                else if (part == MaterialPart.Queue) _queueMaterial = fallback;
                else _material = fallback;
                _ = EnableWindow(fallback.Handle, false);
                Log.Diagnostic("CONTROL_PANEL", $"Material preparation unavailable; using themed fallback: {ex.GetType().Name}");
                continue;
            }
            cancellationToken.ThrowIfCancellationRequested();
            // Settings or system theme can change while the commit is pending.
            if (appearance == (NativeWindowTheme.IsLight, _materialBrightness, _materialTintOpacity, _materialBlurAmount)) return;
        }
    }

    private IFloatingPanelMaterial CreateMaterial()
    {
        if (!SystemParameters.HighContrast)
        {
            try
            {
                _compositor ??= new FloatingMaterialCompositor();
                var material = new FloatingMaterialWindow(_compositor);
                if (material.UsesBackdrop) return material;
                material.Dispose();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException or DllNotFoundException)
            { Log.Diagnostic("CONTROL_PANEL", $"Native material unavailable: {ex.GetType().Name}"); }
        }
        return new FloatingMaterialFallbackWindow();
    }

    internal void HidePanel(bool immediate = false)
    {
        StopQueue();
        _hoverTimer.Stop(); _hoverSource = null; _hoverLeftAt = null;
        if (IsClosing && !immediate) return;
        ++_showVersion;
        _showCancellation?.Cancel();
        var opening = IsOpening;
        IsOpening = false;
        _canDismissOnDeactivate = false;
        if (!IsVisible) { if (opening) Hidden?.Invoke(this, EventArgs.Empty); return; }
        IsClosing = true;
        // Let the source affordance fade with the panel, rather than after Hidden.
        Hiding?.Invoke(this, EventArgs.Empty);
        VisualRoot.IsHitTestVisible = false;
        NativeWindowInteraction.SetClickThrough(new WindowInteropHelper(this).Handle, true);
        _seeking = false; _pendingSeek = null;
        if (SeekSlider.IsMouseCaptureWithin) Mouse.Capture(null);
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        ShowKeyboardFocus = false;
        _extensions.SetVisible(false);
        _material?.SetVisible(false, immediate);
        _extensionMaterial?.SetVisible(false, immediate);
        _queueMaterial?.SetVisible(false, immediate);
        if (immediate) { FinishHide(); return; }
        FadeTo(0, FinishHide);
    }

    private void FadeTo(double opacity, Action? completed = null)
    {
        var version = _showVersion;
        // Even a zero-opacity exit must retain the source-click dismissal guard for its duration.
        FloatingPanelAnimation.Fade(VisualRoot, opacity > 0, immediate: false, () =>
        {
            if (!_disposed && version == _showVersion) completed?.Invoke();
        }, preserveDuration: true);
    }
    private void FinishHide()
    {
        FloatingPanelAnimation.Fade(VisualRoot, visible: false, immediate: true);
        _material?.SetVisible(false, immediate: true);
        _extensionMaterial?.SetVisible(false, immediate: true);
        _queueMaterial?.SetVisible(false, immediate: true);
        if (!IsVisible) return;
        Hide(); IsClosing = false; Hidden?.Invoke(this, EventArgs.Empty);
    }
    private void OnSourceInitialized(object? sender, EventArgs e) => TaskbarPlacementService.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    private void OnPanelVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => _extensions.SetVisible(IsVisible);
    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_canDismissOnDeactivate && _songMenu?.IsOpen != true) HidePanel();
    }
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!CanInteract) return;
        if (HandleQueueKey(e)) { e.Handled = true; return; }
        if (e.Key == Key.Escape && SearchBox.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            CloseSearch();
            QueueList.Focus();
            return;
        }
        if (e.Key == Key.Escape) { e.Handled = true; HidePanel(); return; }
        if (IsSuppressedSyntheticFavoriteKey(e.Key)) return;
        ShowKeyboardFocus = true;
    }
    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e) => ShowKeyboardFocus = false;
    private void OnThemeChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ApplyTheme);
    private void ApplyTheme()
    {
        if (_disposed) return;
        var light = NativeWindowTheme.IsLight;
        Resources["QueueHighlight"] = SystemParameters.HighContrast ? SystemColors.WindowBrush :
            new SolidColorBrush(light ? Color.FromArgb(25, 0, 103, 192) : Color.FromArgb(34, 96, 178, 247));
        Resources["PanelActionHover"] = SystemParameters.HighContrast ? SystemColors.HighlightBrush :
            new SolidColorBrush(light ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(26, 255, 255, 255));
        Resources["TranslationAccent"] = SystemParameters.HighContrast ? SystemColors.HighlightBrush :
            new SolidColorBrush(light ? Color.FromRgb(0, 92, 173) : Color.FromRgb(113, 196, 255));
        Resources["PanelForeground"] = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(28, 29, 32) : Color.FromRgb(246, 247, 248));
        Resources["PanelSubtle"] = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(98, 103, 113) : Color.FromRgb(169, 173, 181));
        Resources["PanelLine"] = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : new SolidColorBrush(light ? Color.FromRgb(186, 188, 192) : Color.FromRgb(98, 101, 106));
        Resources["PanelButton"] = SystemParameters.HighContrast ? SystemColors.HighlightBrush : new SolidColorBrush(light ? Color.FromRgb(41, 45, 52) : Color.FromRgb(238, 241, 245));
        Resources["PanelButtonText"] = SystemParameters.HighContrast ? SystemColors.HighlightTextBrush : new SolidColorBrush(light ? Colors.White : Color.FromRgb(32, 33, 36));
        PaintOpenApp();
        PaintPlaybackOrder();
        PaintFavorite();
        _material?.Configure(light, _materialBrightness, _materialTintOpacity, _materialBlurAmount);
        _extensionMaterial?.Configure(light, _materialBrightness, _materialTintOpacity, _materialBlurAmount);
        _queueMaterial?.Configure(light, _materialBrightness, _materialTintOpacity, _materialBlurAmount);
    }

    private void OnPrevious(object sender, RoutedEventArgs e) { if (CanInteract && PreviousButton.IsEnabled) _execute(MediaHotkeyAction.PreviousTrack); }
    private void OnPlay(object sender, RoutedEventArgs e) { if (CanInteract && PlayButton.IsEnabled) _execute(MediaHotkeyAction.TogglePlayPause); }
    private void OnNext(object sender, RoutedEventArgs e) { if (CanInteract && NextButton.IsEnabled) _execute(MediaHotkeyAction.NextTrack); }
    private void OnSeekStarted(object sender, MouseButtonEventArgs e)
    {
        if (!CanInteract || !SeekSlider.IsEnabled) return;
        _seeking = true;
        _seekIdentity = _trackIdentity;
    }
    private void OnSeekFinished(object sender, MouseButtonEventArgs e) => CommitSeek();
    private void OnSeekKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (IsSeekKey(e.Key))
        { _seeking = true; _seekIdentity = _trackIdentity; }
    }
    private void OnSeekKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_seeking && IsSeekKey(e.Key)) CommitSeek();
    }
    private static bool IsSeekKey(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down
        or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    private void CommitSeek()
    {
        if (CanInteract && _seeking && SeekSlider.IsEnabled && _seekIdentity == _trackIdentity)
        {
            var target = SliderPosition;
            // Hold the local value while SMTC still reports the position before this seek.
            // Publish the pending target before calling out, including for synchronous updates.
            _pendingSeek = target;
            _pendingSeekStarted = _timeProvider.GetTimestamp();
            _seek(target);
        }
        _seeking = false;
    }

    private bool CanApplyTimeline(TimeSpan position)
    {
        if (_pendingSeek is not { } target) return true;
        var elapsed = _timeProvider.GetElapsedTime(_pendingSeekStarted);
        var expected = Math.Min(_duration.TotalSeconds, target.TotalSeconds + (_playing ? elapsed.TotalSeconds : 0));
        if (elapsed < TimeSpan.FromSeconds(2) && Math.Abs(position.TotalSeconds - expected) > 0.5)
            return false;
        _pendingSeek = null;
        return true;
    }
    private void OnSeekValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => PaintTime();
    private TimeSpan SliderPosition => TimeSpan.FromMilliseconds(Math.Round(SeekSlider.Value / 1000 * _duration.TotalMilliseconds));
    private void PaintTime()
    {
        if (ElapsedText is null) return;
        var position = SliderPosition;
        ElapsedText.Text = FormatTime(position);
        DurationText.Text = FormatTime(_duration);
        AutomationProperties.SetHelpText(SeekSlider, $"{ElapsedText.Text} / {DurationText.Text}");
    }
    private static string FormatTime(TimeSpan value) => value.ToString(value.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", System.Globalization.CultureInfo.InvariantCulture);
    public void Dispose()
    {
        if (_disposed) return;
        Close();
        GC.SuppressFinalize(this);
    }

    protected override void OnClosed(EventArgs e)
    {
        _disposed = true; ++_showVersion;
        _playRequest?.Cancel();
        _queueEdit?.Cancel();
        StopQueue();
        _queueRefresh.Tick -= OnQueueRefresh;
        _queueMaterial?.Dispose();
        _showCancellation?.Cancel();
        _hoverTimer.Stop();
        _hoverTimer.Tick -= OnHoverTick;
        FloatingPanelAnimation.Fade(VisualRoot, visible: false, immediate: true);
        SourceInitialized -= OnSourceInitialized; Deactivated -= OnDeactivated;
        IsVisibleChanged -= OnPanelVisibilityChanged;
        PreviewKeyDown -= OnPreviewKeyDown; PreviewMouseDown -= OnPreviewMouseDown;
        NativeWindowTheme.ThemeChanged -= OnThemeChanged;
        SeekSlider.RemoveHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnSeekStarted));
        SeekSlider.RemoveHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnSeekFinished));
        _extensions.Changed -= PaintPlayerExtensions;
        _extensions.Dispose();
        _extensionMaterial?.Dispose(); _material?.Dispose(); _compositor?.Dispose(); _hoverSource = null;
        base.OnClosed(e);
    }
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out TaskbarNativeMethods.NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(TaskbarNativeMethods.NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnableWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool enabled);
}
