using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Media = System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;
using TaskbarLyrics.Core.Utilities;
using Size = System.Windows.Size;

namespace TaskbarLyrics.App;

public partial class MainWindow : Window, IDisposable
{
    private static readonly TimeSpan ActivePlaybackPollingInterval = TimeSpan.FromMilliseconds(60);
    private static readonly TimeSpan IdlePlaybackPollingInterval = TimeSpan.FromSeconds(1);

    private readonly IMusicSessionProvider _musicSessionProvider;
    private readonly IMediaPlaybackController _mediaPlaybackController;
    private readonly IPlayerRecognitionController _playerRecognitionController;
    private readonly IAppCompositionRoot _compositionRoot;
    private readonly FloatingWindowPlacement _floatingPlacement;
    private readonly TrackLyricOffsetStore _trackLyricOffsetStore;
    private readonly Action _openSettings;
    private readonly Action _toggleTranslation;
    private readonly SystemAudioSpectrumService _audioSpectrumService = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _spectrumTimer;
    private readonly TaskbarPlacementService _taskbarPlacementService = new();
    private readonly EmbeddedTaskbarAnchor _embeddedTaskbarAnchor = new();
    private readonly SmartTopmostController _smartTopmostController;
    private LocalMediaCoverProvider? _localMediaCoverProvider;
    private Media.Color _primaryTextColor = Media.Colors.White;
    private readonly LyricBackgroundSampler _backgroundSampler;
    private LyricSyncService _lyricSyncService;
    private string _currentLine = Text.T("UI_TaskbarLyricsStarted");
    private string _nextLine = Text.T("UI_WaitingForLyrics");
    private string _currentTranslation = string.Empty;
    private string _nextTranslation = string.Empty;
    private bool _hasTrackTranslation;
    private double _lastLineProgress;
    private double? _lastWordScanProgress;
    private readonly CoverVisualTransitionState _coverVisualTransition = new();
    private readonly CoverFallbackIconResolver _coverFallbackIconResolver = new();
    private string? _currentCoverDataUri;
    private string _currentCoverFallbackIconDataUri = string.Empty;
    private LyricsControlPanelWindow? _controlPanelWindow;
    private Action<bool>? _setControlPanelOpen;
    private DateTimeOffset _lastControlPanelClosedUtc;
    private string _lastPushedFallbackCoverIdentity = string.Empty;
    private string? _lastLocalCoverLookupIdentity;
    private DateTimeOffset _nextLocalCoverLookupUtc;
    private float[] _spectrumSilence = new float[SpectrumTuningSettings.DefaultBarCount];
    private bool _spectrumPreviewEnabled;
    private bool _isSpectrumCaptureRequested;
    private SmtcTimelineMonitorWindow? _smtcTimelineMonitorWindow;
    private bool _surfaceReady;
    private readonly NativeLyricsSurface _surface = new();
    private bool _isTimerTickRunning;
    private bool _isCurrentFramePureMusic;
    private bool _isCurrentPlaybackPlaying;
    private LyricsPresentationScene _lyricsPresentationScene = LyricsPresentationScene.Message;
    private SpectrumTuningSettings _spectrumTuningSettings = SpectrumTuningSettings.CreateDefault();
    private int _lastLineIndex = -1;
    private string _lastTrackId = string.Empty;
    private string _lastCoverVisualDiagnosticsKey = string.Empty;
    private string? _lastDiagnosticsTrackId;
    private bool? _lastDiagnosticsIsPlaying;
    private string? _lastDiagnosticsLyricSource;
    private DateTimeOffset _nextSpectrumDiagnosticsLogUtc;
    private string _lastSpectrumDiagnosticsKey = string.Empty;
    private AppSettings _currentSettings = new();
    private TrackInfo? _currentTrack;
    private TimeSpan _currentPlaybackPosition;
    private bool _canSeek;
    private readonly LyricsContentVisibilityStateMachine _lyricsContentVisibilityState = new();
    private readonly LyricsRegionVisibilityController _regionVisibility;
    private readonly PlaybackSnapshotStabilityGate _playbackSnapshotStabilityGate = new();
    private bool _hasAppliedSettings;
    private bool _isLyricsContentVisible = true;
    private bool _awaitingPlaybackEntryFrame;
    private int _displayLayoutRefreshPending;
    private int _isDisposed;
    private bool _windowRecreationRequested;
    private bool _isClosingFromHost;
    private DisplayMonitor? _displayMonitor;

    internal event Action<LyricsPresentationCommand>? PresentationCommandCreated;

    internal event EventHandler<LyricsContentVisibilityChangedEventArgs>? LyricsContentVisibilityChanged;

    internal event EventHandler? RecreateWindowRequested;

    internal DisplayMonitor? DisplayMonitor => _displayMonitor;

    internal bool IsLyricsContentVisible => _isLyricsContentVisible;

    internal MainWindow(TrackLyricOffsetStore trackLyricOffsetStore, IAppCompositionRoot compositionRoot,
        Action openSettings, Action toggleTranslation)
    {
        InitializeComponent();
        LyricsSurfaceHost.Children.Add(_surface);
        _backgroundSampler = new(_surface);
        _surface.PanelTriggered += OnCoverClick;
        _displayDiagnostics = new LyricsDisplayDiagnostics(this);
        _embeddedTaskbarAnchor.AttachmentLost += OnEmbeddedAttachmentLost;
        _regionVisibility = new LyricsRegionVisibilityController(Dispatcher,
            (generation, phase) => _surface.SetRegion(generation, phase, TaskbarPlacementService.GetTaskbarEdge(PlacementDisplay)),
            (visible, interactive) =>
            {
                RootBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                RootBorder.IsHitTestVisible = interactive;
                CoverHitSurface.Opacity = LyricsHitSurface.Opacity = interactive ? 1 : 0;
                if (visible) UpdateLayout();
                if (!interactive) CloseControlPanel();
            });
        _surface.RegionCompleted += _regionVisibility.Complete;
        _compositionRoot = compositionRoot;
        _floatingPlacement = compositionRoot.CreateFloatingWindowPlacement(this);
        _smartTopmostController = new SmartTopmostController(this);
        InitializeFloatingControls();
        _surface.BackgroundRequested += sample => TaskObserver.Observe(_backgroundSampler.SampleAsync(_surface, sample,
            () => _isLyricsContentVisible && _regionVisibility.IsInteractive && _surfaceReady &&
                !_floatingPlacement.IsDragging && !SystemParameters.HighContrast), "adaptive lyric color");


        _trackLyricOffsetStore = trackLyricOffsetStore;
        _openSettings = openSettings;
        _toggleTranslation = toggleTranslation;
        var musicServices = _compositionRoot.CreateMusicSessionServices();
        _musicSessionProvider = musicServices.SessionProvider;
        _mediaPlaybackController = musicServices.PlaybackController;
        _playerRecognitionController = musicServices.PlayerRecognitionController;
        _lyricSyncService = _compositionRoot.CreateLyricSyncService(new AppSettings(), _trackLyricOffsetStore);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = ActivePlaybackPollingInterval
        };

        _timer.Tick += OnTimerTick;
        _spectrumTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _spectrumTimer.Tick += OnSpectrumTimerTick;

        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        IsVisibleChanged += OnIsVisibleChanged;
        Closing += OnClosing;
        Closed += OnClosed;
        NativeWindowTheme.ThemeChanged += OnCoverThemeChanged;

