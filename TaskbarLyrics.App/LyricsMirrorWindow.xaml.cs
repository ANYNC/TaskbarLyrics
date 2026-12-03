using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal partial class LyricsMirrorWindow : Window, IDisposable
{
    private readonly NativeLyricsSurface _surface = new();
    private readonly List<LyricsPresentationCommand> _initialPresentation = [];
    private readonly EmbeddedTaskbarAnchor _embeddedTaskbarAnchor = new();
    private readonly SmartTopmostController _smartTopmostController;
    private readonly Action<Window, Rect, DisplayMonitor, Action<bool>, ControlPanelTriggerArea, ControlPanelActivation> _onCoverClicked;
    private readonly FloatingWindowPlacement _floatingPlacement;
    private readonly LyricsRegionVisibilityController _regionVisibility;
    private DisplayMonitor _displayMonitor;
    private AppSettings _settings = new();
    private bool _surfaceReady;
    private bool _isDisposed;
    private bool _isContentVisible = true;
    private readonly LyricsDisplayDiagnostics _displayDiagnostics;
    internal LyricBackgroundSampler BackgroundSampler { get; }

    public LyricsMirrorWindow(DisplayMonitor displayMonitor, Action<Window, Rect, DisplayMonitor, Action<bool>, ControlPanelTriggerArea, ControlPanelActivation> onCoverClicked,
        IAppCompositionRoot compositionRoot)
    {
        InitializeComponent();
        LyricsSurfaceHost.Children.Add(_surface);
        BackgroundSampler = new(_surface);
        _displayDiagnostics = new LyricsDisplayDiagnostics(this);
        _embeddedTaskbarAnchor.AttachmentLost += OnEmbeddedAttachmentLost;
        _regionVisibility = new LyricsRegionVisibilityController(Dispatcher,
            (generation, phase) => _surface.SetRegion(generation, phase, TaskbarPlacementService.GetTaskbarEdge(DisplayMonitor)),
            (visible, interactive) =>
            {
                RootBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                RootBorder.IsHitTestVisible = interactive;
                CoverHitSurface.Opacity = LyricsHitSurface.Opacity = interactive ? 1 : 0;
                if (visible) UpdateLayout();
            });
        _surface.RegionCompleted += _regionVisibility.Complete;
        _floatingPlacement = compositionRoot.CreateFloatingWindowPlacement(this);
        _floatingPlacement.Refresh(displayMonitor);
        _surface.BackgroundRequested += sample => TaskObserver.Observe(BackgroundSampler.SampleAsync(_surface, sample,
            () => !_isDisposed && IsContentVisible && !_floatingPlacement.IsDragging && !SystemParameters.HighContrast),
            "adaptive mirror lyric color");
        _onCoverClicked = onCoverClicked;
        _surface.PanelTriggered += (bounds, area, activation) =>
            _onCoverClicked(this, bounds, DisplayMonitor, SetControlPanelOpen, area, activation);
        _smartTopmostController = new SmartTopmostController(this);
        _displayMonitor = displayMonitor;
        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += OnIsVisibleChanged;
        Closed += OnClosed;
        RecordDisplayDiagnostics("Created");
    }

    internal bool IsEmbeddedInTaskbar => _embeddedTaskbarAnchor.IsAttached;
    internal bool HasPresentedFloatingSurface => IsLoaded && _settings.UseFloatingWindow;
    internal bool NeedsWindowReplacement { get; private set; }
    internal event EventHandler? RecreateWindowRequested;
    internal DisplayMonitor DisplayMonitor => _settings.UseFloatingWindow ? _floatingPlacement.Display ?? _displayMonitor : _displayMonitor;
    internal bool IsContentVisible => _isContentVisible && _surfaceReady && _regionVisibility.IsInteractive;
    internal LyricsRegionVisibilityController RegionVisibility => _regionVisibility;

    internal void RecordDisplayDiagnostics(string stage, bool capture = false)
    {
        if (!LyricsDisplayDiagnostics.Enabled) return;
        string ReadState() => $"Target='{_displayMonitor.Id}' Bounds={_displayMonitor.Bounds} " +
            $"Disposed={_isDisposed} RecreateRequested={NeedsWindowReplacement} SurfaceReady={_surfaceReady} " +
            $"ContentVisible={_isContentVisible} Region={_regionVisibility.Phase} TaskbarAvoidanceEnabled={_settings.TaskbarAvoidanceEnabled}";
        _displayDiagnostics.Record(stage, ReadState());
        if (capture)
            TaskObserver.Observe(_displayDiagnostics.CaptureAsync(stage, () =>
                new LyricsDisplaySnapshot(RootBorder, _surface, ReadState())), "mirror display diagnostic snapshot");
    }

    private void OnEmbeddedAttachmentLost(object? sender, EventArgs e) => RequestWindowReplacement();

    private void RequestWindowReplacement()
    {
        if (_isDisposed || NeedsWindowReplacement) return;
        NeedsWindowReplacement = true;
        RecordDisplayDiagnostics("RecreationRequested");
        Hide();
        _embeddedTaskbarAnchor.Detach(keepHidden: true);
        RecreateWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    internal Rect GetCoverBounds() => NativeWindowInteraction.GetScreenBounds(CoverHitSurface);
    internal FloatingWindowSize GetFloatingSize() => FloatingWindowSize.FromSettings(_settings);
    internal void RememberFloatingPosition() => _floatingPlacement.RememberCurrentPosition();

    internal void SetFloatingLockState(bool locked, bool hovered) => _surface.SetFloatingLockState(locked, hovered);

    internal void SetFloatingControlSurface(bool open, bool light)
    {
        if (_isDisposed) return;
        RootBorder.Background = _settings.UseFloatingWindow
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0)) : System.Windows.Media.Brushes.Transparent;
        RootBorder.CornerRadius = new CornerRadius(8);
        _surface.SetFloatingControls(open, light);
    }

    public void SetDisplayMonitor(DisplayMonitor displayMonitor)
    {
        _displayMonitor = displayMonitor;
        _floatingPlacement.Refresh(displayMonitor);
    }

    internal void DragFloatingWindow()
    {
        _floatingPlacement.Drag();
        if (_isDisposed) return;

        ApplySettings(_settings, keepControlPanelOpen: true);
        if (_settings.ForegroundColorMode == ForegroundColorMode.Background && _surfaceReady)
        {
            _surface.RequestBackgroundSample();
        }
    }

    public void ApplySettings(AppSettings settings, bool keepControlPanelOpen = false, bool preserveFloatingPosition = false,
        Rect? floatingResizeAnchor = null)
    {
        if (_isDisposed || NeedsWindowReplacement) return;
        if (!settings.UseFloatingWindow && HasPresentedFloatingSurface)
        {
            RequestWindowReplacement();
            return;
        }
        _settings = settings.Clone();
        BackgroundSampler.Configure(_settings.ForegroundColorMode == ForegroundColorMode.Background);
        _floatingPlacement.Configure(_settings);
        if (_floatingPlacement.IsDragging) return;
        var display = DisplayMonitor;
        if (!keepControlPanelOpen) SetFloatingControlSurface(false, false);
        _smartTopmostController.ApplySettings(
            _settings.UseFloatingWindow,
            _settings.FloatingWindowLayer,
            display.Bounds);
        var pixelsPerDip = display.PixelsPerDip;
        var taskbar = TaskbarPlacementService.GetTaskbarBounds(_displayMonitor, pixelsPerDip);
        var metrics = LyricsLayoutMetrics.Create(_settings, pixelsPerDip, taskbar);
        var width = !_settings.UseFloatingWindow
            ? AppSettings.ClampEffectiveWindowWidth(
                _settings.GetWindowWidth(),
                TaskbarEmbeddingLayoutPolicy.FromDisplay(_displayMonitor).MaxWidth)
            : AppSettings.ClampEffectiveWindowWidth(
                _settings.GetWindowWidth(),
                display.WorkAreaWidth / pixelsPerDip);
        if (_settings.UseFloatingWindow && floatingResizeAnchor is { } anchor)
            FloatingWindowPlacement.ResizeFromBottom(this, width, metrics.DesiredWindowHeight, anchor, display);
        else
        {
            Width = width;
            Height = metrics.DesiredWindowHeight;
        }
        RootBorder.Padding = new Thickness(
            metrics.HostHorizontalPadding,
            metrics.HostVerticalPadding,
            metrics.HostHorizontalPadding,
            metrics.HostVerticalPadding);
        LyricsContentRoot.MinHeight = metrics.MinimumContentHeight;
        CoverHitSurface.Width = metrics.CoverSize;
        CoverHitSurface.Height = metrics.CoverSize;
        var coverOnRight = _settings.CoverPosition == CoverPosition.Right;
        CoverHitSurface.VerticalAlignment = metrics.IsVertical
            ? coverOnRight ? VerticalAlignment.Bottom : VerticalAlignment.Top : VerticalAlignment.Center;
        CoverHitSurface.HorizontalAlignment = metrics.IsVertical ? System.Windows.HorizontalAlignment.Center : coverOnRight
            ? System.Windows.HorizontalAlignment.Right
            : System.Windows.HorizontalAlignment.Left;
        CoverHitSurface.Margin = metrics.IsVertical ? new Thickness(0) : coverOnRight
            ? new Thickness(0, 0, metrics.LayoutHorizontalPadding, 0)
            : new Thickness(metrics.LayoutHorizontalPadding, 0, 0, 0);
        CoverHitSurface.Visibility = _settings.ShowCover ? Visibility.Visible : Visibility.Collapsed;
        LyricsControlPanelInputSurface.Apply(LyricsHitSurface, _settings, metrics);
        LyricsSurfaceHost.Margin = new Thickness(0, 0, 0, -metrics.ViewportDescenderBuffer);
        _surface.ApplyStyle(_settings, metrics);
        var attachResult = !_settings.UseFloatingWindow
            ? _embeddedTaskbarAnchor.Attach(this, _settings, _displayMonitor)
            : EmbeddedTaskbarAttachResult.Unavailable;
        if (attachResult == EmbeddedTaskbarAttachResult.WindowReplacementRequired ||
            (_embeddedTaskbarAnchor.IsAttached && !EmbeddedTaskbarEmbeddingPolicy.ShouldKeepEmbedded(attachResult)))
        {
            RequestWindowReplacement();
            return;
        }
        if (EmbeddedTaskbarEmbeddingPolicy.ShouldKeepEmbedded(attachResult))
        {
            return;
        }

        _embeddedTaskbarAnchor.Detach();
        if (!_settings.UseFloatingWindow || (!preserveFloatingPosition && !_floatingPlacement.TryRestore()))
            TaskbarPlacementService.Anchor(this, _settings, display);
    }

    public void SetContentVisibility(bool isVisible)
    {
        if (_isContentVisible == isVisible)
        {
            return;
        }

        _isContentVisible = isVisible;
        _regionVisibility.SetVisible(isVisible);
    }

    public void ApplyPresentationCommand(LyricsPresentationCommand command)
    {
        if (_isDisposed) return;
        if (!_surfaceReady)
        {
            _initialPresentation.Add(command);
            return;
        }
        command.Apply(_surface);
        if (command.IsFrame) _regionVisibility.OnFrameDispatched();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_floatingPlacement.IsDragging) ApplySettings(_settings);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        RecordDisplayDiagnostics("Dispose");
        _displayDiagnostics.Dispose();
        BackgroundSampler.Configure(false);
        _regionVisibility.Dispose();
        Loaded -= OnLoaded;
        SourceInitialized -= OnSourceInitialized;
        IsVisibleChanged -= OnIsVisibleChanged;
        Closed -= OnClosed;
        _surface.Dispose();
        LyricsSurfaceHost.Children.Clear();
        _initialPresentation.Clear();
        _embeddedTaskbarAnchor.AttachmentLost -= OnEmbeddedAttachmentLost;
        _embeddedTaskbarAnchor.Dispose();
        _smartTopmostController.Dispose();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_surfaceReady || _isDisposed) return;
        _surfaceReady = true;
        _regionVisibility.OnSurfaceReady();
        foreach (var command in _initialPresentation) ApplyPresentationCommand(command);
        _initialPresentation.Clear();
        BackgroundSampler.ReplayPanelHold();
        RecordDisplayDiagnostics("SurfaceReady", capture: true);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            TaskbarPlacementService.ApplyToolWindowStyle(source.Handle);
        }

        ApplySettings(_settings);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        RecordDisplayDiagnostics("VisibilityChanged", capture: true);
        _smartTopmostController.OnWindowVisibilityChanged(IsVisible);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    internal void SetControlPanelOpen(bool open) => _surface.SetPanelOpen(open);

    internal void ReloadForUiLanguage() => _surface.RefreshAutomationName();
}
