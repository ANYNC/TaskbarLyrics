using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Media = System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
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
    private readonly Action<string>? _openPlayerSettings;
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
    private Media.Color _secondaryTextColor = ForegroundColorPolicy.CreateSecondaryColor(Media.Colors.White);
    private Media.Color _translationTextColor = ForegroundColorPolicy.CreateTranslationColor(Media.Colors.White);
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
    private readonly PlayerExtensionController _playerExtensions;
    private Action<bool>? _setControlPanelOpen;
    private DateTimeOffset _lastControlPanelClosedUtc;
    private string _lastPushedFallbackCoverIdentity = string.Empty;
    private string? _lastLocalCoverLookupIdentity;
    private DateTimeOffset _nextLocalCoverLookupUtc;
    private float[] _spectrumSilence = new float[SpectrumTuningSettings.DefaultBarCount];
    private bool _spectrumPreviewEnabled;
    private bool _isSpectrumCaptureRequested;
    private SmtcTimelineMonitorWindow? _smtcTimelineMonitorWindow;
    private bool _isWebViewReady;
    private bool _isWebViewInitializing;
    private bool _isWebDocumentReady;
    private bool _isShowingWebErrorPage;
    private bool _isTimerTickRunning;
    private bool _isSpectrumScriptPending;
    private bool _isCurrentFramePureMusic;
    private bool _isCurrentPlaybackPlaying;
    private LyricsPresentationScene _lyricsPresentationScene = LyricsPresentationScene.Message;
    private string? _pendingSpectrumValuesJson;
    private SpectrumTuningSettings _spectrumTuningSettings = SpectrumTuningSettings.CreateDefault();
    private int _lastWebCurrentLineIndex = -1;
    private string _lastWebTrackId = string.Empty;
    private FrameworkElement? _lyricsWebViewElement;
    private object? _lyricsWebViewControl;
    private CoreWebView2? _lyricsCoreWebView2;
    private CoreWebView2Controller? _lyricsWebViewController;
    private EventInfo? _lyricsNavigationCompletedEvent;
    private Delegate? _lyricsNavigationCompletedHandler;
    private string _lastCoverVisualDiagnosticsKey = string.Empty;
    private string? _lastDiagnosticsTrackId;
    private bool? _lastDiagnosticsIsPlaying;
    private string? _lastDiagnosticsLyricSource;
    private DateTimeOffset _nextSpectrumDiagnosticsLogUtc;
    private string _lastSpectrumDiagnosticsKey = string.Empty;
    private AppSettings _currentSettings = new();
    private TrackInfo? _currentTrack;
    private readonly NeteasePluginGuide? _neteaseGuide;
    private PlayerExtensionContext? _playerExtensionContext;
    private TimeSpan _currentPlaybackPosition;
    private bool _canSeek;
    private readonly LyricsContentVisibilityStateMachine _lyricsContentVisibilityState = new();
    private readonly LyricsRegionVisibilityController _regionVisibility;
    private readonly PlaybackSnapshotStabilityGate _playbackSnapshotStabilityGate = new();
    private bool _hasAppliedSettings;
    private bool _isLyricsContentVisible = true;
    private bool _awaitingPlaybackEntryFrame;
    private bool _hasReportedWebViewControllerMonitoringFailure;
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
        Action openSettings, Action toggleTranslation, Action<string>? openPlayerSettings = null)
    {
        InitializeComponent();
        _backgroundSampler = new(ExecuteWebScriptAsync);
        _displayDiagnostics = new LyricsDisplayDiagnostics(this);
        _embeddedTaskbarAnchor.AttachmentLost += OnEmbeddedAttachmentLost;
        _regionVisibility = new LyricsRegionVisibilityController(Dispatcher,
            (generation, phase) => TaskObserver.Observe(ExecuteWebScriptAsync(LyricsWebViewScriptFactory.SetRegionVisibility(
                generation, phase, TaskbarPlacementService.GetTaskbarEdge(PlacementDisplay))), "lyrics region visibility"),
            (visible, interactive) =>
            {
                RootBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                RootBorder.IsHitTestVisible = interactive;
                CoverHitSurface.Opacity = LyricsHitSurface.Opacity = interactive ? 1 : 0;
                if (visible) UpdateLayout();
                if (!interactive) CloseControlPanel();
            });
        _compositionRoot = compositionRoot;
        _floatingPlacement = compositionRoot.CreateFloatingWindowPlacement(this);
        _smartTopmostController = new SmartTopmostController(this);
        InitializeFloatingControls();

        _trackLyricOffsetStore = trackLyricOffsetStore;
        _openSettings = openSettings;
        _openPlayerSettings = openPlayerSettings;
        _toggleTranslation = toggleTranslation;
        var musicServices = _compositionRoot.CreateMusicSessionServices();
        _playerExtensions = musicServices.PlayerExtensions ?? new PlayerExtensionController(_compositionRoot.PlayerExtensions);
        _musicSessionProvider = musicServices.SessionProvider;
        _mediaPlaybackController = musicServices.PlaybackController;
        _playerRecognitionController = musicServices.PlayerRecognitionController;
        _lyricSyncService = _compositionRoot.CreateLyricSyncService(new AppSettings(), _trackLyricOffsetStore, _musicSessionProvider);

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
            _neteaseGuide = app.NeteaseGuide;
            ApplySettings(app.Settings);
        }
        RecordDisplayDiagnostics("Created");
    }

    public void ApplySettings(AppSettings settings, bool keepControlPanelOpen = false, bool preserveFloatingPosition = false,
        Rect? floatingResizeAnchor = null)
    {
        var snapshot = settings.Clone();
        var changes = AppSettingsChangeSet.Create(_currentSettings, snapshot, !_hasAppliedSettings);
        var panelTriggersChanged = _currentSettings.ControlPanelTriggerMethod != snapshot.ControlPanelTriggerMethod ||
            _currentSettings.ControlPanelTriggerCover != snapshot.ControlPanelTriggerCover ||
            _currentSettings.ControlPanelTriggerLyrics != snapshot.ControlPanelTriggerLyrics ||
            _compositionRoot.PlayerExtensions.VisibilityChanged(_currentSettings, snapshot);
        _currentSettings = snapshot;
        _playerExtensions.Configure(snapshot);
        _backgroundSampler.Configure(snapshot.GetForegroundColorMode() == ForegroundColorMode.Background);
        _floatingPlacement.Configure(snapshot);
        _hasAppliedSettings = true;
        var animateLyricsTransition = true;

        // Display recovery replays identical settings. Preserve an existing hover
        // session unless an actual setting requires closing/rebuilding the panel.
        if (!keepControlPanelOpen && (!snapshot.GetEnableControlPanel() || panelTriggersChanged || changes.WindowLayoutChanged || changes.LyricsLayoutChanged || changes.TaskbarEmbeddingChanged))
        {
            CloseControlPanel();
        }
        if (snapshot.UseFloatingWindow && panelTriggersChanged)
        {
            _floatingControls?.RefreshLayout();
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
            _lastWebCurrentLineIndex = -1;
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
            PushStyleToWebView(snapshot);
        }

        if (floatingResizeAnchor is null)
        {
            PushCurrentLyricsToWebView(animateLyricsTransition);
        }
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
        PushStyleToWebView(_currentSettings);
    }

    internal static bool RequiresDisplayReposition(DisplayMonitor? current, DisplayMonitor next) =>
        current is null ||
        !string.Equals(current.Id, next.Id, StringComparison.OrdinalIgnoreCase) ||
        current.Bounds != next.Bounds ||
        current.WorkArea != next.WorkArea ||
        current.PixelsPerDip != next.PixelsPerDip;

    internal void ReplayPresentationState()
    {
        PushStyleToWebView(_currentSettings);
        PushCurrentLyricsToWebView();
        PushCoverToWebView();
        PushSpectrumTuningToWebView(_spectrumTuningSettings);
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

    private static readonly Media.SolidColorBrush FloatingHitSurfaceBrush = CreateFrozenBrush(Media.Color.FromArgb(1, 0, 0, 0));

    private static Media.SolidColorBrush CreateFrozenBrush(Media.Color color)
    {
        var brush = new Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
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

        _secondaryTextColor = ForegroundColorPolicy.CreateSecondaryColor(_primaryTextColor);
        _translationTextColor = ForegroundColorPolicy.CreateTranslationColor(_primaryTextColor);
        // Keep the WPF host transparent; the WebView draws the optional surface.
        var targetBackground = keepControlPanelOpen ? FloatingHitSurfaceBrush : Media.Brushes.Transparent;
        if (!ReferenceEquals(RootBorder.Background, targetBackground))
            RootBorder.Background = targetBackground;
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
        LyricsWebHost.Margin = new Thickness(0, 0, 0, -metrics.ViewportDescenderBuffer);
    }

    private void RebuildLyricSyncService(AppSettings settings)
    {
        var nextService = _compositionRoot.CreateLyricSyncService(settings, _trackLyricOffsetStore, _musicSessionProvider);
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
        // A source click can deactivate the panel before its WebView message arrives.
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
        panel.UpdatePlayerExtensions(_playerExtensionContext);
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
            position => TaskObserver.Observe(_mediaPlaybackController.SeekToAsync(position, CancellationToken.None), "lyrics control panel seek"),
            _playerExtensions);
        panel.Hiding += OnControlPanelHiding;
        panel.OpenPlayerSettings = _openPlayerSettings;
        panel.ConfigurePlayerExtensions(_currentSettings);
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

    private void SetPrimaryControlPanelOpen(bool open)
    {
        if (_isWebViewReady && _isWebDocumentReady && !_isShowingWebErrorPage)
        {
            TaskObserver.Observe(
                ExecuteWebScriptAsync(LyricsWebViewScriptFactory.SetControlPanelOpen(open)),
                "lyrics cover panel state");
        }
    }

    private void OnCoverClick(LyricsCoverClickBounds click, ControlPanelTriggerArea area, ControlPanelActivation activation)
    {
        if (_displayMonitor is null || _lyricsWebViewElement is null)
        {
            return;
        }

        var inHost = click.InHost(new Size(_lyricsWebViewElement.ActualWidth, _lyricsWebViewElement.ActualHeight));
        var topLeft = _lyricsWebViewElement.PointToScreen(inHost.TopLeft);
        var bottomRight = _lyricsWebViewElement.PointToScreen(inHost.BottomRight);
        Log.Diagnostic("CONTROL_PANEL", "Primary cover click received by WebView");
        ToggleControlPanelNear(new Rect(topLeft, bottomRight), PlacementDisplay!, SetPrimaryControlPanelOpen, this, area, activation);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        TaskObserver.Observe(InitializeLyricsWindowAsync(), "lyrics window initialization");
    }

    private async Task InitializeLyricsWindowAsync()
    {
        if (Volatile.Read(ref _isDisposed) != 0) return;
        AnchorToTaskbar();
        AttachToTaskbarHost();
        await EnsureLyricsWebViewReadyAsync();
        if (Volatile.Read(ref _isDisposed) != 0) return;
        ApplySpectrumTuning(_spectrumTuningSettings);
        PushCurrentLyricsToWebView();
        _timer.Start();
        UpdateSpectrumCaptureState();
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

        DetachWebViewMessageHandler();
        DetachLyricsWebViewController();
        DetachWebViewNavigationHandler();
        _isWebViewReady = false;
        _isWebDocumentReady = false;
        _pendingSpectrumValuesJson = null;
        var webViewControl = _lyricsWebViewControl;
        _lyricsWebViewControl = null;
        _lyricsWebViewElement = null;
        LyricsWebHost.Children.Clear();
        (webViewControl as IDisposable)?.Dispose();

        _lyricSyncService.Dispose();
        _localMediaCoverProvider?.Dispose();
        _audioSpectrumService.Dispose();
        _embeddedTaskbarAnchor.AttachmentLost -= OnEmbeddedAttachmentLost;
        _embeddedTaskbarAnchor.Dispose();
        _smartTopmostController.Dispose();
        _playerExtensions.Dispose();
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
            NativeWindowTheme.BringToFront(_smtcTimelineMonitorWindow);
            return;
        }

        Log.SetVerboseEnabled(true);
        var appVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? string.Empty;
        var monitorWindow = new SmtcTimelineMonitorWindow(smtcProvider, () =>
        {
            var fallback = _currentSettings.GetLyricsFallback();
            var selection = _currentSettings.GetLyricSourceSelection(_currentTrack?.SourceApp);
            return new MonitorPlaybackSnapshot(
                _lyricSyncService.GetDiagnostics(),
                _currentTrack,
                _playerExtensionContext?.SessionRevision,
                _playerExtensionContext?.NativeTrackId,
                _playerExtensions.State,
                _playerExtensions.IsPanelVisible,
                _playbackSnapshotStabilityGate.State.ToString(),
                fallback.PrimaryMode,
                LyricsFallbackPresentationPolicy.ShouldSkipLyricSearch(_currentSettings),
                selection.PreferOfficialDirect,
                _currentSettings.GetLyricMatchScoreThreshold(),
                _currentSettings.GetLyricMatchPreferredScoreThreshold(),
                appVersion, _playerExtensionContext?.Order);
        });
        monitorWindow.Closed += OnSmtcTimelineMonitorClosed;
        _smtcTimelineMonitorWindow = monitorWindow;
        NativeWindowTheme.BringToFront(monitorWindow);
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
            if (Volatile.Read(ref _isDisposed) == 0) PushStyleToWebView(_currentSettings);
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
            if (_neteaseGuide?.TryBegin(_currentSettings, _currentTrack, snapshot.IsPlaying) == true &&
                System.Windows.Application.Current is App application)
                application.CheckNeteaseOnFirstPlayback();

            _currentPlaybackPosition = snapshot.Position;
            _playerExtensionContext = _currentTrack is null ? null : new PlayerExtensionContext(
                _currentTrack, snapshot.SourceAppUserModelId, snapshot.SessionRevision, snapshot.Order,
                snapshot.NativeTrackId, snapshot.IsPlaying, snapshot.CanSeek);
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
                    PushCurrentLyricsToWebView(visibilityTransition.EnteredNoPlayback);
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
                    smtcProvider.SetCurrentLyricOffsets(0, 0);
                }
                else
                {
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
            _lastWebCurrentLineIndex = fallback is null ? frame.CurrentLineIndex : -1;
            _lastWebTrackId = snapshot.Track is null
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
            PushCurrentLyricsToWebView(isPlaybackFrame: true);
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
            PushCurrentLyricsToWebView(isPlaybackFrame: true);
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
            _playerExtensions.Update(_playerExtensionContext);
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
        PushSpectrumTuningToWebView(snapshot);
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

        return _lastWebCurrentLineIndex >= 0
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
            PushSpectrumToWebView(bars);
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
            PushCoverToWebView();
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
            PushCoverToWebView();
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
        PushCoverFallbackToWebView(coverIdentity);
    }

    // The fallback visual is derived from the cover identity, so a repeated push only restarts the
    // WebView fallback timer and resends the app icon payload.
    private void PushCoverFallbackToWebView(string coverIdentity)
    {
        if (string.Equals(coverIdentity, _lastPushedFallbackCoverIdentity, StringComparison.Ordinal))
        {
            return;
        }

        _lastPushedFallbackCoverIdentity = coverIdentity;
        PushCoverToWebView();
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

    private async Task EnsureLyricsWebViewReadyAsync()
    {
        if (Volatile.Read(ref _isDisposed) != 0 || _isWebViewReady || _isWebViewInitializing)
        {
            return;
        }

        _isWebViewInitializing = true;
        try
        {
            var webViewControl = EnsureWebViewControlCreated();
            var webViewUserDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TaskbarLyrics",
                "WebView2");
            Directory.CreateDirectory(webViewUserDataFolder);
            var webViewEnvironment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: webViewUserDataFolder);

            // Both awaits can finish after Close/Dispose on this dispatcher.
            // Never initialize a disposed control or reattach its callbacks.
            if (Volatile.Read(ref _isDisposed) != 0) return;

            TrySetDefaultBackgroundColor(webViewControl, System.Drawing.Color.Transparent);
            await EnsureCoreWebView2Async(webViewControl, webViewEnvironment);
            if (Volatile.Read(ref _isDisposed) != 0) return;
            var coreWebView2 = TryGetCoreWebView2(webViewControl);
            if (coreWebView2 is not null)
            {
                coreWebView2.Settings.IsStatusBarEnabled = false;
                coreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                coreWebView2.Settings.AreDevToolsEnabled = false;
                coreWebView2.Settings.IsZoomControlEnabled = false;
                coreWebView2.Settings.IsBuiltInErrorPageEnabled = false;
                coreWebView2.SetVirtualHostNameToFolderMapping(
                    "app.taskbarlyrics.local",
                    AppContext.BaseDirectory,
                    CoreWebView2HostResourceAccessKind.Allow);
                AttachWebViewMessageHandler(coreWebView2);
                AttachLyricsWebViewController(webViewControl);
            }

            AttachWebViewNavigationHandler(webViewControl);
            NavigateWebViewToString(GetLyricsWebUiHtml());
            _isWebViewReady = true;
            _isShowingWebErrorPage = false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            RecordDisplayDiagnostics($"WebInitializationFailed-{ex.GetType().Name}");
            _isWebViewReady = false;
            _isWebDocumentReady = false;
            _isShowingWebErrorPage = false;
        }
        finally
        {
            _isWebViewInitializing = false;
        }
    }

    private void PushCurrentLyricsToWebView(bool animateTransition = true, bool isPlaybackFrame = false)
    {
        if (!_isWebViewReady || !_isWebDocumentReady || _isShowingWebErrorPage ||
            (_awaitingPlaybackEntryFrame && !isPlaybackFrame))
        {
            return;
        }

        var script = LyricsWebViewScriptFactory.SetLyrics(
            _currentLine,
            _nextLine,
            _lastLineProgress,
            _lastWebCurrentLineIndex,
            _lastWebTrackId,
            _isCurrentFramePureMusic,
            _isCurrentPlaybackPlaying,
            _lastWordScanProgress,
            _currentTranslation,
            _nextTranslation,
            _currentSettings.ShowLyricTranslation && _hasTrackTranslation,
            animateTransition && _regionVisibility.IsInteractive,
            _lyricsPresentationScene);
        PublishPresentationCommand("lyrics", script, "lyrics web view update");
        _awaitingPlaybackEntryFrame = false;
        _regionVisibility.OnFrameDispatched();
    }

    private void PushCoverToWebView()
    {
        if (!_isWebViewReady || !_isWebDocumentReady || _isShowingWebErrorPage)
        {
            return;
        }

        var script = LyricsWebViewScriptFactory.SetCover(
            _currentCoverDataUri,
            "TL",
            string.Empty,
            _currentCoverFallbackIconDataUri,
            _coverVisualTransition.VisualIdentity);
        PublishPresentationCommand("cover", script, "lyrics cover update");
    }

    private void PushSpectrumToWebView(IReadOnlyList<float> bars)
    {
        if (!_isWebViewReady || !_isWebDocumentReady || _isShowingWebErrorPage)
        {
            return;
        }

        var script = LyricsWebViewScriptFactory.SetSpectrum(bars);
        if (_isSpectrumScriptPending)
        {
            _pendingSpectrumValuesJson = script;
            return;
        }

        SendSpectrumToWebView(script);
    }

    private void PushSpectrumTuningToWebView(SpectrumTuningSettings settings)
    {
        if (!_isWebViewReady || !_isWebDocumentReady || _isShowingWebErrorPage)
        {
            return;
        }

        var script = LyricsWebViewScriptFactory.SetSpectrumTuning(settings);
        PublishPresentationCommand("spectrumTuning", script, "lyrics spectrum tuning update");
    }

    private void SendSpectrumToWebView(string script)
    {
        var task = ExecuteWebScriptAsync(script);
        if (task is null)
        {
            return;
        }

        _isSpectrumScriptPending = true;
        PresentationCommandCreated?.Invoke(new LyricsPresentationCommand("spectrum", script));
        TaskObserver.Observe(CompleteSpectrumScriptAsync(task), "lyrics spectrum update");
    }

    private void PublishPresentationCommand(string slot, string script, string operation)
    {
        PresentationCommandCreated?.Invoke(new LyricsPresentationCommand(slot, script));
        TaskObserver.Observe(ExecuteWebScriptAsync(script), operation);
    }

    private async Task CompleteSpectrumScriptAsync(Task scriptTask)
    {
        try
        {
            await scriptTask.ConfigureAwait(false);
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                _isSpectrumScriptPending = false;
                var pendingValuesJson = _pendingSpectrumValuesJson;
                _pendingSpectrumValuesJson = null;
                if (!string.IsNullOrEmpty(pendingValuesJson) &&
                    _isWebViewReady &&
                    _isWebDocumentReady &&
                    !_isShowingWebErrorPage)
                {
                    SendSpectrumToWebView(pendingValuesJson);
                }
            });
        }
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

    private void OnLyricsWebViewNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (Volatile.Read(ref _isDisposed) != 0) return;
        _backgroundSampler.Reset();
        RecordDisplayDiagnostics($"NavigationCompleted-{e.IsSuccess}-{e.WebErrorStatus}");
        if (!e.IsSuccess)
        {
            _isWebDocumentReady = false;
            if (!_isShowingWebErrorPage)
            {
                _isShowingWebErrorPage = true;
                NavigateWebViewToString(GetLyricsWebErrorHtml($"WebView navigation failed: {e.WebErrorStatus}"));
            }
            return;
        }
        _isWebDocumentReady = true;
        if (_lyricsWebViewElement is not null)
        {
            _lyricsWebViewElement.Visibility = Visibility.Visible;
        }

        if (_isShowingWebErrorPage)
        {
            return;
        }

        // The WebView starts hidden to avoid a white native surface. Wait for its
        // first visible WPF layout before sending content that measures the viewport.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Volatile.Read(ref _isDisposed) != 0 || !_isWebDocumentReady || _isShowingWebErrorPage)
            {
                return;
            }

            RefreshLyricsWebViewLayout();
            _regionVisibility.OnDocumentReady();
            ReplayPresentationState();
            _backgroundSampler.ReplayPanelHold();
            RecordDisplayDiagnostics("DocumentReady", capture: true);
        }), DispatcherPriority.Loaded);
    }

    private void AttachWebViewMessageHandler(CoreWebView2 coreWebView2)
    {
        DetachWebViewMessageHandler();
        _lyricsCoreWebView2 = coreWebView2;
        coreWebView2.WebMessageReceived += OnLyricsWebViewMessageReceived;
    }

    private void DetachWebViewMessageHandler()
    {
        if (_lyricsCoreWebView2 is null)
        {
            return;
        }

        _lyricsCoreWebView2.WebMessageReceived -= OnLyricsWebViewMessageReceived;
        _lyricsCoreWebView2 = null;
    }

    private void AttachLyricsWebViewController(object webViewControl)
    {
        DetachLyricsWebViewController();

        if (!TryGetLyricsWebViewController(webViewControl, out var controller, out var failureReason))
        {
            ReportWebViewControllerMonitoringFailure(webViewControl, failureReason);
            return;
        }

        try
        {
            controller.ShouldDetectMonitorScaleChanges = true;
            controller.RasterizationScaleChanged += OnLyricsWebViewRasterizationScaleChanged;
            _lyricsWebViewController = controller;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            ReportWebViewControllerMonitoringFailure(webViewControl, ex.GetType().Name);
        }
    }

    internal static bool TryGetLyricsWebViewController(
        object webViewControl,
        out CoreWebView2Controller controller,
        out string failureReason)
    {
        controller = null!;
        failureReason = string.Empty;
        try
        {
            var webViewBaseField = webViewControl.GetType().GetField(
                "m_webview2Base",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var webViewBase = webViewBaseField?.GetValue(webViewControl);
            var controllerProperty = webViewBase?.GetType().GetProperty(
                "CoreWebView2Controller",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (controllerProperty?.GetValue(webViewBase) is CoreWebView2Controller resolvedController)
            {
                controller = resolvedController;
                return true;
            }

            failureReason = "ControllerNotExposedByWpfHost";
            return false;
        }
        catch (Exception ex) when (ex is TargetInvocationException or MemberAccessException or InvalidOperationException)
        {
            failureReason = ex.GetType().Name;
            return false;
        }
    }

    private void ReportWebViewControllerMonitoringFailure(object webViewControl, string failureReason)
    {
        if (_hasReportedWebViewControllerMonitoringFailure)
        {
            return;
        }

        _hasReportedWebViewControllerMonitoringFailure = true;
        var assemblyVersion = webViewControl.GetType().Assembly.GetName().Version?.ToString() ?? "Unknown";
        Log.Diagnostic(
            "DPI-WEBVIEW",
            $"ControllerMonitoringUnavailable Reason='{failureReason}' WebViewAssemblyVersion='{assemblyVersion}' " +
            "Fallback='WpfDpiChangedAndDisplaySettingsRefresh'");
    }

    private void DetachLyricsWebViewController()
    {
        if (_lyricsWebViewController is null)
        {
            return;
        }

        _lyricsWebViewController.RasterizationScaleChanged -= OnLyricsWebViewRasterizationScaleChanged;
        _lyricsWebViewController = null;
    }

    private void OnLyricsWebViewRasterizationScaleChanged(object? sender, object e)
    {
        QueueDisplayLayoutRefresh();
    }

    private void OnLyricsWebViewMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var message = LyricsWebMessageRouter.Parse(e.TryGetWebMessageAsString());
            if (LyricsWebMessageRouter.TryGetLyricBackground(message, out var sample))
            {
                if (_lyricsWebViewElement is { } webView)
                    TaskObserver.Observe(_backgroundSampler.SampleAsync(webView, sample,
                        () => _isLyricsContentVisible && _regionVisibility.IsInteractive &&
                            _isWebDocumentReady && !_isShowingWebErrorPage && !_floatingPlacement.IsDragging &&
                            !SystemParameters.HighContrast), "adaptive lyric color");
                return;
            }
            if (LyricsWebMessageRouter.TryGetRegionVisibilityCompleted(message, out var regionGeneration, out var regionVisible))
            {
                _regionVisibility.Complete(regionGeneration, regionVisible);
                return;
            }
            if (LyricsWebMessageRouter.TryGetControlPanelTrigger(message, out var click, out var area, out var activation))
            {
                OnCoverClick(click, area, activation);
                return;
            }
            if (message?.Payload is not { ValueKind: JsonValueKind.Object } payload ||
                !string.Equals(message.Type, "coverDecodeError", StringComparison.Ordinal))
            {
                return;
            }

            var messageTrackId = payload.TryGetProperty("trackId", out var trackElement)
                ? trackElement.GetString() ?? string.Empty
                : string.Empty;
            var mime = payload.TryGetProperty("mime", out var mimeElement)
                ? mimeElement.GetString() ?? string.Empty
                : string.Empty;
            var uriLength = payload.TryGetProperty("uriLength", out var lengthElement) && lengthElement.TryGetInt32(out var length)
                ? length
                : 0;
            var generation = payload.TryGetProperty("generation", out var generationElement) && generationElement.TryGetInt32(out var value)
                ? value
                : 0;
            var activeTrack = _currentTrack;

            Log.Diagnostic(
                "COVER-WEB",
                $"DecodeFailed MessageTrack='{ToDiagnosticLogValue(messageTrackId)}' " +
                $"ActiveTrack='{ToDiagnosticLogValue(activeTrack?.Id)}' Source='{ToDiagnosticLogValue(activeTrack?.SourceApp)}' " +
                $"Title='{ToDiagnosticLogValue(activeTrack?.Title)}' Mime='{ToDiagnosticLogValue(mime)}' " +
                $"DataUriLength={uriLength} Generation={generation}");
        }
        catch (Exception ex)
        {
            Log.Diagnostic(
                "COVER-WEB",
                $"MessageParseFailed Exception='{ex.GetType().Name}' HResult=0x{ex.HResult:X8} " +
                $"Message='{ToDiagnosticLogValue(ex.Message)}'");
        }
    }

    private void PushStyleToWebView(AppSettings settings)
    {
        if (!_isWebViewReady || !_isWebDocumentReady || _isShowingWebErrorPage)
        {
            return;
        }

        var script = LyricsStyleScriptFactory.Create(
            settings,
            GetTargetPixelsPerDip(), GetTargetTaskbarBounds());
        PublishPresentationCommand("style", script, "lyrics style update");
    }

    private object EnsureWebViewControlCreated()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _isDisposed) != 0, this);
        if (_lyricsWebViewControl is not null && _lyricsWebViewElement is not null)
        {
            return _lyricsWebViewControl;
        }

        object control = new WebView2();

        if (control is not FrameworkElement element || control is not UIElement uiElement)
        {
            throw new InvalidOperationException("WebView control is not a WPF element.");
        }

        element.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
        element.VerticalAlignment = System.Windows.VerticalAlignment.Stretch;
        element.Focusable = false;
        element.IsHitTestVisible = true;
        // A taskbar child may become visible before its first WebView document is ready.
        // Keep the uninitialized native surface out of the taskbar until it has painted.
        element.Visibility = Visibility.Hidden;

        LyricsWebHost.Children.Clear();
        LyricsWebHost.Children.Add(uiElement);

        _lyricsWebViewControl = control;
        _lyricsWebViewElement = element;
        return control;
    }

    private static async Task EnsureCoreWebView2Async(object webViewControl, CoreWebView2Environment environment)
    {
        var ensureMethod = webViewControl.GetType().GetMethod(
            "EnsureCoreWebView2Async",
            new[] { typeof(CoreWebView2Environment) });
        if (ensureMethod is null)
        {
            throw new MissingMethodException(
                webViewControl.GetType().FullName,
                "EnsureCoreWebView2Async");
        }

        var ensureTask = ensureMethod.Invoke(webViewControl, new object?[] { environment }) as Task;
        if (ensureTask is null)
        {
            throw new InvalidOperationException("EnsureCoreWebView2Async did not return Task.");
        }

        await ensureTask.ConfigureAwait(true);
    }

    private static void TrySetDefaultBackgroundColor(object webViewControl, System.Drawing.Color color)
    {
        var property = webViewControl.GetType().GetProperty("DefaultBackgroundColor");
        if (property is null || !property.CanWrite || property.PropertyType != typeof(System.Drawing.Color))
        {
            return;
        }

        property.SetValue(webViewControl, color);
    }

    private static CoreWebView2? TryGetCoreWebView2(object webViewControl)
    {
        var property = webViewControl.GetType().GetProperty("CoreWebView2");
        return property?.GetValue(webViewControl) as CoreWebView2;
    }

    private void AttachWebViewNavigationHandler(object webViewControl)
    {
        DetachWebViewNavigationHandler();
        var eventInfo = webViewControl.GetType().GetEvent("NavigationCompleted");
        if (eventInfo?.EventHandlerType is null)
        {
            return;
        }

        var handlerMethod = GetType().GetMethod(
            nameof(OnLyricsWebViewNavigationCompleted),
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (handlerMethod is null)
        {
            return;
        }

        var handler = Delegate.CreateDelegate(
            eventInfo.EventHandlerType,
            this,
            handlerMethod,
            throwOnBindFailure: false);
        if (handler is null)
        {
            return;
        }

        eventInfo.AddEventHandler(webViewControl, handler);
        _lyricsNavigationCompletedEvent = eventInfo;
        _lyricsNavigationCompletedHandler = handler;
    }

    private void DetachWebViewNavigationHandler()
    {
        if (_lyricsWebViewControl is null ||
            _lyricsNavigationCompletedEvent is null ||
            _lyricsNavigationCompletedHandler is null)
        {
            return;
        }

        _lyricsNavigationCompletedEvent.RemoveEventHandler(_lyricsWebViewControl, _lyricsNavigationCompletedHandler);
        _lyricsNavigationCompletedEvent = null;
        _lyricsNavigationCompletedHandler = null;
    }

    internal void ReloadForUiLanguage()
    {
        if (Volatile.Read(ref _isDisposed) != 0)
        {
            return;
        }

        CloseControlPanel(animate: false);
        _smtcTimelineMonitorWindow?.ReloadForUiLanguage();
        _isWebDocumentReady = false;
        _isShowingWebErrorPage = false;
        if (_isWebViewReady)
        {
            NavigateWebViewToString(GetLyricsWebUiHtml());
        }
    }

    private void NavigateWebViewToString(string html)
    {
        if (_lyricsWebViewControl is null)
        {
            return;
        }

        var method = _lyricsWebViewControl.GetType().GetMethod("NavigateToString", new[] { typeof(string) });
        method?.Invoke(_lyricsWebViewControl, new object?[] { html });
    }

    private Task? ExecuteWebScriptAsync(string script)
    {
        try
        {
            if (_lyricsWebViewControl is null)
            {
                return null;
            }

            var method = _lyricsWebViewControl.GetType().GetMethod("ExecuteScriptAsync", new[] { typeof(string) });
            return method?.Invoke(_lyricsWebViewControl, new object?[] { script }) as Task;
        }
        catch (Exception exception)
        {
            Log.Error($"Lyrics web script dispatch failed: {exception}");
            return null;
        }
    }

    internal static string GetLyricsWebUiHtml()
    {
        try
        {
            var lyricsWebDir = Path.Combine(AppContext.BaseDirectory, "Web", "Lyrics");
            var template = File.ReadAllText(Path.Combine(lyricsWebDir, "index.html"));
            var style = File.ReadAllText(Path.Combine(lyricsWebDir, "style.css"));
            var script = Text.CreateWebBootstrap() + "\nwindow.taskbarLyricsI18n.translateDocument();\n" + string.Join(Environment.NewLine, [
                File.ReadAllText(Path.Combine(lyricsWebDir, "bridge.js")),
                File.ReadAllText(Path.Combine(lyricsWebDir, "state.js")),
                File.ReadAllText(Path.Combine(lyricsWebDir, "presentation.js")),
                File.ReadAllText(Path.Combine(lyricsWebDir, "app.js"))
            ]);

            return template
                .Replace("{{COVER_THEME}}", NativeWindowTheme.IsLight ? "light" : "dark", StringComparison.Ordinal)
                .Replace("{{STYLE_CSS}}", style, StringComparison.Ordinal)
                .Replace("{{APP_JS}}", script, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            return GetLyricsWebErrorHtml($"Failed to load lyrics web UI: {ex.Message}");
        }
    }

    private static string GetLyricsWebErrorHtml(string message)
    {
        var safeMessage = System.Net.WebUtility.HtmlEncode(message);
        return $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <style>
    html, body {
      width: 100%;
      height: 100%;
      margin: 0;
      padding: 0;
      background: #121212;
      color: #f8f8f8;
      font-family: "Segoe UI", "Microsoft YaHei UI", sans-serif;
      display: flex;
      align-items: center;
      justify-content: center;
    }
    .error {
      padding: 8px 10px;
      font-size: 12px;
      line-height: 1.25;
      border-radius: 6px;
      border: 1px solid rgba(255, 255, 255, 0.2);
      background: rgba(255, 255, 255, 0.06);
      max-width: 100%;
      white-space: pre-wrap;
      word-break: break-word;
    }
  </style>
</head>
<body>
  <div class="error">{{safeMessage}}</div>
</body>
</html>
""";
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

    private void DetachAndRequestRecreation()
    {
        if (_windowRecreationRequested || Volatile.Read(ref _isDisposed) != 0) return;
        _windowRecreationRequested = true;
        RecordDisplayDiagnostics("RecreationRequested");
        Hide();
        // Leaving an established cross-process embedding permanently invalidates
        // this HWND's layered composition surface: the window keeps its content
        // but DWM never composites it as a top-level window again (verified with
        // native probes; no style, visibility, or reparent sequence revives it).
        // Delegate to the host to replace this window with a fresh one.
        _embeddedTaskbarAnchor.Detach(keepHidden: true);
        Log.Diagnostic("EMBED", "Established embedding left; requesting lyrics window recreation.");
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
        RefreshLyricsWebViewLayout();
        AttachToTaskbarHost();
        PushStyleToWebView(_currentSettings);
    }

    private void RefreshLyricsWebViewLayout()
    {
        if (_lyricsWebViewControl is null || _lyricsWebViewElement is null)
        {
            return;
        }

        _lyricsWebViewElement.InvalidateArrange();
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
        _lastWebCurrentLineIndex = -1;
        _lastWebTrackId = string.Empty;
        _isCurrentFramePureMusic = false;
        _isCurrentPlaybackPlaying = false;
        _lyricsPresentationScene = LyricsPresentationScene.NoPlayback;
        UpdateSpectrumCaptureState();

        if (_musicSessionProvider is SmtcMusicSessionProvider smtcProvider)
        {
            smtcProvider.SetCurrentLyricOffsets(0, 0);
        }
    }

}

internal sealed class LyricsContentVisibilityChangedEventArgs(bool isVisible) : EventArgs
{
    public bool IsVisible { get; } = isVisible;
}