        if (System.Windows.Application.Current is App app)
        {
            ApplySettings(app.Settings);
        }
        RecordDisplayDiagnostics("Created");
    }

    public void ApplySettings(AppSettings settings, bool keepControlPanelOpen = false, bool preserveFloatingPosition = false,
        Rect? floatingResizeAnchor = null)
    {
        if (_windowRecreationRequested || Volatile.Read(ref _isDisposed) != 0) return;
        if (_currentSettings.UseFloatingWindow && !settings.UseFloatingWindow && IsLoaded)
        {
            // A shown floating lyrics surface can go blank after SetParent succeeds.
            // Attach a fresh HWND before its first paint instead.
            DetachAndRequestRecreation("Switching from floating to embedded lyrics; requesting a fresh window before attaching.");
            return;
        }
        var snapshot = settings.Clone();
        var changes = AppSettingsChangeSet.Create(_currentSettings, snapshot, !_hasAppliedSettings);
        var panelTriggersChanged = _currentSettings.ControlPanelTriggerMethod != snapshot.ControlPanelTriggerMethod ||
            _currentSettings.ControlPanelTriggerCover != snapshot.ControlPanelTriggerCover ||
            _currentSettings.ControlPanelTriggerLyrics != snapshot.ControlPanelTriggerLyrics;
        _currentSettings = snapshot;
        _backgroundSampler.Configure(snapshot.ForegroundColorMode == ForegroundColorMode.Background);
        _floatingPlacement.Configure(snapshot);
        _hasAppliedSettings = true;
        var animateLyricsTransition = true;

        // Display recovery replays identical settings. Preserve an existing hover
        // session unless an actual setting requires closing/rebuilding the panel.
        if (!keepControlPanelOpen && (!snapshot.GetEnableControlPanel() || panelTriggersChanged || changes.WindowLayoutChanged || changes.LyricsLayoutChanged || changes.TaskbarEmbeddingChanged))
        {
            CloseControlPanel();
        }

        if (changes.PlayerRecognitionChanged)
        {
            _playerRecognitionController.SetRecognitionOrder(
                snapshot.SourceRecognitionOrder,
                _compositionRoot.GetEnabledPlayerSources(snapshot),
                snapshot.CustomPlayerSources.Select(source => source.SourceAppUserModelId).ToArray());
        }

        var resizeFromBottom = false;
        if (snapshot.UseFloatingWindow && floatingResizeAnchor is { } anchor && PlacementDisplay is { } display)
        {
            resizeFromBottom = true;
            var metrics = CreateLayoutMetrics(snapshot);
            FloatingWindowPlacement.ResizeFromBottom(this,
                AppSettings.ClampEffectiveWindowWidth(snapshot.GetWindowWidth(), GetTargetWorkAreaWidth()),
                Math.Min(metrics.DesiredWindowHeight, display.Height), anchor, display);
        }
        else if (changes.WindowLayoutChanged || changes.LyricsLayoutChanged || changes.TaskbarEmbeddingChanged)
        {
            Width = !snapshot.UseFloatingWindow
                ? AppSettings.ClampEffectiveWindowWidth(
                    snapshot.GetWindowWidth(),
                    GetTargetTaskbarWidth())
                : AppSettings.ClampEffectiveWindowWidth(
                    snapshot.GetWindowWidth(),
                    GetTargetWorkAreaWidth());
        }

        if (changes.LyricsLayoutChanged)
        {
            ApplyHostLayout(CreateLayoutMetrics(snapshot), resizeWindow: !resizeFromBottom);
        }

        if (changes.LocalMediaLibraryChanged)
        {
            ReconfigureLocalMedia(snapshot);
        }

        if (changes.VisualStyleChanged)
        {
            ApplyVisualStyle(snapshot, keepControlPanelOpen);
        }

        if (changes.LyricSyncServiceChanged)
        {
            RebuildLyricSyncService(snapshot);
        }

        if (changes.SearchStatusDisplayChanged &&
            LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(snapshot))
        {
            _lyricSyncService.Reset();
            _lastLineIndex = -1;
        }

        if (changes.SpectrumDisplayChanged)
        {
            if (!snapshot.GetLyricsFallback().UsesSpectrum)
            {
                _isCurrentFramePureMusic = false;
                _lyricsPresentationScene = ResolveCurrentLyricsPresentationScene();
            }

            UpdateSpectrumCaptureState();
        }

        if (changes.AutoHideWhenNoPlaybackChanged || changes.IsInitialApplication)
        {
            var visibilityTransition = _lyricsContentVisibilityState.ApplySettings(
                snapshot.AutoHideWhenNoPlayback,
                DateTimeOffset.UtcNow);
            ApplyLyricsContentVisibility(visibilityTransition);
            if (_lyricsContentVisibilityState.IsConfirmedNoPlayback)
            {
                ApplyNoPlaybackPresentation(visibilityTransition);
                animateLyricsTransition = !visibilityTransition.PresentationChanged;
            }
        }

        if ((!preserveFloatingPosition || !snapshot.UseFloatingWindow) &&
            (changes.WindowLayoutChanged || changes.LyricsLayoutChanged || changes.TaskbarEmbeddingChanged))
        {
            // AnchorToTaskbar owns the detach: leaving an established embedding
            // requests window recreation from the host instead of reusing this HWND.
            AnchorToTaskbar();
            AttachToTaskbarHost();
        }

        if (changes.VisualStyleChanged || changes.SearchStatusDisplayChanged)
        {
            PresentStyle(snapshot);
        }

        PresentLyrics(animateLyricsTransition);
    }

    internal void SetDisplayMonitor(DisplayMonitor displayMonitor)
    {
        var floatingDisplayChanged = _floatingPlacement.Refresh(displayMonitor);
        if (!RequiresDisplayReposition(_displayMonitor, displayMonitor) && !floatingDisplayChanged)
        {
            return;
        }

        CloseControlPanel();
        _displayMonitor = displayMonitor;
        RecordDisplayDiagnostics("DisplayTargetChanged", capture: true);
        if (!_hasAppliedSettings)
        {
            return;
        }

        Width = !_currentSettings.UseFloatingWindow
            ? AppSettings.ClampEffectiveWindowWidth(
                _currentSettings.GetWindowWidth(),
                GetTargetTaskbarWidth())
            : AppSettings.ClampEffectiveWindowWidth(
                _currentSettings.GetWindowWidth(),
                GetTargetWorkAreaWidth());
        ApplyHostLayout(CreateLayoutMetrics(_currentSettings));
        AnchorToTaskbar();
        AttachToTaskbarHost();
        PresentStyle(_currentSettings);
    }

    internal static bool RequiresDisplayReposition(DisplayMonitor? current, DisplayMonitor next) =>
        current is null ||
        !string.Equals(current.Id, next.Id, StringComparison.OrdinalIgnoreCase) ||
        current.Bounds != next.Bounds ||
        current.WorkArea != next.WorkArea ||
        current.PixelsPerDip != next.PixelsPerDip;

    internal void ReplayPresentationState()
    {
        PresentStyle(_currentSettings);
        PresentLyrics();
        PresentCover();
        PresentSpectrumTuning(_spectrumTuningSettings);
    }

    private DisplayMonitor? PlacementDisplay => _currentSettings.UseFloatingWindow ? _floatingPlacement.Display ?? _displayMonitor : _displayMonitor;

    private double GetTargetWorkAreaWidth() =>
        PlacementDisplay is null
            ? SystemParameters.WorkArea.Width
            : PlacementDisplay.WorkAreaWidth / PlacementDisplay.PixelsPerDip;

    private double GetTargetTaskbarWidth()
    {
        if (_displayMonitor is null)
        {
            return SystemParameters.WorkArea.Width;
        }

        return TaskbarEmbeddingLayoutPolicy.FromDisplay(_displayMonitor).MaxWidth;
    }

    private void ReconfigureLocalMedia(AppSettings settings)
    {
        var previousProvider = _localMediaCoverProvider;
        _localMediaCoverProvider = _compositionRoot.CreateLocalMediaCoverProvider(settings);
        previousProvider?.Dispose();
        _lastLocalCoverLookupIdentity = null;
        _nextLocalCoverLookupUtc = default;
    }

    private void ApplyVisualStyle(AppSettings settings, bool keepControlPanelOpen = false)
    {
        LyricsControlPanelInputSurface.Apply(LyricsHitSurface, settings, CreateLayoutMetrics(settings));
        try
        {
            var brush = (Media.Brush?)new Media.BrushConverter().ConvertFromString(ForegroundColorPolicy.GetRenderColor(settings));
            _primaryTextColor = brush is Media.SolidColorBrush solid
                ? solid.Color
                : Media.Colors.White;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or NotSupportedException)
        {
            _primaryTextColor = Media.Colors.White;
        }

        RootBorder.Background = keepControlPanelOpen
            ? new Media.SolidColorBrush(Media.Color.FromArgb(1, 0, 0, 0)) : Media.Brushes.Transparent;
        RootBorder.BorderBrush = Media.Brushes.Transparent;
        RootBorder.BorderThickness = new Thickness(0);
        if (!keepControlPanelOpen) _floatingControls?.Close();
        _floatingControls?.Configure(FloatingControlsLight, settings.FloatingPanelBrightness, settings.FloatingPanelTintOpacity, settings.FloatingPanelBlurAmount);
        _controlPanelWindow?.ConfigureMaterial(settings.EmbeddedPanelBrightness, settings.EmbeddedPanelTintOpacity, settings.EmbeddedPanelBlurAmount);
        _floatingControls!.ShowPlaybackControls = settings.EnableFloatingControlPanel;
        _floatingControls.ShowBackground = settings.ShowFloatingBackground;
        _floatingControls.Enabled = settings.UseFloatingWindow;
        if (!keepControlPanelOpen) SetFloatingControlSurface(false, false);
    }

    private void ApplyHostLayout(LyricsLayoutMetrics metrics, bool resizeWindow = true)
    {
        if (resizeWindow) Height = Math.Min(metrics.DesiredWindowHeight, PlacementDisplay?.Height ?? metrics.DesiredWindowHeight);
        RootBorder.Padding = new Thickness(
            metrics.HostHorizontalPadding,
            metrics.HostVerticalPadding,
            metrics.HostHorizontalPadding,
            metrics.HostVerticalPadding);
        LyricsContentRoot.MinHeight = metrics.MinimumContentHeight;
        CoverHitSurface.Width = metrics.CoverSize;
        CoverHitSurface.Height = metrics.CoverSize;
        var coverOnRight = _currentSettings.CoverPosition == CoverPosition.Right;
        CoverHitSurface.VerticalAlignment = metrics.IsVertical
            ? coverOnRight ? VerticalAlignment.Bottom : VerticalAlignment.Top : VerticalAlignment.Center;
        CoverHitSurface.HorizontalAlignment = metrics.IsVertical ? System.Windows.HorizontalAlignment.Center : coverOnRight
            ? System.Windows.HorizontalAlignment.Right
            : System.Windows.HorizontalAlignment.Left;
        CoverHitSurface.Margin = metrics.IsVertical ? new Thickness(0) : coverOnRight
            ? new Thickness(0, 0, metrics.LayoutHorizontalPadding, 0)
            : new Thickness(metrics.LayoutHorizontalPadding, 0, 0, 0);
        CoverHitSurface.Visibility = _currentSettings.ShowCover ? Visibility.Visible : Visibility.Collapsed;
        LyricsControlPanelInputSurface.Apply(LyricsHitSurface, _currentSettings, metrics);
        LyricsSurfaceHost.Margin = new Thickness(0, 0, 0, -metrics.ViewportDescenderBuffer);
    }

    private void RebuildLyricSyncService(AppSettings settings)
    {
        var nextService = _compositionRoot.CreateLyricSyncService(settings, _trackLyricOffsetStore);
        var currentService = _lyricSyncService;
        _lyricSyncService = nextService;
        currentService.Dispose();
    }

    internal CurrentTrackLyricsContext? GetCurrentTrackLyricsContextSnapshot()
    {
        var lyricSource = _lyricSyncService.CurrentLyricSourceApp;
        return _currentTrack is null
            ? null
            : new CurrentTrackLyricsContext(_currentTrack, lyricSource ?? string.Empty);
    }

    internal bool TryApplyResolvedLyrics(TrackInfo diagnosticTrack, ResolvedLyrics resolved)
    {
        ArgumentNullException.ThrowIfNull(diagnosticTrack);
        ArgumentNullException.ThrowIfNull(resolved);
        if (_currentTrack is null ||
            !string.Equals(
                LyricSyncService.BuildStableTrackIdentity(_currentTrack),
                LyricSyncService.BuildStableTrackIdentity(diagnosticTrack),
                StringComparison.Ordinal))
        {
            return false;
        }

        return _lyricSyncService.TryApplyResolvedLyrics(_currentTrack, resolved);
    }

    internal Task ExecuteMediaHotkeyAsync(MediaHotkeyAction action, CancellationToken cancellationToken)
    {
        return _mediaPlaybackController.ExecuteAsync(action, cancellationToken);
    }

    internal void ToggleControlPanelNear(Rect triggerBoundsPx, DisplayMonitor targetDisplay, Action<bool> setExpanded, Window? source = null,
        ControlPanelTriggerArea area = ControlPanelTriggerArea.Cover, ControlPanelActivation activation = ControlPanelActivation.Click)
    {
        if (!_regionVisibility.IsInteractive || !_currentSettings.CanTriggerControlPanel(area, activation)) return;
        if (_currentSettings.UseFloatingWindow)
        {
            _floatingControls?.ToggleLock(source ?? this);
            return;
        }
        var hover = activation == ControlPanelActivation.Hover;
        // A source click can deactivate the panel before its click handler runs.
        // Consume that click while the exit animation is already in progress.
        if (!hover && _controlPanelWindow is { IsClosing: true }) return;
        if (_controlPanelWindow is { IsClosing: false } currentPanel && (currentPanel.IsVisible || currentPanel.IsOpening))
        {
            if (hover)
            {
                if (_setControlPanelOpen != setExpanded) _setControlPanelOpen?.Invoke(false);
                _setControlPanelOpen = setExpanded;
                _controlPanelWindow.TrackHoverSource(source ?? this, triggerBoundsPx);
                setExpanded(true);
            }
            else CloseControlPanel(animate: true);
            return;
        }

        if (!IsVisible || !_isLyricsContentVisible ||
            DateTimeOffset.UtcNow - _lastControlPanelClosedUtc < TimeSpan.FromMilliseconds(200))
        {
            return;
        }

        var panel = _controlPanelWindow ??= CreateControlPanelWindow();
        _setControlPanelOpen?.Invoke(false);
        _setControlPanelOpen = setExpanded;
        if (hover) panel.TrackHoverSource(source ?? this, triggerBoundsPx);
        panel.Topmost = !_currentSettings.UseFloatingWindow || Topmost;
        panel.UpdateTrack(_currentTrack, _isCurrentPlaybackPlaying, _currentCoverDataUri,
            _currentCoverFallbackIconDataUri, _currentSettings.ShowLyricTranslation,
            _currentTrack is null ? default : PlayerSourceBadgeResolver.Resolve(_currentTrack.SourceApp, _currentSettings));
        panel.UpdateTimeline(_currentPlaybackPosition, _currentTrack?.Duration ?? TimeSpan.Zero, _isCurrentPlaybackPlaying, _canSeek);
        var anchorBoundsPx = GetControlPanelAnchor(source ?? this, triggerBoundsPx);
        TaskObserver.Observe(panel.ShowNearAsync(anchorBoundsPx, targetDisplay, _currentSettings.CoverPosition, activate: !hover), "lyrics control panel show");
        setExpanded(true);
    }

    internal Rect GetControlPanelAnchor(Window source, Rect triggerBoundsPx)
    {
        var coverBoundsPx = source is LyricsMirrorWindow mirror
            ? mirror.GetCoverBounds()
            : NativeWindowInteraction.GetScreenBounds(CoverHitSurface);
        return coverBoundsPx.IsEmpty ? triggerBoundsPx : coverBoundsPx;
    }

    internal void CloseControlPanel(bool animate = false)
    {
        _controlPanelWindow?.HidePanel(immediate: !animate);
        _floatingControls?.Close();
    }

    private LyricsControlPanelWindow CreateControlPanelWindow()
    {
        var panel = new LyricsControlPanelWindow(
            action => TaskObserver.Observe(ExecuteMediaHotkeyAsync(action, CancellationToken.None), $"lyrics control panel {action}"),
            position => TaskObserver.Observe(_mediaPlaybackController.SeekToAsync(position, CancellationToken.None), "lyrics control panel seek"));
        panel.Hiding += OnControlPanelHiding;
        panel.Hidden += OnControlPanelHidden;
        panel.ConfigureMaterial(_currentSettings.EmbeddedPanelBrightness, _currentSettings.EmbeddedPanelTintOpacity, _currentSettings.EmbeddedPanelBlurAmount);
        return panel;
    }

    private void OnControlPanelHiding(object? sender, EventArgs e)
    {
        _setControlPanelOpen?.Invoke(false);
        _setControlPanelOpen = null;
    }

    private void OnControlPanelHidden(object? sender, EventArgs e)
    {
        OnControlPanelHiding(sender, e);
        _lastControlPanelClosedUtc = DateTimeOffset.UtcNow;
    }

    private void SetPrimaryControlPanelOpen(bool open) => _surface.SetPanelOpen(open);

    private void OnCoverClick(Rect bounds, ControlPanelTriggerArea area, ControlPanelActivation activation)
    {
        if (PlacementDisplay is { } display)
            ToggleControlPanelNear(bounds, display, SetPrimaryControlPanelOpen, this, area, activation);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Volatile.Read(ref _isDisposed) != 0 || _surfaceReady) return;
        AnchorToTaskbar();
        AttachToTaskbarHost();
        _surfaceReady = true;
        _regionVisibility.OnSurfaceReady();
        ReplayPresentationState();
        _backgroundSampler.ReplayPanelHold();
        _timer.Start();
        UpdateSpectrumCaptureState();
        RecordDisplayDiagnostics("SurfaceReady", capture: true);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.AddHook(WndProc);
            TaskbarPlacementService.ApplyToolWindowStyle(source.Handle);
            AttachToTaskbarHost();
        }
        RecordDisplayDiagnostics("SourceInitialized");
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        RecordDisplayDiagnostics("VisibilityChanged", capture: true);
        _smartTopmostController.OnWindowVisibilityChanged(IsVisible);

        if (IsVisible)
        {
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
            AnchorToTaskbar();
            AttachToTaskbarHost();
        }
        else
        {
            CloseControlPanel();
            if (_timer.IsEnabled)
            {
                _timer.Stop();
            }
        }

        UpdateSpectrumCaptureState();
    }

    internal void CloseFromHost()
    {
        _isClosingFromHost = true;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_isClosingFromHost &&
            System.Windows.Application.Current is App app &&
            !app.IsExiting)
        {
            e.Cancel = true;
            app.MarkLyricsHiddenByUser();
            Hide();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Dispose();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        RecordDisplayDiagnostics("Dispose");
        _displayDiagnostics.Dispose();
        _backgroundSampler.Configure(false);
        _floatingControls?.Dispose();
        _regionVisibility.Dispose();

        if (_controlPanelWindow is not null)
        {
            _controlPanelWindow.Hidden -= OnControlPanelHidden;
            _controlPanelWindow.Close();
            _controlPanelWindow = null;
        }
        CloseSmtcTimelineMonitorWindow();
        _timer.Stop();
        _spectrumTimer.Stop();
        _timer.Tick -= OnTimerTick;
        _spectrumTimer.Tick -= OnSpectrumTimerTick;
        NativeWindowTheme.ThemeChanged -= OnCoverThemeChanged;
        Loaded -= OnLoaded;
        SourceInitialized -= OnSourceInitialized;
        Closing -= OnClosing;
        Closed -= OnClosed;
        IsVisibleChanged -= OnIsVisibleChanged;

        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            source.RemoveHook(WndProc);
        }

        _surfaceReady = false;
        _surface.Dispose();
        LyricsSurfaceHost.Children.Clear();

        _lyricSyncService.Dispose();
        _localMediaCoverProvider?.Dispose();
        _audioSpectrumService.Dispose();
        _embeddedTaskbarAnchor.AttachmentLost -= OnEmbeddedAttachmentLost;
        _embeddedTaskbarAnchor.Dispose();
        _smartTopmostController.Dispose();
        (_musicSessionProvider as IDisposable)?.Dispose();
        GC.SuppressFinalize(this);
    }

    public void OpenSmtcTimelineMonitorWindow()
    {
        if (_musicSessionProvider is not SmtcMusicSessionProvider smtcProvider)
        {
            return;
        }

        if (_smtcTimelineMonitorWindow is { IsVisible: true })
        {
            if (_smtcTimelineMonitorWindow.WindowState == WindowState.Minimized)
            {
                _smtcTimelineMonitorWindow.WindowState = WindowState.Normal;
            }

            _smtcTimelineMonitorWindow.Activate();
            return;
        }

        Log.SetVerboseEnabled(true);
        var monitorWindow = new SmtcTimelineMonitorWindow(smtcProvider, _lyricSyncService);
        monitorWindow.Closed += OnSmtcTimelineMonitorClosed;
        _smtcTimelineMonitorWindow = monitorWindow;
        monitorWindow.Show();
    }

    private void CloseSmtcTimelineMonitorWindow()
    {
        if (_smtcTimelineMonitorWindow is null)
        {
            return;
        }

        _smtcTimelineMonitorWindow.Closed -= OnSmtcTimelineMonitorClosed;
        _smtcTimelineMonitorWindow.Close();
        _smtcTimelineMonitorWindow = null;
        Log.SetVerboseEnabled(false);
    }

    private void OnSmtcTimelineMonitorClosed(object? sender, EventArgs e)
    {
        if (sender is SmtcTimelineMonitorWindow window)
        {
            window.Closed -= OnSmtcTimelineMonitorClosed;
        }

        _smtcTimelineMonitorWindow = null;
        Log.SetVerboseEnabled(false);
    }

    private void OnCoverThemeChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (Volatile.Read(ref _isDisposed) == 0) PresentStyle(_currentSettings);
        });
    }

    private async void OnTimerTick(object? sender, EventArgs e)
    {
        if (_isTimerTickRunning)
        {
            return;
        }

        _isTimerTickRunning = true;
        try
        {
            EnsureVisibleIfExpected();

            var snapshot = await _musicSessionProvider.GetCurrentAsync();
            if (Volatile.Read(ref _isDisposed) != 0) return;
            var inputKind = PlaybackInputPolicy.Classify(snapshot);
            var previousStabilityState = _playbackSnapshotStabilityGate.State;
            var gateDecision = _playbackSnapshotStabilityGate.Observe(
                snapshot,
                inputKind,
                DateTimeOffset.UtcNow);
            var currentStabilityState = _playbackSnapshotStabilityGate.State;
            if (previousStabilityState != currentStabilityState ||
                gateDecision.Reason == PlaybackSnapshotGateReason.WeakMetadataChangeReplaced)
            {
                Log.Diagnostic(
                    "PLAYBACK-STABILITY",
                    $"PreviousState={previousStabilityState}; " +
                    $"CurrentState={currentStabilityState}; " +
                    $"Action={gateDecision.Action}; " +
                    $"Reason={gateDecision.Reason}");
            }

            if (gateDecision.Action == PlaybackSnapshotGateAction.Hold)
            {
                return;
            }

            snapshot = gateDecision.Snapshot;
            inputKind = PlaybackInputPolicy.Classify(snapshot);
            _timer.Interval = inputKind == PlaybackInputKind.ValidTrack
                ? ActivePlaybackPollingInterval
                : IdlePlaybackPollingInterval;
            _currentTrack = inputKind == PlaybackInputKind.ValidTrack
                ? snapshot.Track
                : null;
            _currentPlaybackPosition = snapshot.Position;
            _canSeek = snapshot.CanSeek;
            var visibilityTransition = _lyricsContentVisibilityState.ObservePlaybackInput(
                inputKind,
                DateTimeOffset.UtcNow);
            ApplyLyricsContentVisibility(visibilityTransition, awaitPlaybackFrame: inputKind == PlaybackInputKind.ValidTrack);

            if (inputKind == PlaybackInputKind.NoPlayback)
            {
                _isCurrentFramePureMusic = false;
                _isCurrentPlaybackPlaying = false;
                UpdateSpectrumCaptureState();

                var noPlaybackSnapshot = snapshot with
                {
                    Track = null,
                    CoverImageBytes = null,
                    IsCoverLoading = false
                };
                // Passing a null-track snapshot only clears LyricSyncService state;
                // its null-input guard cancels searches without starting retrieval.
                await _lyricSyncService.GetDisplayFrameAsync(noPlaybackSnapshot);
                UpdateCover(noPlaybackSnapshot);
                if (visibilityTransition.PresentationChanged)
                {
                    ApplyNoPlaybackPresentation(visibilityTransition);
                    PresentLyrics(visibilityTransition.EnteredNoPlayback);
                }

                return;
            }

            UpdateCover(snapshot);

            var fallbackRules = _currentSettings.GetLyricsFallback();
            var skipLyricSearch = LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(_currentSettings);
            if (skipLyricSearch && _lyricSyncService.CurrentLyricAcquisition != LyricAcquisitionKind.Unknown)
            {
                _lyricSyncService.Reset();
            }
            var frame = skipLyricSearch
                ? new LyricDisplayFrame(string.Empty, string.Empty, snapshot.Track?.Title ?? string.Empty, 0, -1)
                : await _lyricSyncService.GetDisplayFrameAsync(snapshot);
            if (_musicSessionProvider is SmtcMusicSessionProvider playbackStateProvider)
            {
                snapshot = playbackStateProvider.RefreshPlaybackState(snapshot);
            }

            LogTickDiagnostics(snapshot, frame);

            if (_musicSessionProvider is SmtcMusicSessionProvider smtcProvider)
            {
                if (skipLyricSearch)
                {
                    smtcProvider.SetCurrentLyricSource(null);
                    smtcProvider.SetCurrentLyricOffsets(0, 0);
                }
                else
                {
                    smtcProvider.SetCurrentLyricSource(_lyricSyncService.CurrentLyricSourceApp);
                    var playerOffset = _currentSettings.GetPlayerLyricOffsetMilliseconds(snapshot.Track?.SourceApp);
                    var trackOffset = _trackLyricOffsetStore.GetOffsetMilliseconds(
                        snapshot.Track,
                        _lyricSyncService.CurrentLyricSourceApp);
                    smtcProvider.SetCurrentLyricOffsets(playerOffset, trackOffset);
                }
            }

            var current = string.IsNullOrWhiteSpace(frame.CurrentLine)
                ? Text.T("UI_WaitingForPlayback_25")
                : frame.CurrentLine;

            if (IsLyricsNotFoundFrame(frame)) current = Text.T("Lyrics_NotFound");
            var next = frame.NextLine;
            var searching = !skipLyricSearch && _lyricSyncService.CurrentLyricAcquisition == LyricAcquisitionKind.Searching;
            var fallback = skipLyricSearch ? fallbackRules.TextMode
                : searching ? fallbackRules.Searching
                : frame.IsPureMusic ? fallbackRules.Instrumental
                : IsLyricsNotFoundFrame(frame) ? fallbackRules.NotFound : null;
            _lastLineIndex = fallback is null ? frame.CurrentLineIndex : -1;
            _lastTrackId = snapshot.Track is null
                ? string.Empty
                : LyricSyncService.BuildStableTrackIdentity(snapshot.Track);

            _isCurrentFramePureMusic = ShouldShowSpectrum(frame);
            _isCurrentPlaybackPlaying = snapshot.IsPlaying;
            _currentPlaybackPosition = snapshot.Position;
            _canSeek = snapshot.CanSeek;
            _lyricsPresentationScene = ResolveLyricsPresentationScene(frame);
            if (fallback is not null)
            {
                var message = skipLyricSearch ? string.Empty
                    : searching ? Text.T("UI_SearchingForLyrics")
                    : frame.IsPureMusic ? Text.T("UI_Instrumental") : Text.T("Lyrics_NotFound");
                var presentation = LyricsFallbackPresentationPolicy.Create(fallback, _currentTrack, message);
                current = presentation.Current;
                next = presentation.Next;
                if (searching && _currentSettings.LyricsFallback is null)
                {
                    var legacy = LyricsSearchingPresentationPolicy.Create(_currentTrack);
                    current = legacy.Current;
                    next = legacy.Next;
                }
            }
            UpdateSpectrumCaptureState();
            var wordScanProgress = fallback is null && _currentSettings.EnableWordScanning
                ? frame.WordScanProgress
                : null;
            UpdateLyricLines(
                current,
                next,
                fallback is null ? frame.CurrentTranslation : null,
                fallback is null ? frame.NextTranslation : null,
                fallback is null && frame.HasTrackTranslation,
                frame.LineProgress,
                wordScanProgress);
            PresentLyrics(isPlaybackFrame: true);
        }
        catch (Exception ex)
        {
            Log.Error($"Lyrics timer tick failed: {ex}");
            _currentLine = Text.Format("Lyrics_ServiceError", ex.Message);
            _nextLine = string.Empty;
            _currentTranslation = string.Empty;
            _nextTranslation = string.Empty;
            _hasTrackTranslation = false;
            _lastLineProgress = 0;
            _lastWordScanProgress = null;
            _isCurrentFramePureMusic = false;
            _isCurrentPlaybackPlaying = false;
            _lyricsPresentationScene = LyricsPresentationScene.Message;
            UpdateSpectrumCaptureState();
            PresentLyrics(isPlaybackFrame: true);
            Debug.WriteLine(ex);
        }
        finally
        {
            _controlPanelWindow?.UpdateTrack(
                _currentTrack,
                _isCurrentPlaybackPlaying,
                _currentCoverDataUri,
                _currentCoverFallbackIconDataUri,
                _currentSettings.ShowLyricTranslation,
                _currentTrack is null ? default : PlayerSourceBadgeResolver.Resolve(_currentTrack.SourceApp, _currentSettings));
            _controlPanelWindow?.UpdateTimeline(
                _currentPlaybackPosition, _currentTrack?.Duration ?? TimeSpan.Zero,
                _isCurrentPlaybackPlaying, _canSeek);
            if (_floatingControls is not null)
                foreach (var panel in _floatingControls.Panels) UpdateFloatingControls(panel);
            _isTimerTickRunning = false;
        }
    }

    public void ApplySpectrumTuning(SpectrumTuningSettings settings)
    {
        var snapshot = settings.Clone();
        snapshot.BarCount = Math.Clamp(
            snapshot.BarCount,
            SpectrumTuningSettings.MinBarCount,
            SpectrumTuningSettings.MaxBarCount);
        _spectrumTuningSettings = snapshot;
        if (_spectrumSilence.Length != snapshot.BarCount)
        {
            _spectrumSilence = new float[snapshot.BarCount];
        }
        _audioSpectrumService.ApplyTuning(snapshot);
        _spectrumTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(snapshot.UpdateIntervalMs, 16, 100));
        PresentSpectrumTuning(snapshot);
    }

    public void SetSpectrumPreviewEnabled(bool enabled)
    {
        _spectrumPreviewEnabled = enabled;
        UpdateSpectrumCaptureState();
    }

    public void RetrySpectrumCapture()
    {
        if (!_isSpectrumCaptureRequested)
        {
            return;
        }

        _audioSpectrumService.Stop();
        PublishSpectrumDiagnostics(_spectrumSilence, _audioSpectrumService.GetDiagnostics());
        _audioSpectrumService.Start();
    }

    private bool ShouldShowSpectrum(LyricDisplayFrame frame)
    {
        var searching = !LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(_currentSettings) &&
            _lyricSyncService.CurrentLyricAcquisition == LyricAcquisitionKind.Searching;
        return LyricsFallbackPresentationPolicy.ShouldShowSpectrum(_currentSettings, frame, searching);
    }

    private static bool IsLyricsNotFoundFrame(LyricDisplayFrame frame)
    {
        return frame.CurrentLineIndex < 0 &&
            string.Equals(frame.CurrentLine, LyricSyncService.NoLyricsText, StringComparison.Ordinal);
    }

    private LyricsPresentationScene ResolveLyricsPresentationScene(LyricDisplayFrame frame)
    {
        if (ShouldShowSpectrum(frame))
        {
            return LyricsPresentationScene.Spectrum;
        }

        if (LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(_currentSettings))
        {
            return LyricsPresentationScene.Message;
        }

        if (_lyricSyncService.CurrentLyricAcquisition == LyricAcquisitionKind.Searching)
        {
            return LyricsPresentationScene.Searching;
        }

        return !frame.IsPureMusic && frame.CurrentLineIndex >= 0
            ? LyricsPresentationScene.Lyrics
            : LyricsPresentationScene.Message;
    }

    private LyricsPresentationScene ResolveCurrentLyricsPresentationScene()
    {
        if (_isCurrentFramePureMusic)
        {
            return LyricsPresentationScene.Spectrum;
        }

        if (LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(_currentSettings))
        {
            return LyricsPresentationScene.Message;
        }

        if (_lyricSyncService.CurrentLyricAcquisition == LyricAcquisitionKind.Searching)
        {
            return LyricsPresentationScene.Searching;
        }

        return _lastLineIndex >= 0
            ? LyricsPresentationScene.Lyrics
            : LyricsPresentationScene.Message;
    }

    private void UpdateSpectrumCaptureState()
    {
        var shouldCapture = SpectrumCapturePolicy.ShouldCapture(
            _currentSettings.SpectrumAudioAccessGranted,
            _spectrumPreviewEnabled,
            IsVisible,
            _isCurrentFramePureMusic);
        if (shouldCapture == _isSpectrumCaptureRequested)
        {
            return;
        }

        _isSpectrumCaptureRequested = shouldCapture;
        if (shouldCapture)
        {
            _audioSpectrumService.Start();
            if (!_spectrumTimer.IsEnabled)
            {
                _spectrumTimer.Start();
            }

            return;
        }

        if (_spectrumTimer.IsEnabled)
        {
            _spectrumTimer.Stop();
        }

        _audioSpectrumService.Stop();
        PublishSpectrumDiagnostics(_spectrumSilence, _audioSpectrumService.GetDiagnostics());
    }

    private void OnSpectrumTimerTick(object? sender, EventArgs e)
    {
        var shouldRenderLyricsSpectrum = _isCurrentFramePureMusic;
        if (!shouldRenderLyricsSpectrum && !_spectrumPreviewEnabled)
        {
            PublishSpectrumDiagnostics(_spectrumSilence, _audioSpectrumService.GetDiagnostics());
            return;
        }

        var captureDiagnostics = _audioSpectrumService.GetDiagnostics();
        var bars = captureDiagnostics.IsAvailable && (_isCurrentPlaybackPlaying || _spectrumPreviewEnabled)
            ? _audioSpectrumService.GetSpectrum()
            : _spectrumSilence;

        PublishSpectrumDiagnostics(bars, captureDiagnostics);
        if (shouldRenderLyricsSpectrum)
        {
            PresentSpectrum(bars);
        }
    }

    private void PublishSpectrumDiagnostics(float[] bars, SpectrumCaptureDiagnostics capture)
    {
        var outputPeak = bars.Length == 0 ? 0f : bars.Max();
        var snapshot = new SpectrumDiagnosticsSnapshot(
            DateTimeOffset.UtcNow,
            _isCurrentFramePureMusic,
            _isCurrentPlaybackPlaying,
            capture.IsAvailable,
            capture.SampleRate,
            capture.Channels,
            capture.Format,
            capture.InputPeak,
            outputPeak,
            bars,
            capture.LastAudioUtc,
            capture.LastError);

        SpectrumDiagnosticsState.Update(snapshot);
        LogSpectrumDiagnostics(snapshot);
    }

    private void LogSpectrumDiagnostics(SpectrumDiagnosticsSnapshot snapshot)
    {
        if (!snapshot.IsPureMusicMode && string.IsNullOrWhiteSpace(snapshot.LastError))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var key = string.Join("|",
            snapshot.IsPureMusicMode,
            snapshot.IsPlaying,
            snapshot.IsCaptureAvailable,
            snapshot.SampleRate,
            snapshot.Channels,
            snapshot.Format,
            snapshot.LastError);

        var shouldLog = !string.Equals(key, _lastSpectrumDiagnosticsKey, StringComparison.Ordinal) ||
                        now >= _nextSpectrumDiagnosticsLogUtc;
        if (!shouldLog)
        {
            return;
        }

        _lastSpectrumDiagnosticsKey = key;
        _nextSpectrumDiagnosticsLogUtc = now.AddSeconds(5);
        Log.Diagnostic(
            "SPECTRUM",
            $"Spectrum: PureMusic={snapshot.IsPureMusicMode}, Playing={snapshot.IsPlaying}, CaptureAvailable={snapshot.IsCaptureAvailable}, " +
            $"InputPeak={snapshot.InputPeak:0.0000}, OutputPeak={snapshot.OutputPeak:0.0000}, Format='{snapshot.Format}', " +
            $"LastAudioUtc='{snapshot.LastAudioUtc:yyyy-MM-dd HH:mm:ss.fff}', Error='{snapshot.LastError}'");
    }

    private void LogTickDiagnostics(PlaybackSnapshot snapshot, LyricDisplayFrame frame)
    {
        if (_smtcTimelineMonitorWindow is not { IsVisible: true })
        {
            return;
        }

        var trackId = snapshot.Track?.Id;
        var lyricSource = _lyricSyncService.CurrentLyricSourceApp;
        var shouldLog =
            !string.Equals(trackId, _lastDiagnosticsTrackId, StringComparison.Ordinal) ||
            snapshot.IsPlaying != _lastDiagnosticsIsPlaying ||
            !string.Equals(lyricSource, _lastDiagnosticsLyricSource, StringComparison.Ordinal);
        if (!shouldLog)
        {
            return;
        }

        _lastDiagnosticsTrackId = trackId;
        _lastDiagnosticsIsPlaying = snapshot.IsPlaying;
        _lastDiagnosticsLyricSource = lyricSource;
        if (snapshot.Track is null)
        {
            Log.Diagnostic("SMTC", "No active track found (Track is null)");
            return;
        }

        Log.Diagnostic(
            "SMTC",
            $"Title='{snapshot.Track.Title}', Artist='{snapshot.Track.Artist}', App='{snapshot.Track.SourceApp}', Playing={snapshot.IsPlaying}, Pos={snapshot.Position}, CoverLen={snapshot.CoverImageBytes?.Length ?? 0}, LyricSource='{lyricSource}'");
    }

    private void UpdateLyricLines(
        string current,
        string next,
        string? currentTranslation,
        string? nextTranslation,
        bool hasTrackTranslation,
        double lineProgress,
        double? wordScanProgress)
    {
        _currentLine = current;
        _nextLine = next;
        _currentTranslation = currentTranslation ?? string.Empty;
        _nextTranslation = nextTranslation ?? string.Empty;
        _hasTrackTranslation = hasTrackTranslation;
        _lastLineProgress = lineProgress;
        _lastWordScanProgress = wordScanProgress;
    }

    private void UpdateCover(PlaybackSnapshot snapshot)
    {
        var coverIdentity = CoverIdentity.FromTrack(snapshot.Track);
        var isSameRequestedTrack = !_coverVisualTransition.Begin(coverIdentity);
        var isCurrentTrackVisual = _coverVisualTransition.IsVisualFor(coverIdentity);
        var hasSmtcCover = snapshot.CoverImageBytes is { Length: > 0 };
        // SMTC may correct its artwork after the first successful read, including a local fallback.
        if (hasSmtcCover && !_coverVisualTransition.AcceptArtwork(coverIdentity, snapshot.CoverImageBytes!)) return;
        if (!hasSmtcCover && isSameRequestedTrack && isCurrentTrackVisual &&
            (_currentCoverDataUri != null || snapshot.Track is null || _localMediaCoverProvider is null))
        {
            return;
        }

        if (snapshot.CoverImageBytes is { Length: > 0 } bytes)
        {
            _currentCoverDataUri = BuildCoverDataUri(bytes);
            _currentCoverFallbackIconDataUri = string.Empty;
            _lastPushedFallbackCoverIdentity = string.Empty;
            LogCoverVisualState(coverIdentity, "SMTC", bytes.Length, DetectImageMimeType(bytes));
            PresentCover();
            return;
        }

        if (snapshot.IsCoverLoading &&
            _currentCoverDataUri != null &&
            _coverVisualTransition.ShouldRetainPreviousVisual())
        {
            return;
        }

        var localCoverBytes = TryGetThrottledLocalCover(snapshot.Track, coverIdentity);
        if (localCoverBytes is { Length: > 0 })
        {
            _currentCoverDataUri = BuildCoverDataUri(localCoverBytes);
            _currentCoverFallbackIconDataUri = string.Empty;
            _lastPushedFallbackCoverIdentity = string.Empty;
            _coverVisualTransition.AcceptArtwork(coverIdentity, localCoverBytes);
            LogCoverVisualState(coverIdentity, "Local", localCoverBytes.Length, DetectImageMimeType(localCoverBytes));
            PresentCover();
            return;
        }

        // A player can report a new track before publishing its artwork; hold the previous visual for a
        // short settle delay instead of flashing the fallback icon and immediately switching back.
        if (snapshot.Track is not null && _coverVisualTransition.ShouldDebounceFallback())
        {
            return;
        }

        _currentCoverDataUri = null;
        _currentCoverFallbackIconDataUri = snapshot.Track is null
            ? string.Empty
            : _coverFallbackIconResolver.Resolve(snapshot.SourceAppUserModelId, snapshot.Track.SourceApp);
        _coverVisualTransition.MarkVisual(coverIdentity);
        LogCoverVisualState(coverIdentity, "Fallback", 0, string.Empty);
        PresentFallbackCover(coverIdentity);
    }

    // The fallback visual is derived from the cover identity, so a repeated push only restarts the
    // cover fallback timer and resends the current app icon.
    private void PresentFallbackCover(string coverIdentity)
    {
        if (string.Equals(coverIdentity, _lastPushedFallbackCoverIdentity, StringComparison.Ordinal))
        {
            return;
        }

        _lastPushedFallbackCoverIdentity = coverIdentity;
        PresentCover();
    }

    private void LogCoverVisualState(string? trackId, string visualSource, int byteLength, string mime)
    {
        var hash = _coverVisualTransition.ArtworkHash;
        var diagnosticsKey = $"{trackId}|{visualSource}|{byteLength}|{mime}|{hash}";
        if (string.Equals(diagnosticsKey, _lastCoverVisualDiagnosticsKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastCoverVisualDiagnosticsKey = diagnosticsKey;
        var track = _currentTrack;
        Log.Diagnostic(
            "COVER-UI",
            $"VisualChanged Track='{ToDiagnosticLogValue(trackId)}' Source='{ToDiagnosticLogValue(track?.SourceApp)}' " +
            $"Title='{ToDiagnosticLogValue(track?.Title)}' Visual='{visualSource}' Bytes={byteLength} " +
            $"Mime='{ToDiagnosticLogValue(mime)}' Hash='{hash}'");
    }

    private static string ToDiagnosticLogValue(string? value)
    {
        var normalized = (value ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();
        return normalized.Length <= 240 ? normalized : normalized[..240];
    }

    private byte[]? TryGetThrottledLocalCover(TrackInfo? track, string coverIdentity)
    {
        if (_localMediaCoverProvider is null || track is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (string.Equals(coverIdentity, _lastLocalCoverLookupIdentity, StringComparison.Ordinal) &&
            now < _nextLocalCoverLookupUtc)
        {
            return null;
        }

        _lastLocalCoverLookupIdentity = coverIdentity;
        _nextLocalCoverLookupUtc = now.AddSeconds(5);
        var cover = _localMediaCoverProvider.TryGetCover(track);
        if (cover is { Length: > 0 })
        {
            _nextLocalCoverLookupUtc = DateTimeOffset.MaxValue;
        }

        return cover;
    }

    private void PresentLyrics(bool animateTransition = true, bool isPlaybackFrame = false)
    {
        if (!_surfaceReady || (_awaitingPlaybackEntryFrame && !isPlaybackFrame)) return;

        var frame = new LyricsRenderFrame(_currentLine, _nextLine, Math.Clamp(_lastLineProgress, 0, 1),
            _lastLineIndex, _lastTrackId, _isCurrentPlaybackPlaying, _lastWordScanProgress,
            _currentTranslation, _nextTranslation, _currentSettings.ShowLyricTranslation && _hasTrackTranslation,
            animateTransition && _regionVisibility.IsInteractive, _lyricsPresentationScene);
        PublishPresentation(surface => surface.Present(frame), isFrame: true);
        _awaitingPlaybackEntryFrame = false;
        _regionVisibility.OnFrameDispatched();
    }

    private void PresentCover()
    {
        if (!_surfaceReady) return;
        var uri = _currentCoverDataUri;
        var icon = _currentCoverFallbackIconDataUri;
        var identity = _coverVisualTransition.VisualIdentity;
        PublishPresentation(surface => surface.SetCover(uri, icon, identity));
    }

    private void PresentSpectrum(IReadOnlyList<float> bars)
    {
        if (_surfaceReady) PublishPresentation(surface => surface.SetSpectrum(bars));
    }

    private void PresentSpectrumTuning(SpectrumTuningSettings settings)
    {
        if (_surfaceReady) PublishPresentation(surface => surface.SetSpectrumTuning(settings));
    }

    private void PublishPresentation(Action<NativeLyricsSurface> apply, bool isFrame = false)
    {
        apply(_surface);
        PresentationCommandCreated?.Invoke(new LyricsPresentationCommand(apply, isFrame));
    }

    private static string BuildCoverDataUri(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        var mime = DetectImageMimeType(bytes);
        var base64 = Convert.ToBase64String(bytes);
        return $"data:{mime};base64,{base64}";
    }

    private static string DetectImageMimeType(byte[] bytes)
    {
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }

        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 6 &&
            bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 &&
            bytes[3] == 0x38 && (bytes[4] == 0x37 || bytes[4] == 0x39) && bytes[5] == 0x61)
        {
            return "image/gif";
        }

        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return "image/webp";
        }

        if (bytes.Length >= 12 &&
            bytes[4] == 0x66 && bytes[5] == 0x74 && bytes[6] == 0x79 && bytes[7] == 0x70)
        {
            return "image/avif";
        }

        return "image/jpeg";
    }

    private void PresentStyle(AppSettings settings)
    {
        _surface.ApplyStyle(settings, CreateLayoutMetrics(settings));
    }

    internal void ReloadForUiLanguage()
    {
        if (Volatile.Read(ref _isDisposed) != 0) return;
        CloseControlPanel(animate: false);
        _smtcTimelineMonitorWindow?.ReloadForUiLanguage();
        _surface.RefreshAutomationName();
    }

    private void AnchorToTaskbar()
    {
        if (_windowRecreationRequested || Volatile.Read(ref _isDisposed) != 0) return;
        // Visibility polling and deferred taskbar notifications must not restore placement
        // while the resize gesture owns the window's position.
        if (_currentSettings.UseFloatingWindow && _floatingControls?.IsAdjustingSize == true) return;
        var wasEmbedded = _embeddedTaskbarAnchor.IsAttached;
        if (!_currentSettings.UseFloatingWindow)
        {
            if (_embeddedTaskbarAnchor.IsAttachedToDifferentTarget(_displayMonitor))
            {
                // Re-parenting the same HWND to another display's taskbar cannot
                // revive the invalidated composition surface; see the research note
                // in DetachAndRequestRecreation.
                DetachAndRequestRecreation();
                return;
            }

            var attachResult = _embeddedTaskbarAnchor.Attach(this, _currentSettings, _displayMonitor);
            if (attachResult == EmbeddedTaskbarAttachResult.WindowReplacementRequired)
            {
                DetachAndRequestRecreation();
                return;
            }
            if (EmbeddedTaskbarEmbeddingPolicy.ShouldKeepEmbedded(attachResult))
            {
                return;
            }
        }

        if (wasEmbedded)
        {
            DetachAndRequestRecreation();
            return;
        }

        if (_currentSettings.UseFloatingWindow && _floatingPlacement.TryRestore()) return;
        TaskbarPlacementService.Anchor(this, _currentSettings, PlacementDisplay);
    }

    private void DetachAndRequestRecreation(string reason = "Established embedding left; requesting lyrics window recreation.")
    {
        if (_windowRecreationRequested || Volatile.Read(ref _isDisposed) != 0) return;
        _windowRecreationRequested = true;
        RecordDisplayDiagnostics("RecreationRequested");
        Hide();
        // Cross-process reparenting can leave a valid layered HWND without a composited surface.
        // Close the retired window through the host and attach with a fresh HWND.
        _embeddedTaskbarAnchor.Detach(keepHidden: true);
        Log.Diagnostic("EMBED", reason);
        RecreateWindowRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnEmbeddedAttachmentLost(object? sender, EventArgs e) => DetachAndRequestRecreation();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        CancelFloatingSizeAdjustment();
        QueueDisplayLayoutRefresh();
    }

    internal void QueueDisplayLayoutRefresh()
    {
        if (Volatile.Read(ref _isDisposed) != 0 || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _displayLayoutRefreshPending, 1, 0) != 0)
        {
            return;
        }

        // PMv2 must finish notifying the child HWND tree and WPF must finish its render layout first.
        Dispatcher.BeginInvoke(new Action(ApplyDisplayLayoutRefresh), DispatcherPriority.ContextIdle);
    }

    private void ApplyDisplayLayoutRefresh()
    {
        Interlocked.Exchange(ref _displayLayoutRefreshPending, 0);
        if (Volatile.Read(ref _isDisposed) != 0 || _floatingPlacement.IsDragging || _floatingControls?.IsAdjustingSize == true)
        {
            return;
        }

        if (_currentSettings.UseFloatingWindow)
            Width = AppSettings.ClampEffectiveWindowWidth(_currentSettings.GetWindowWidth(), GetTargetWorkAreaWidth());
        ApplyHostLayout(CreateLayoutMetrics(_currentSettings));
        AnchorToTaskbar();
        RefreshLyricsSurfaceLayout();
        AttachToTaskbarHost();
        PresentStyle(_currentSettings);
    }

    private void RefreshLyricsSurfaceLayout()
    {
        _surface.InvalidateArrange();
        UpdateLayout();
    }

    private LyricsLayoutMetrics CreateLayoutMetrics(AppSettings settings)
    {
        return LyricsLayoutMetrics.Create(settings, GetTargetPixelsPerDip(), GetTargetTaskbarBounds());
    }

    private TaskbarBounds GetTargetTaskbarBounds() =>
        TaskbarPlacementService.GetTaskbarBounds(_displayMonitor, GetTargetPixelsPerDip());

    private double GetTargetPixelsPerDip() =>
        PlacementDisplay?.PixelsPerDip ?? TaskbarPlacementService.GetPixelsPerDip(this);

    private void AttachToTaskbarHost()
    {
        _smartTopmostController.ApplySettings(
            _currentSettings.UseFloatingWindow,
            _currentSettings.FloatingWindowLayer,
            PlacementDisplay?.Bounds);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarPlacementService.RequiresReattach(msg))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // Taskbar messages can arrive while the window is closing; the deferred
                // callback must not show or re-anchor an already closed window.
                if (Volatile.Read(ref _isDisposed) != 0)
                {
                    return;
                }

                if (TaskbarPlacementService.IsShowWindowMessage(msg))
                {
                    EnsureVisibleIfExpected();
                }
                else
                {
                    _embeddedTaskbarAnchor.InvalidateTaskbarTarget();
                }

                AnchorToTaskbar();
                AttachToTaskbarHost();
            }));
        }

        return IntPtr.Zero;
    }

    private void EnsureVisibleIfExpected()
    {
        if (_windowRecreationRequested || Volatile.Read(ref _isDisposed) != 0) return;
        if (System.Windows.Application.Current is not App app)
        {
            return;
        }

        if (app.IsExiting || !app.UserWantsLyricsVisible)
        {
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        AnchorToTaskbar();
        AttachToTaskbarHost();
    }

    private void ApplyLyricsContentVisibility(LyricsContentVisibilityTransition transition, bool awaitPlaybackFrame = false)
    {
        if (_isLyricsContentVisible == transition.IsVisible)
        {
            return;
        }

        _isLyricsContentVisible = transition.IsVisible;
        _awaitingPlaybackEntryFrame = transition.IsVisible && awaitPlaybackFrame;
        _regionVisibility.SetVisible(transition.IsVisible);
        LyricsContentVisibilityChanged?.Invoke(
            this,
            new LyricsContentVisibilityChangedEventArgs(transition.IsVisible));
    }

    private void ApplyNoPlaybackPresentation(LyricsContentVisibilityTransition transition)
    {
        _currentLine = transition.CountdownSecondsRemaining is int seconds
            ? Text.Format("Lyrics_HideCountdown", seconds)
            : Text.T("UI_WaitingForPlayback_25");
        _nextLine = string.Empty;
        _currentTranslation = string.Empty;
        _nextTranslation = string.Empty;
        _hasTrackTranslation = false;
        _lastLineProgress = 0;
        _lastWordScanProgress = null;
        _lastLineIndex = -1;
        _lastTrackId = string.Empty;
        _isCurrentFramePureMusic = false;
        _isCurrentPlaybackPlaying = false;
        _lyricsPresentationScene = LyricsPresentationScene.NoPlayback;
        UpdateSpectrumCaptureState();

        if (_musicSessionProvider is SmtcMusicSessionProvider smtcProvider)
        {
            smtcProvider.SetCurrentLyricSource(null);
            smtcProvider.SetCurrentLyricOffsets(0, 0);
        }
    }

}

internal sealed class LyricsContentVisibilityChangedEventArgs(bool isVisible) : EventArgs
{
    public bool IsVisible { get; } = isVisible;
}
