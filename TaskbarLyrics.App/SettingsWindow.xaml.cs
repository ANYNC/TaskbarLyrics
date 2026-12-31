using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Services;
using TaskbarLyrics.Core.Utilities;
using Drawing = System.Drawing;

namespace TaskbarLyrics.App;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly PlayerExtensionRegistry _playerExtensions;
    private readonly TrackLyricOffsetStore _trackLyricOffsetStore;
    private readonly Func<Task<CurrentTrackLyricsContext?>> _getCurrentTrackLyricsContext;
    private readonly Func<LyricDiagnosticRunner> _createLyricDiagnosticRunner;
    private readonly Func<TrackInfo, ResolvedLyrics, CancellationToken, Task<bool>> _tryApplyResolvedLyrics;
    private readonly Func<TrackInfo, ResolvedLyrics, CancellationToken, Task<ResolvedLyricCacheStoreResult>> _rememberResolvedLyrics;
    private readonly Action _clearLyricCache;
    private readonly DispatcherTimer _trackOffsetRefreshTimer;
    private bool _isWebReady;
    private bool _isNavigationReady;
    private bool _isClosed;
    private long _updateStatusSequence;


    private static AppUpdateService? UpdateService => (System.Windows.Application.Current as App)?.Updates;

    private Stopwatch? _closeStopwatch;
    private bool _isTrackOffsetRefreshRunning;
    private bool _isLyricDiagnosticsTrackRefreshRunning;
    private bool _isRuntimeStateRefreshRunning;
    private bool _isTrackOffsetsPageActive;
    private bool _isLyricDiagnosticsPageActive;
    private string _lastCurrentTrackOffsetPayloadJson = string.Empty;
    private string _lastLyricDiagnosticsTrackPayloadJson = string.Empty;
    private TrackOffsetQueryPayload _trackOffsetQuery = new();
    private string? _pendingPage;
    private string _currentPage = "sources";
    private string? _initialBootstrapScriptId;
    private string? _localeBootstrapScriptId;
    private bool _pendingFocusCurrentTrack;
    private string? _pendingPlayerSourceId;
    private bool _managePlugins;
    private readonly BetterNcmSetup _pluginSetup = AppCompositionRoot.CreatePluginSetup();
    private string? _pendingUpdateVersion;
    private bool _hasPendingPreviewChanges;
    private string? _taskbarEmbeddingStatus;
    private SpectrumDisplayMode? _pendingSpectrumDisplayMode;
    private string _lastSpectrumCaptureStateJson = string.Empty;
    private CancellationTokenSource? _lyricDiagnosticsCancellation;
    private CancellationTokenSource? _lyricDiagnosticsApplyCancellation;
    private LyricDiagnosticRunner? _lyricDiagnosticRunner;
    private CancellationTokenSource? _playerSessionDiscoveryCancellation;
    private Dictionary<string, AvailablePlayerSession> _discoveredPlayerSessions =
        new Dictionary<string, AvailablePlayerSession>(StringComparer.OrdinalIgnoreCase);

    internal SettingsWindow(
        AppSettings settings,
        TrackLyricOffsetStore trackLyricOffsetStore,
        Func<Task<CurrentTrackLyricsContext?>> getCurrentTrackLyricsContext,
        Func<LyricDiagnosticRunner> createLyricDiagnosticRunner,
        Func<TrackInfo, ResolvedLyrics, CancellationToken, Task<bool>> tryApplyResolvedLyrics,
        Func<TrackInfo, ResolvedLyrics, CancellationToken, Task<ResolvedLyricCacheStoreResult>> rememberResolvedLyrics,
        Action clearLyricCache,
        PlayerExtensionRegistry? playerExtensions = null)
    {
        InitializeComponent();
        AppIconProvider.ApplyWindowIcon(this);
        _settings = settings;
        _playerExtensions = playerExtensions ?? AppCompositionRoot.BuiltInPlayerExtensions;
        _trackLyricOffsetStore = trackLyricOffsetStore;
        _getCurrentTrackLyricsContext = getCurrentTrackLyricsContext;
        _createLyricDiagnosticRunner = createLyricDiagnosticRunner;
        _tryApplyResolvedLyrics = tryApplyResolvedLyrics;
        _rememberResolvedLyrics = rememberResolvedLyrics;
        _clearLyricCache = clearLyricCache;
        _trackOffsetRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _trackOffsetRefreshTimer.Tick += TrackOffsetRefreshTimer_Tick;
        ApplyWindowTheme();

        SourceInitialized += SettingsWindow_SourceInitialized;
        Loaded += SettingsWindow_Loaded;
        Activated += SettingsWindow_Activated;
        StateChanged += SettingsWindow_StateChanged;
        Closing += SettingsWindow_Closing;
        Closed += SettingsWindow_Closed;
        UpdateChecker.Changed += OnUpdateChanged;
        if (UpdateService is { } updates) updates.Changed += OnUpdateActionChanged;
        NativeWindowTheme.ThemeChanged += OnWindowThemeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void SettingsWindow_SourceInitialized(object? sender, EventArgs e)
    {
        NativeWindowTheme.AttachFramelessWindowChrome(this);
        ApplyInitialWindowBounds();
        ApplyWindowTheme();
    }

    private void ApplyInitialWindowBounds()
    {
        var workArea = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, workArea.Width);
        MinHeight = Math.Min(MinHeight, workArea.Height);
        Width = Math.Clamp(Width, MinWidth, workArea.Width);
        Height = Math.Clamp(Height, MinHeight, workArea.Height);
    }

    private void SettingsWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        TaskObserver.Observe(InitializeSettingsWebViewAndStartRefreshAsync(), "settings web view initialization");
    }

    private async Task InitializeSettingsWebViewAndStartRefreshAsync()
    {
        await InitializeSettingsWebViewAsync();
        if (!_isClosed)
        {
            _trackOffsetRefreshTimer.Start();
        }
    }

    private void SettingsWindow_Activated(object? sender, EventArgs e)
    {
        ApplyWindowTheme();
    }

    private void SettingsWindow_StateChanged(object? sender, EventArgs e)
    {
        TaskObserver.Observe(PushWindowStateToWebAsync(), "settings window state update");
    }

    private void SettingsWindow_Closing(object? sender, CancelEventArgs e)
    {
        _closeStopwatch = Stopwatch.StartNew();
        LogCloseStage("Closing");
        Log.Debug($"[SHUTDOWN] Scope='SettingsWindow' AppExiting={(System.Windows.Application.Current as App)?.IsExiting == true} WebReady={_isWebReady} PendingPreviewChanges={_hasPendingPreviewChanges}");
    }

    private void SettingsWindow_Closed(object? sender, EventArgs e)
    {
        _isClosed = true;
        _pluginSetup.Cancel();
        UpdateChecker.Changed -= OnUpdateChanged;
        if (UpdateService is { } updates) updates.Changed -= OnUpdateActionChanged;


        _isWebReady = false;
        LogCloseStage("Closed.Begin");
        var playerDiscoveryCancellation = Interlocked.Exchange(ref _playerSessionDiscoveryCancellation, null);
        playerDiscoveryCancellation?.Cancel();
        playerDiscoveryCancellation?.Dispose();
        LogCloseStage("PlayerDiscovery.Cancel.End");
        if (_hasPendingPreviewChanges)
        {
            LogCloseStage("SavePreview.Begin");
            SaveSettings();
            _hasPendingPreviewChanges = false;
            LogCloseStage("SavePreview.End");
        }

        LogCloseStage("Diagnostics.Dispose.Begin");
        NativeWindowTheme.ThemeChanged -= OnWindowThemeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        var diagnosticsCancellation = Interlocked.Exchange(ref _lyricDiagnosticsCancellation, null);
        diagnosticsCancellation?.Cancel();
        diagnosticsCancellation?.Dispose();
        var diagnosticsApplyCancellation = Interlocked.Exchange(ref _lyricDiagnosticsApplyCancellation, null);
        diagnosticsApplyCancellation?.Cancel();
        diagnosticsApplyCancellation?.Dispose();
        var diagnosticRunner = Interlocked.Exchange(ref _lyricDiagnosticRunner, null);
        diagnosticRunner?.Dispose();
        _trackOffsetRefreshTimer.Stop();
        _trackOffsetRefreshTimer.Tick -= TrackOffsetRefreshTimer_Tick;
        LogCloseStage("Diagnostics.Dispose.End");

        LogCloseStage("WebView.NavigateBlank.Begin");
        if (SettingsWebView.CoreWebView2 is not null)
        {
            SettingsWebView.CoreWebView2.WebMessageReceived -= SettingsWebView_WebMessageReceived;
            SettingsWebView.CoreWebView2.Navigate("about:blank");
        }
        LogCloseStage("WebView.NavigateBlank.End");

        LogCloseStage("WebView.Dispose.Begin");
        SettingsWebView.Dispose();
        LogCloseStage("WebView.Dispose.End");
        LogCloseStage("Closed.End");
    }

    private void LogCloseStage(string stage)
    {
        _closeStopwatch ??= Stopwatch.StartNew();
        Log.Debug($"[SHUTDOWN] Scope='SettingsWindow' Stage='{stage}' ElapsedMs={_closeStopwatch.ElapsedMilliseconds} ThreadId={Environment.CurrentManagedThreadId}");
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        Dispatcher.BeginInvoke(
            () => TaskObserver.Observe(PushSettingsToWebAsync(), "settings display list update"),
            DispatcherPriority.Background);
    }

    private async Task InitializeSettingsWebViewAsync()
    {
        if (_isWebReady || _isClosed)
        {
            return;
        }

        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TaskbarLyrics",
            "WebView2",
            "Settings");
        var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        if (_isClosed)
        {
            return;
        }

        try
        {
            await SettingsWebView.EnsureCoreWebView2Async(environment);
        }
        catch (Exception) when (_isClosed)
        {
            return;
        }

        if (_isClosed)
        {
            return;
        }

        ApplyWindowTheme();

        var core = SettingsWebView.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;
        core.WebMessageReceived += SettingsWebView_WebMessageReceived;

        core.SetVirtualHostNameToFolderMapping(
            "app.taskbarlyrics.local",
            AppContext.BaseDirectory,
            CoreWebView2HostResourceAccessKind.Allow);

        await RegisterBootstrapScriptsAsync(core, _pendingPage);
        if (_isClosed) return;

        var settingsAppIndexPath = Path.Combine(AppContext.BaseDirectory, "Web", "SettingsApp", "index.html");
        if (File.Exists(settingsAppIndexPath))
        {
            SettingsWebView.Source = new Uri("https://app.taskbarlyrics.local/Web/SettingsApp/index.html");
        }
        else
        {
            var htmlPath = Path.Combine(AppContext.BaseDirectory, "Web", "Settings", "settings.html");
            SettingsWebView.Source = new Uri(htmlPath);
        }
        _isWebReady = true;
    }

    internal void ReloadForUiLanguage()
    {
        TaskObserver.Observe(ReloadForUiLanguageAsync(), "settings web view language reload");
    }

    private async Task ReloadForUiLanguageAsync()
    {
        if (_isClosed || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        Title = Text.T("UI_TaskbarLyricsSettings_27");
        // The reload resets the web page to its default tab; render the current tab on first paint and keep it.
        _pluginSetup.Cancel();
        _isNavigationReady = false;
        _pendingPage ??= _currentPage;
        await RegisterBootstrapScriptsAsync(SettingsWebView.CoreWebView2, _pendingPage);
        if (!_isClosed)
        {
            SettingsWebView.CoreWebView2.Reload();
        }
    }

    private async Task RegisterBootstrapScriptsAsync(CoreWebView2 core, string? initialPage)
    {
        if (!string.IsNullOrEmpty(_initialBootstrapScriptId))
        {
            core.RemoveScriptToExecuteOnDocumentCreated(_initialBootstrapScriptId);
            _initialBootstrapScriptId = null;
        }

        if (!string.IsNullOrEmpty(_localeBootstrapScriptId))
        {
            core.RemoveScriptToExecuteOnDocumentCreated(_localeBootstrapScriptId);
            _localeBootstrapScriptId = null;
        }

        _initialBootstrapScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            CreateInitialPageScript(initialPage));
        if (_isClosed)
        {
            return;
        }

        _localeBootstrapScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(
            Text.CreateWebBootstrap());
    }

    private void SettingsWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        TaskObserver.Observe(HandleSettingsWebMessageAsync(e), "settings web message");
    }

    private async Task HandleSettingsWebMessageAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        var messageJson = e.TryGetWebMessageAsString();
        if (string.IsNullOrWhiteSpace(messageJson))
        {
            messageJson = e.WebMessageAsJson;
        }

        var message = SettingsWebMessageRouter.Parse(messageJson);
        if (message?.Type is null)
        {
            return;
        }

        if (SettingsWebMessageRouter.IsPluginCommand(message, e.Source))
        {
            // The drawer preview is passive. Only the manager itself replaces the first-play notice.
            if (message.Type == "checkNeteasePlugins" && System.Windows.Application.Current is App pluginApp)
                pluginApp.RememberNeteasePluginGuide();
            if (message.Type == "cancelNeteasePlugins") _pluginSetup.Cancel();
            else await _pluginSetup.RunAsync(message.Type == "installNeteasePlugins", report =>
            {
                if (!_isClosed && _isNavigationReady)
                    TaskObserver.Observe(SettingsWebView.ExecuteScriptAsync(
                        WebViewMessageScriptFactory.Dispatch("settingsApp", "neteasePlugins", report)), "plugin setup");
            });
            return;
        }

        switch (message.Type)
        {
            case "ready":
                _isNavigationReady = true;
                await PushSettingsToWebAsync();
                await PushWindowStateToWebAsync();
                if (UpdateChecker.Current is { } update)
                    await PushCheckedUpdateAsync(update);
                else if (UpdateService?.Current is { } action)
                    await PushStandaloneUpdateAsync(action);
                await PushPendingNavigationAsync();
                await PushPendingSpectrumDisplayModeAsync();
                await PushSpectrumCaptureStateAsync(force: true);
                if (_isLyricDiagnosticsPageActive || _currentPage == "lyricDiagnostics")
                {
                    _isLyricDiagnosticsPageActive = true;
                    await PushCurrentLyricDiagnosticsTrackToWebAsync(force: true);
                }
                if (UpdateChecker.Current is { } notesResult) await LoadUpdateNotesAsync(notesResult);
                break;
            case "update":
                ApplyWebSettingUpdate(message.Key, message.Value);
                _hasPendingPreviewChanges = !await SaveSettingsAndNotifyWebAsync();
                if (RequiresSettingsStateRefresh(message.Key))
                {
                    await PushSettingsToWebAsync();
                }
                else if (IsLyricsLayoutSetting(message.Key))
                {
                    await PushLyricsLayoutPreviewAsync();
                }
                if (message.Key is "lyricsFallback" or "spectrumDisplayMode")
                {
                    await PushSpectrumCaptureStateAsync();
                }
                break;
            case "previewUpdate":
                if (!IsPreviewableSetting(message.Key))
                {
                    break;
                }

                ApplyWebSettingUpdate(message.Key, message.Value);
                _hasPendingPreviewChanges = true;
                if (System.Windows.Application.Current is App previewApp)
                {
                    previewApp.PreviewSettings(_settings);
                }

                if (IsLyricsLayoutSetting(message.Key))
                {
                    await PushLyricsLayoutPreviewAsync(includeInputBounds: false);
                }
                break;
            case "reorderSources":
                ApplySourceOrder(message.Value);
                await SaveSettingsAndNotifyWebAsync();
                break;
            case "discoverPlayerSessions":
                await DiscoverPlayerSessionsAsync();
                break;
            case "addPlayerSource":
                if (SettingsWebMessageRouter.TryParseCustomPlayerSourceAddRequest(message.Value, out var addRequest) &&
                    _discoveredPlayerSessions.TryGetValue(addRequest.SourceAppUserModelId, out var discovered) &&
                    !discovered.IsBuiltIn &&
                    _settings.AddCustomPlayerSource(addRequest.SourceAppUserModelId, addRequest.DisplayName,
                        addRequest.IconDataUrl, addRequest.PresetIconId, addRequest.PresetIconColor,
                        addRequest.Enabled, addRequest.LyricProviders))
                {
                    await SaveSettingsAndNotifyWebAsync();
                    await PushSettingsToWebAsync();
                }
                else if (_isWebReady && SettingsWebView.CoreWebView2 is not null)
                {
                    await SettingsWebView.ExecuteScriptAsync(WebViewMessageScriptFactory.Dispatch(
                        "settingsApp", "playerSourceActionResult", new { message = Text.T("UI_CannotAddThePlayerRefreshMediaSessionsAndRetry") }));
                }
                break;
            case "removePlayerSource":
                if (message.Value is { ValueKind: JsonValueKind.String } removePayload &&
                    _settings.RemoveCustomPlayerSource(removePayload.GetString()))
                {
                    await SaveSettingsAndNotifyWebAsync();
                    await PushSettingsToWebAsync();
                }
                break;
            case "updatePlayerSource":
                if (SettingsWebMessageRouter.TryParseCustomPlayerSourceAddRequest(message.Value, out var updateRequest) &&
                    _settings.UpdateCustomPlayerSource(updateRequest.SourceAppUserModelId, updateRequest.DisplayName,
                        updateRequest.IconDataUrl, updateRequest.PresetIconId, updateRequest.PresetIconColor))
                {
                    await SaveSettingsAndNotifyWebAsync();
                    await PushSettingsToWebAsync();
                }
                else if (_isWebReady && SettingsWebView.CoreWebView2 is not null)
                {
                    await SettingsWebView.ExecuteScriptAsync(WebViewMessageScriptFactory.Dispatch(
                        "settingsApp", "playerSourceActionResult", new { message = Text.T("UI_CannotSavePlayerInformationPleaseRetry") }));
                }
                break;
            case "resetDefaults":
                await ResetDefaultsAsync();
                break;
            case "resetWindowPresentation":
                if (!SettingsWebMessageRouter.TryParseWindowPresentation(message.Value, out var resetFloating)) break;
                _settings.ResetWindowPresentation(resetFloating);
                App.ApplyStartupForegroundColor(_settings);
                if (!resetFloating && !_settings.UseFloatingWindow) ClampEmbeddedLayoutToCurrentDisplays();
                if (await SaveSettingsAndNotifyWebAsync() && resetFloating && System.Windows.Application.Current is App resetApp)
                    resetApp.ResetFloatingPositions();
                await PushSettingsToWebAsync();
                break;
            case "resetLyricsLayoutBase":
                _settings.ResetLyricsLayoutBase();
                await SaveSettingsAndNotifyWebAsync();
                await PushSettingsToWebAsync();
                break;
            case "resetMediaHotkey":
                ResetMediaHotkey(message.Value);
                await SaveSettingsAndNotifyWebAsync();
                await PushSettingsToWebAsync();
                break;
            case "clearCache":
                _clearLyricCache();
                break;
            case "openSmtcMonitor":
                if (System.Windows.Application.Current is App smtcApp)
                {
                    smtcApp.OpenSmtcTimelineMonitorWindow();
                }
                break;
            case "openSpectrumTuning":
                if (System.Windows.Application.Current is App app)
                {
                    app.OpenSpectrumTuningWindow();
                }
                break;
            case "confirmSpectrumAudioAccess":
                await ConfirmSpectrumAudioAccessAsync(message.Value);
                break;
            case "revokeSpectrumAudioAccess":
                await RevokeSpectrumAudioAccessAsync();
                break;
            case "retrySpectrumCapture":
                if (System.Windows.Application.Current is App retryApp)
                {
                    retryApp.RetrySpectrumCapture();
                    await PushSpectrumRetryingStateAsync();
                }
                break;
            case "disableSpectrum":
                await DisableSpectrumAsync();
                break;
            case "runLyricDiagnostics":
                await RunLyricDiagnosticsAsync(message.Value);
                break;
            case "lyricDiagnosticsPageActivated":
                _isLyricDiagnosticsPageActive = true;
                await PushCurrentLyricDiagnosticsTrackToWebAsync(force: true);
                break;
            case "applyLyricDiagnosticCandidate":
                await ApplyLyricDiagnosticCandidateAsync(message.Value);
                break;
            case "trackOffsetsPageActivated":
                _isTrackOffsetsPageActive = true;
                await PushCurrentTrackOffsetDataToWebAsync(force: true);
                break;
            case "queryTrackOffsets":
                _trackOffsetQuery = DeserializeTrackOffsetQuery(message.Value) ?? new TrackOffsetQueryPayload();
                await PushTrackOffsetEntriesToWebAsync(_trackOffsetQuery);
                break;
            case "settingsPageChanged":
                await HandleSettingsPageChangedAsync(message.Value);
                break;
            case "setCurrentTrackOffset":
                await SetCurrentTrackOffsetAsync(message.Value);
                break;
            case "setStoredTrackOffset":
                await SetStoredTrackOffsetAsync(message.Value);
                break;
            case "deleteTrackOffset":
                await DeleteTrackOffsetAsync(message.Value);
                break;
            case "clearTrackOffsets":
                await ClearTrackOffsetsAsync();
                break;
            case "pickColor":
                await PickForegroundColorAsync();
                break;
            case "pickLocalFolder":
                await PickLocalFolderAsync();
                break;
            case "showLyricsWindow":
                if (System.Windows.Application.Current is App lyricsApp)
                {
                    lyricsApp.ShowLyricsWindow();
                }
                break;
            case "downloadUpdate":
                if (UpdateService is { } downloader && (SettingsWebMessageRouter.IsEmptyCommand(message) ||
                    (UpdateChecker.Current is { } downloadResult &&
                     SettingsWebMessageRouter.IsUpdateNoticeCommandFor(message, downloadResult))))
                {
                    if (await downloader.DownloadAsync() && System.Windows.Application.Current is App autoUpdateApp)
                        await downloader.ApplyAsync(autoUpdateApp.ExitForUpdateAsync);
                }
                break;
            case "dismissUpdateNotice":
            case "ignoreUpdateVersion":
                if (System.Windows.Application.Current is App noticeApp && UpdateChecker.Current is { } noticeResult &&
                    SettingsWebMessageRouter.IsUpdateNoticeCommandFor(message, noticeResult))
                {
                    var saved = noticeApp.SetUpdateNoticePreference(noticeResult, message.Type == "ignoreUpdateVersion");
                    await PushCheckedUpdateAsync(noticeResult, saved ? null : Text.T("Update_IgnoreSaveFailed"));
                }
                break;
            case "cancelUpdateDownload":
                if (SettingsWebMessageRouter.IsEmptyCommand(message)) UpdateService?.Cancel();
                break;
            case "applyUpdate":
                if (SettingsWebMessageRouter.IsEmptyCommand(message) && UpdateService is { } updater && System.Windows.Application.Current is App updateApp)
                    await updater.ApplyAsync(updateApp.ExitForUpdateAsync);
                break;
            case "checkForUpdates":
                await CheckForUpdatesAsync();
                break;
            case "openExternalLink":
                OpenExternalLink(message.Value.HasValue
                    ? ReadString(message.Value.Value, UpdateChecker.RepositoryUrl)
                    : UpdateChecker.RepositoryUrl);
                break;
            case "windowDrag":
                NativeWindowInteraction.BeginDrag(this);
                break;
            case "windowResizeStart":
                NativeWindowInteraction.BeginResize(this, message.Value.HasValue
                    ? ReadString(message.Value.Value, string.Empty)
                    : string.Empty);
                break;
            case "windowMinimize":
                WindowState = WindowState.Minimized;
                break;
            case "windowMaximize":
                ToggleMaximizeRestore();
                break;
            case "windowClose":
                Close();
                break;
        }
    }

    private async Task PushSettingsToWebAsync()
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var payload = CreateSettingsPayload();
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "settingsState", new
            {
                settings = payload,
                playerExtensionProfiles = _playerExtensions.Profiles,
                fonts = FontCatalogService.GetOptions(),
                uiLanguages = CreateUiLanguageOptions()
            }));
    }

    private async Task DiscoverPlayerSessionsAsync()
    {
        var cancellationToken = (_playerSessionDiscoveryCancellation ??= new CancellationTokenSource()).Token;
        try
        {
            var sessions = await PlayerMediaSessionDiscovery.DiscoverAsync(
                cancellationToken);
            _discoveredPlayerSessions = sessions.ToDictionary(
                session => session.SourceAppUserModelId,
                StringComparer.OrdinalIgnoreCase);
            if (_isWebReady && SettingsWebView.CoreWebView2 is not null)
            {
                await SettingsWebView.ExecuteScriptAsync(WebViewMessageScriptFactory.Dispatch(
                    "settingsApp", "playerSessions", new { status = "ready", sessions }));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Log.Diagnostic("SMTC", $"PlayerSessionDiscoveryFailed Exception='{exception.GetType().Name}'");
            if (_isWebReady && SettingsWebView.CoreWebView2 is not null)
            {
                await SettingsWebView.ExecuteScriptAsync(WebViewMessageScriptFactory.Dispatch(
                    "settingsApp", "playerSessions", new { status = "error", sessions = Array.Empty<AvailablePlayerSession>() }));
            }
        }
    }

    private async Task PushLyricsLayoutPreviewAsync(bool includeInputBounds = true)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch(
                "settingsApp",
                "lyricsLayoutPreview",
                CreateLyricsLayoutPreview(includeInputBounds)));
    }

    private async Task RunLyricDiagnosticsAsync(JsonElement? value = null)
    {
        if (!SettingsWebMessageRouter.TryParseLyricDiagnosticRunRequest(value, out var customQuery))
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(
            ref _lyricDiagnosticsCancellation,
            cancellation);
        previousCancellation?.Cancel();
        previousCancellation?.Dispose();
        var previousApplyCancellation = Interlocked.Exchange(
            ref _lyricDiagnosticsApplyCancellation,
            null);
        previousApplyCancellation?.Cancel();
        previousApplyCancellation?.Dispose();
        var previousRunner = Interlocked.Exchange(ref _lyricDiagnosticRunner, null);
        previousRunner?.Dispose();
        LyricDiagnosticRunner? runner = null;

        try
        {
            var context = await _getCurrentTrackLyricsContext();
            cancellation.Token.ThrowIfCancellationRequested();
            if (context is null ||
                string.IsNullOrWhiteSpace(context.Track.Title) ||
                string.Equals(context.Track.Title, "Unknown Title", StringComparison.OrdinalIgnoreCase))
            {
                await PushLyricDiagnosticsStateAsync(new
                {
                    status = "empty",
                    message = Text.T("UI_NoCurrentTrackAvailableStartPlaybackFirst")
                });
                return;
            }

            var track = context.Track;
            await PushLyricDiagnosticsStateAsync(new
            {
                status = "running",
                track = CreateLyricDiagnosticTrackPayload(track),
                queryTrack = customQuery is null
                    ? null
                    : new
                    {
                        title = customQuery.Title,
                        artist = customQuery.Artist ?? string.Empty,
                        album = customQuery.Album ?? string.Empty
                    },
                usedCustomQuery = customQuery is not null
            });
            runner = _createLyricDiagnosticRunner();
            Interlocked.Exchange(ref _lyricDiagnosticRunner, runner)?.Dispose();
            var report = await runner.RunAsync(track, customQuery, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            await PushLyricDiagnosticsStateAsync(new
            {
                status = "success",
                report
            });
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (runner is not null &&
                !ReferenceEquals(Volatile.Read(ref _lyricDiagnosticRunner), runner))
            {
                return;
            }

            Log.Warn($"Lyric diagnostics failed: {exception.Message}");
            await PushLyricDiagnosticsStateAsync(new
            {
                status = "error",
                message = Text.T("UI_LyricMatchingFailedPleaseRetryLater")
            });
        }
        finally
        {
            if (runner is not null &&
                ReferenceEquals(Volatile.Read(ref _lyricDiagnosticRunner), runner) &&
                cancellation.IsCancellationRequested)
            {
                Interlocked.CompareExchange(ref _lyricDiagnosticRunner, null, runner);
                runner.Dispose();
            }

            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _lyricDiagnosticsCancellation, null, cancellation),
                    cancellation))
            {
                cancellation.Dispose();
            }
        }
    }

    private async Task ApplyLyricDiagnosticCandidateAsync(JsonElement? value)
    {
        if (!SettingsWebMessageRouter.TryParseLyricDiagnosticCandidateApplyRequest(
                value,
                out var request))
        {
            return;
        }

        var providerId = request.ProviderId;
        var candidateId = request.CandidateId;
        var mode = request.Mode;

        var runner = Volatile.Read(ref _lyricDiagnosticRunner);
        if (runner is null)
        {
            await PushLyricDiagnosticsApplyStateAsync(
                "error",
                providerId,
                candidateId,
                mode,
                Text.T("UI_ThisCandidateHasExpiredSearchAgain"));
            return;
        }

        var cancellation = new CancellationTokenSource();
        var previousCancellation = Interlocked.Exchange(
            ref _lyricDiagnosticsApplyCancellation,
            cancellation);
        previousCancellation?.Cancel();
        previousCancellation?.Dispose();

        try
        {
            await PushLyricDiagnosticsApplyStateAsync(
                "running",
                providerId,
                candidateId,
                mode,
                mode == LyricDiagnosticApplyMode.Remember
                    ? Text.T("UI_FetchingApplyingAndCachingLyrics")
                    : Text.T("UI_FetchingAndApplyingLyrics"));
            var context = await _getCurrentTrackLyricsContext();
            cancellation.Token.ThrowIfCancellationRequested();
            if (context is null ||
                string.IsNullOrWhiteSpace(context.Track.Title) ||
                string.Equals(context.Track.Title, "Unknown Title", StringComparison.OrdinalIgnoreCase))
            {
                await PushLyricDiagnosticsApplyStateAsync(
                    "error",
                    providerId,
                    candidateId,
                    mode,
                    Text.T("UI_NoCurrentTrackToApplyLyricsToSearchAgain"));
                return;
            }

            var resolved = await runner.ResolveCandidateAsync(
                context.Track,
                providerId,
                candidateId,
                cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Volatile.Read(ref _lyricDiagnosticRunner), runner))
            {
                return;
            }

            if (resolved is null)
            {
                // A click can reach the host before the next playback snapshot reaches the page.
                var switched = !runner.MatchesOriginalTrack(context.Track);
                await PushLyricDiagnosticsApplyStateAsync(
                    "error",
                    providerId,
                    candidateId,
                    mode,
                    Text.T(switched
                        ? "UI_TheCurrentTrackHasChangedSearchAgain"
                        : "UI_CandidateLyricsFailedContentValidationSearchAgainOrChoose"));
                if (switched) await PushCurrentLyricDiagnosticsTrackToWebAsync();
                return;
            }

            var applied = await _tryApplyResolvedLyrics(
                context.Track,
                resolved,
                cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!applied)
            {
                await PushLyricDiagnosticsApplyStateAsync(
                    "error",
                    providerId,
                    candidateId,
                    mode,
                    Text.T("UI_TheCurrentTrackHasChangedSearchAgain"));
                return;
            }

            if (mode == LyricDiagnosticApplyMode.Remember)
            {
                var remembered = await _rememberResolvedLyrics(
                    context.Track,
                    resolved,
                    cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                await PushLyricDiagnosticsApplyStateAsync(
                    remembered.IsSaved ? "success" : "error",
                    providerId,
                    candidateId,
                    mode,
                    remembered.IsSaved
                        ? Text.T("UI_AppliedAndCachedTracksWithTheSameTitleAnd")
                        : Text.Format("Lyrics_CacheSaveFailed", remembered.FailureReason ?? Text.T("UI_PleaseCheckTheLogs")));
                return;
            }

            await PushLyricDiagnosticsApplyStateAsync(
                "success",
                providerId,
                candidateId,
                mode,
                Text.T("UI_CurrentLyricsApplied"));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(Volatile.Read(ref _lyricDiagnosticRunner), runner) &&
                ReferenceEquals(Volatile.Read(ref _lyricDiagnosticsApplyCancellation), cancellation))
            {
                Log.Warn($"Applying lyric diagnostic candidate failed: {exception.Message}");
                await PushLyricDiagnosticsApplyStateAsync(
                    "error",
                    providerId,
                    candidateId,
                    mode,
                    Text.T("UI_CannotApplyLyricsSearchAgainOrChooseAnotherCandidate"));
            }
        }
        finally
        {
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _lyricDiagnosticsApplyCancellation, null, cancellation),
                    cancellation))
            {
                cancellation.Dispose();
            }
        }
    }

    private Task PushLyricDiagnosticsApplyStateAsync(
        string status,
        string providerId,
        string candidateId,
        LyricDiagnosticApplyMode mode,
        string message)
    {
        return PushLyricDiagnosticsStateAsync(new
        {
            status = "success",
            apply = new
            {
                status,
                providerId,
                candidateId,
                mode = mode == LyricDiagnosticApplyMode.Remember ? "remember" : "current",
                message
            }
        });
    }

    private async Task PushLyricDiagnosticsStateAsync(object payload)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "lyricDiagnosticsState", payload));
    }

    public async Task ApplyExternalSettingsAsync(AppSettings settings)
    {
        CopySettings(settings, _settings);
        await PushSettingsToWebAsync();
    }

    public async Task RequestSpectrumDisplayModeAsync(SpectrumDisplayMode mode)
    {
        if (mode == SpectrumDisplayMode.Disabled)
        {
            return;
        }

        _pendingSpectrumDisplayMode = mode;
        await PushPendingSpectrumDisplayModeAsync();
    }

    public async Task NavigateToPageAsync(string pageId, bool focusCurrentTrack = false, string? playerSourceId = null, string? updateVersion = null,
        bool managePlugins = false)
    {
        _managePlugins = managePlugins;
        _pendingPage = pageId;
        _pendingUpdateVersion = pageId == "about" ? updateVersion : null;
        _pendingFocusCurrentTrack = focusCurrentTrack;
        _pendingPlayerSourceId = pageId == "sources" ? playerSourceId : null;
        await PushPendingNavigationAsync();
    }

    private void TrackOffsetRefreshTimer_Tick(object? sender, EventArgs e)
    {
        TaskObserver.Observe(RefreshRuntimeStateAsync(), "settings runtime state refresh");
    }

    private async Task RefreshRuntimeStateAsync()
    {
        if (_isRuntimeStateRefreshRunning)
        {
            return;
        }

        _isRuntimeStateRefreshRunning = true;
        try
        {
            await PushSpectrumCaptureStateAsync();
            await RefreshCurrentTrackOffsetAsync();
            await RefreshCurrentLyricDiagnosticsTrackAsync();
        }
        finally
        {
            _isRuntimeStateRefreshRunning = false;
        }
    }

    private async Task RefreshCurrentLyricDiagnosticsTrackAsync()
    {
        if (!_isLyricDiagnosticsPageActive || _isLyricDiagnosticsTrackRefreshRunning)
        {
            return;
        }

        _isLyricDiagnosticsTrackRefreshRunning = true;
        try
        {
            await PushCurrentLyricDiagnosticsTrackToWebAsync();
        }
        finally
        {
            _isLyricDiagnosticsTrackRefreshRunning = false;
        }
    }

    private async Task PushCurrentLyricDiagnosticsTrackToWebAsync(bool force = false)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var context = await _getCurrentTrackLyricsContext();
        object? current = null;
        if (context is not null &&
            !string.IsNullOrWhiteSpace(context.Track.Title) &&
            !string.Equals(context.Track.Title, "Unknown Title", StringComparison.OrdinalIgnoreCase))
        {
            current = CreateLyricDiagnosticTrackPayload(context.Track);
        }

        var json = JsonSerializer.Serialize(current, SettingsWebJson.Options);
        if (!force && string.Equals(json, _lastLyricDiagnosticsTrackPayloadJson, StringComparison.Ordinal))
        {
            return;
        }

        _lastLyricDiagnosticsTrackPayloadJson = json;
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "lyricDiagnosticsCurrentTrack", current));
    }

    private static object CreateLyricDiagnosticTrackPayload(TrackInfo track) => new
    {
        track.Title,
        track.Artist,
        track.Album,
        track.SourceApp,
        durationSeconds = track.Duration.TotalSeconds,
        track.SongId
    };

    private async Task RefreshCurrentTrackOffsetAsync()
    {
        if (!_isTrackOffsetsPageActive || _isTrackOffsetRefreshRunning)
        {
            return;
        }

        _isTrackOffsetRefreshRunning = true;
        try
        {
            await PushCurrentTrackOffsetDataToWebAsync();
        }
        finally
        {
            _isTrackOffsetRefreshRunning = false;
        }
    }

    private async Task PushCurrentTrackOffsetDataToWebAsync(bool force = false)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var context = await _getCurrentTrackLyricsContext();
        CurrentTrackOffsetPayload? current = null;
        if (context is not null)
        {
            var playerOffset = _settings.GetPlayerLyricOffsetMilliseconds(context.Track.SourceApp);
            var lyricSourceReady = !string.IsNullOrWhiteSpace(context.LyricSource);
            var trackOffset = lyricSourceReady
                ? _trackLyricOffsetStore.GetOffsetMilliseconds(context.Track, context.LyricSource)
                : 0;
            current = new CurrentTrackOffsetPayload
            {
                Title = context.Track.Title,
                Artist = context.Track.Artist,
                SourceApp = context.Track.SourceApp,
                LyricSource = context.LyricSource,
                DurationSeconds = Math.Max(0, (int)Math.Round(context.Track.Duration.TotalSeconds)),
                LyricSourceReady = lyricSourceReady,
                PlayerOffsetMilliseconds = playerOffset,
                TrackOffsetMilliseconds = trackOffset,
                EffectiveOffsetMilliseconds = playerOffset + trackOffset
            };
        }

        var json = JsonSerializer.Serialize(current, SettingsWebJson.Options);
        if (!force && string.Equals(json, _lastCurrentTrackOffsetPayloadJson, StringComparison.Ordinal))
        {
            return;
        }

        _lastCurrentTrackOffsetPayloadJson = json;
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "currentTrackOffset", current));
    }

    private async Task PushTrackOffsetEntriesToWebAsync(TrackOffsetQueryPayload query)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var page = await _trackLyricOffsetStore.QueryEntriesAsync(
            query.Page,
            query.PageSize,
            query.Search,
            string.Equals(query.LyricSource, "All", StringComparison.OrdinalIgnoreCase)
                ? null
                : query.LyricSource,
            ParseTrackOffsetSort(query.Sort));
        var payload = new TrackOffsetEntriesPagePayload
        {
            RequestId = query.RequestId,
            Page = page.Page,
            PageSize = page.PageSize,
            PageCount = page.PageCount,
            TotalCount = page.TotalCount,
            UnfilteredCount = page.UnfilteredCount,
            LyricSources = page.LyricSources.ToList(),
            Entries = page.Entries.Select(entry => new TrackOffsetEntryPayload
            {
                Key = entry.Key,
                Title = entry.DisplayTitle,
                Artist = entry.DisplayArtist,
                SourceApp = entry.SourceApp,
                LyricSource = entry.LyricSource,
                DurationSeconds = entry.Key.DurationBucketSeconds,
                OffsetMilliseconds = entry.OffsetMilliseconds,
                UpdatedAtUtc = entry.UpdatedAtUtc
            })
            .ToList()
        };
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "trackOffsetEntries", payload));
    }

    private async Task SetCurrentTrackOffsetAsync(JsonElement? value)
    {
        var context = await _getCurrentTrackLyricsContext();
        if (context is null || string.IsNullOrWhiteSpace(context.LyricSource))
        {
            await PushTrackOffsetSaveStatusAsync(false, Text.T("UI_ALyricSourceHasNotBeenSelectedTrackOffsets"));
            return;
        }

        var offset = ReadOffsetMilliseconds(value, 0);
        var result = await _trackLyricOffsetStore.SetOffsetAsync(
            context.Track,
            context.LyricSource,
            offset);
        await CompleteTrackOffsetMutationAsync(result);
    }

    private async Task SetStoredTrackOffsetAsync(JsonElement? value)
    {
        var mutation = DeserializeTrackOffsetMutation(value);
        if (mutation?.Key is null)
        {
            await PushTrackOffsetSaveStatusAsync(false, Text.T("UI_InvalidOffsetRecord"));
            return;
        }

        var result = await _trackLyricOffsetStore.SetOffsetAsync(
            mutation.Key.Value,
            mutation.OffsetMilliseconds);
        await CompleteTrackOffsetMutationAsync(result);
    }

    private async Task DeleteTrackOffsetAsync(JsonElement? value)
    {
        var key = DeserializeTrackOffsetKey(value);
        if (key is null)
        {
            await PushTrackOffsetSaveStatusAsync(false, Text.T("UI_InvalidOffsetRecord"));
            return;
        }

        var result = await _trackLyricOffsetStore.DeleteAsync(key.Value);
        await CompleteTrackOffsetMutationAsync(result);
    }

    private async Task ClearTrackOffsetsAsync()
    {
        var result = await _trackLyricOffsetStore.ClearAsync();
        await CompleteTrackOffsetMutationAsync(result);
    }

    private async Task CompleteTrackOffsetMutationAsync(TrackLyricOffsetSaveResult result)
    {
        _lastCurrentTrackOffsetPayloadJson = string.Empty;
        await PushCurrentTrackOffsetDataToWebAsync(force: true);
        await PushTrackOffsetEntriesToWebAsync(_trackOffsetQuery);
        await PushTrackOffsetSaveStatusAsync(
            result.IsSaved,
            result.IsSaved ? Text.T("UI_TrackOffsetSaved") : Text.T("UI_CannotSaveTrackOffsetPleaseRetryLater"));
    }

    private async Task PushTrackOffsetSaveStatusAsync(bool isSaved, string message)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var payload = new
        {
            state = isSaved ? "saved" : "error",
            message
        };
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "trackOffsetSaveStatus", payload));
    }

    private async Task PushPendingNavigationAsync()
    {
        if (!_isNavigationReady || !_isWebReady || SettingsWebView.CoreWebView2 is null || string.IsNullOrWhiteSpace(_pendingPage))
        {
            return;
        }

        var page = _pendingPage;
        var focusCurrentTrack = _pendingFocusCurrentTrack;
        var playerSourceId = _pendingPlayerSourceId;
        _pendingPage = null;
        _pendingFocusCurrentTrack = false;
        _pendingPlayerSourceId = null;
        var payload = _managePlugins ? new { page, managePlugins = true } :
            CreateNavigationPayload(page, focusCurrentTrack, playerSourceId, _pendingUpdateVersion, UpdateChecker.Current);
        _managePlugins = false;
        _pendingUpdateVersion = null;
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "navigate", payload));
    }

    internal static object CreateNavigationPayload(string page, bool focusCurrentTrack, string? playerSourceId,
        string? updateVersion, UpdateCheckResult? current)
    {
        // A tray notification can outlive the release it announced.
        if (page == "about" && current is not null && current.MatchesAvailableVersion(updateVersion))
            return new { page, focusCurrentTrack, updateVersion = current.Version };
        return playerSourceId is null ? new { page, focusCurrentTrack } : new { page, focusCurrentTrack, playerSourceId };
    }

    private async Task HandleSettingsPageChangedAsync(JsonElement? value)
    {
        var page = value is { ValueKind: JsonValueKind.String } ? value.Value.GetString() : null;
        if (!string.IsNullOrWhiteSpace(page))
        {
            _currentPage = page;
        }

        _isTrackOffsetsPageActive = page == "trackOffsets";
        _isLyricDiagnosticsPageActive = page == "lyricDiagnostics";
        if (_isLyricDiagnosticsPageActive)
        {
            await PushCurrentLyricDiagnosticsTrackToWebAsync(force: true);
        }
        if (page == "gettingStarted" && !_settings.HasSeenGettingStarted)
        {
            _settings.HasSeenGettingStarted = true;
            _hasPendingPreviewChanges = !await SaveSettingsAndNotifyWebAsync();
        }
    }

    private async Task PushPendingSpectrumDisplayModeAsync()
    {
        if (!_isWebReady ||
            SettingsWebView.CoreWebView2 is null ||
            _pendingSpectrumDisplayMode is not { } mode)
        {
            return;
        }

        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "requestSpectrumDisplayMode", new
            {
                mode = mode.ToString()
            }));
        _pendingSpectrumDisplayMode = null;
    }

    private async Task PushSpectrumCaptureStateAsync(bool force = false)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var diagnostics = SpectrumDiagnosticsState.Current;
        var state = !_settings.SpectrumAudioAccessGranted
            ? "notGranted"
            : _settings.SpectrumDisplayMode == SpectrumDisplayMode.Disabled
                ? "disabled"
                : !string.IsNullOrWhiteSpace(diagnostics.LastError)
                    ? "blocked"
                    : diagnostics.IsCaptureAvailable
                        ? "capturing"
                        : "waiting";
        var message = state switch
        {
            "notGranted" => Text.T("UI_SystemAudioCaptureHasNotBeenAllowed"),
            "disabled" => Text.T("UI_SpectrumIsOffSystemAudioIsNotBeingCaptured"),
            "blocked" => Text.T("UI_SystemAudioCaptureIsBlockedByWindowsOrSecurity"),
            "capturing" => Text.T("UI_CapturingSystemAudioAndGeneratingTheSpectrum"),
            _ => Text.T("UI_AllowedSystemAudioIsCapturedOnlyWhileTheSpectrum")
        };
        var payload = new { state, message };
        var json = JsonSerializer.Serialize(payload, SettingsWebJson.Options);
        if (!force && string.Equals(json, _lastSpectrumCaptureStateJson, StringComparison.Ordinal))
        {
            return;
        }

        _lastSpectrumCaptureStateJson = json;
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "spectrumCaptureState", payload));
    }

    private async Task PushSpectrumRetryingStateAsync()
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var payload = new
        {
            state = "waiting",
            message = Text.T("UI_ReconnectingSystemAudio")
        };
        _lastSpectrumCaptureStateJson = JsonSerializer.Serialize(payload, SettingsWebJson.Options);
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "spectrumCaptureState", payload));
    }

    private async Task ConfirmSpectrumAudioAccessAsync(JsonElement? value)
    {
        LyricsFallbackSettings? fallback = null;
        var modeValue = value;
        if (value is { ValueKind: JsonValueKind.Object } payload)
        {
            if (!payload.TryGetProperty("lyricsFallback", out var rules) ||
                !LyricsFallbackSettings.TryRead(rules, out fallback) ||
                !payload.TryGetProperty("spectrumDisplayMode", out var requestedMode)) return;
            modeValue = requestedMode;
        }
        if (modeValue is null ||
            !Enum.TryParse<SpectrumDisplayMode>(ReadString(modeValue.Value, string.Empty), true, out var mode) ||
            !Enum.IsDefined(mode) ||
            (mode == SpectrumDisplayMode.Custom && fallback is null) ||
            mode == SpectrumDisplayMode.Disabled)
        {
            return;
        }

        _settings.SpectrumAudioAccessGranted = true;
        if (fallback is not null)
        {
            _settings.LyricsFallback = fallback;
            _settings.SyncFallbackSpectrumMode();
        }
        else _settings.SetLegacySpectrumMode(mode);
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
        await PushSpectrumCaptureStateAsync(force: true);
    }

    private async Task ResetDefaultsAsync()
    {
        var defaultSettings = new AppSettings
        {
            // Reset preferences without revoking the user's explicit audio-capture consent.
            SpectrumAudioAccessGranted = _settings.SpectrumAudioAccessGranted
        };
        App.ApplyStartupForegroundColor(defaultSettings);
        CopySettings(defaultSettings, _settings);
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
        await PushSpectrumCaptureStateAsync(force: true);
    }

    private async Task RevokeSpectrumAudioAccessAsync()
    {
        _settings.SpectrumAudioAccessGranted = false;
        _settings.SetLegacySpectrumMode(SpectrumDisplayMode.Disabled);
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
        await PushSpectrumCaptureStateAsync(force: true);
    }

    private async Task DisableSpectrumAsync()
    {
        _settings.SetLegacySpectrumMode(SpectrumDisplayMode.Disabled);
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
        await PushSpectrumCaptureStateAsync(force: true);
    }

    private static int ReadOffsetMilliseconds(JsonElement? value, int fallback)
    {
        if (value is null)
        {
            return fallback;
        }

        return (int)Math.Round(Math.Clamp(
            ReadDouble(value.Value, fallback),
            TrackLyricOffsetStore.MinimumOffsetMilliseconds,
            TrackLyricOffsetStore.MaximumOffsetMilliseconds));
    }

    private static TrackOffsetMutationPayload? DeserializeTrackOffsetMutation(JsonElement? value)
    {
        return value is null
            ? null
            : JsonSerializer.Deserialize<TrackOffsetMutationPayload>(value.Value.GetRawText(), SettingsWebJson.Options);
    }

    private static TrackOffsetQueryPayload? DeserializeTrackOffsetQuery(JsonElement? value)
    {
        return value is null
            ? null
            : JsonSerializer.Deserialize<TrackOffsetQueryPayload>(value.Value.GetRawText(), SettingsWebJson.Options);
    }

    private static TrackLyricOffsetSort ParseTrackOffsetSort(string? value)
    {
        return value switch
        {
            "title" => TrackLyricOffsetSort.Title,
            "offset" => TrackLyricOffsetSort.OffsetMagnitude,
            _ => TrackLyricOffsetSort.Updated
        };
    }

    private static TrackLyricOffsetRecordKey? DeserializeTrackOffsetKey(JsonElement? value)
    {
        return value is null
            ? null
            : JsonSerializer.Deserialize<TrackLyricOffsetRecordKey>(value.Value.GetRawText(), SettingsWebJson.Options);
    }

    private string CreateInitialPageScript(string? page) =>
        $"window.taskbarLyricsInitialPage = {JsonSerializer.Serialize(page ?? string.Empty)};\n" +
        $"window.taskbarLyricsInitialUiLanguages = {JsonSerializer.Serialize(CreateUiLanguageOptions(), SettingsWebJson.Options)};\n" +
        $"window.taskbarLyricsInitialUiLanguage = {JsonSerializer.Serialize(_settings.UiLanguage ?? string.Empty)};";

    private static List<WebLanguageOption> CreateUiLanguageOptions()
    {
        var options = new List<WebLanguageOption>
        {
            new() { Value = string.Empty, Name = Text.T("UI_AutoDetect") }
        };
        options.AddRange(Text.Languages.Select(language => new WebLanguageOption
        {
            Value = language.Id,
            Name = language.Name
        }));
        return options;
    }

    private WebSettingsPayload CreateSettingsPayload()
    {
        _settings.NormalizePlayerSources();
        _settings.NormalizeLyricsTextAlignment();
        _settings.NormalizeCoverPosition();
        _settings.NormalizeWindowLayout();
        _settings.NormalizeLyricMatchScoreThreshold();
        var mediaHotkeys = _settings.GlobalMediaHotkeys ??= new GlobalMediaHotkeySettings();
        var availableDisplays = DisplayMonitorService.GetDisplays();
        var targetDisplays = LyricsDisplayTargetSelector.Select(
            availableDisplays,
            _settings.LyricsDisplayMode,
            _settings.SelectedDisplayIds);
        var taskbarConstraints = TaskbarEmbeddingLayoutPolicy.FromDisplays(targetDisplays);
        var previewDisplay = targetDisplays.FirstOrDefault(display => display.IsPrimary) ?? (targetDisplays.Count > 0 ? targetDisplays[0] : null);
        var previewDpi = previewDisplay?.PixelsPerDip ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        var fontFamily = FontCatalogService.ResolveInstalledFamily(AppSettings.NormalizeFontFamily(_settings.GetFontFamily())) ?? AppSettings.BundledFontFamily;
        var fontWeight = NormalizeFontWeight(_settings.GetFontWeight());
        var layoutMetrics = CreateEmbeddedLayoutPreviewMetrics(_settings, previewDpi,
            previewDisplay is null ? null : TaskbarPlacementService.GetTaskbarBounds(previewDisplay, previewDpi));
        var inputBounds = TaskbarEmbeddingLayoutPolicy.GetInputBounds(
            _settings,
            taskbarConstraints,
            SystemParameters.WorkArea.Width);
        var (xAnchor, yAnchor) = (_settings.TaskbarXAnchorPercent, _settings.TaskbarYAnchorPercent);
        if ((!xAnchor.HasValue || !yAnchor.HasValue) && previewDisplay is not null)
        {
            var taskbar = EmbeddedTaskbarAnchor.GetEmbeddingBounds(previewDisplay) ??
                TaskbarPlacementService.GetTaskbarBounds(previewDisplay, previewDpi);
            var anchor = EmbeddedTaskbarPosition.GetAnchorPercents(_settings, taskbar, previewDpi);
            (xAnchor, yAnchor) = (anchor.X, anchor.Y);
        }
        var payload = new WebSettingsPayload
        {
            SourceRecognitionOrder = NormalizeSourceOrder(_settings.SourceRecognitionOrder),
            CustomPlayerSources = _settings.CustomPlayerSources.ToList(),
            EnableNetease = _settings.EnableNetease,
            EnableQQMusic = _settings.EnableQQMusic,
            EnableKugou = _settings.EnableKugou,
            EnableSpotify = _settings.EnableSpotify,
            EnableAppleMusic = _settings.EnableAppleMusic,
            EnableSodaMusic = _settings.EnableSodaMusic,
            EnableFoobar2000 = _settings.EnableFoobar2000,
            EnableBrowser = _settings.EnableBrowser,
            PlayerLyricOffsets = _settings.PlayerSources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.LyricOffsetMilliseconds,
                StringComparer.OrdinalIgnoreCase),
            PlayerLyricProviders = _settings.PlayerSources.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.LyricProviders,
                StringComparer.OrdinalIgnoreCase),
            PlayerSkipLyricSearch = _settings.PlayerSources.Where(pair => AppSettings.SupportsOfficialLyricLookup(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value.SkipLyricSearch, StringComparer.OrdinalIgnoreCase),
            DefaultPlayerLyricOffsets = _settings.PlayerSources.Keys.ToDictionary(
                source => source,
                AppSettings.GetDefaultPlayerLyricOffsetMilliseconds,
                StringComparer.OrdinalIgnoreCase),
            EnableLocalLyrics = _settings.EnableLocalLyrics,
            LocalMusicFolders = NormalizeLocalMusicFolders(_settings.LocalMusicFolders),
            EnableGlobalMediaHotkeys = mediaHotkeys.Enabled,
            HotkeyTogglePlayPause = mediaHotkeys.TogglePlayPause,
            HotkeyPreviousTrack = mediaHotkeys.PreviousTrack,
            HotkeyNextTrack = mediaHotkeys.NextTrack,
            HotkeySeekBackward = mediaHotkeys.SeekBackward,
            HotkeySeekForward = mediaHotkeys.SeekForward,
            HotkeyToggleLyricsVisibility = mediaHotkeys.ToggleLyricsVisibility,
            HotkeyToggleTranslation = mediaHotkeys.ToggleTranslation,
            HotkeyToggleWordScanning = mediaHotkeys.ToggleWordScanning,
            HotkeyToggleDisplayMode = mediaHotkeys.ToggleDisplayMode,
            MediaHotkeyStatuses = (System.Windows.Application.Current as App)?.GetMediaHotkeyStatuses()
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
                ?? new Dictionary<string, string>(StringComparer.Ordinal),
            MediaHotkeys = MediaHotkeyCatalog.Definitions.Select(definition => new WebMediaHotkeyDefinition
            {
                Action = definition.Action.ToString(),
                SettingKey = definition.SettingKey,
                StatusKey = definition.StatusKey,
                DisplayName = definition.DisplayName,
                EnabledSettingKey = definition.EnabledSettingKey,
                IsEnabled = mediaHotkeys.IsActionEnabled(definition.Action)
            })
            .ToList(),
            ShowLyricsOnStartup = _settings.ShowLyricsOnStartup,
            AutoHideWhenNoPlayback = _settings.AutoHideWhenNoPlayback,
            StartWithWindows = _settings.StartWithWindows,
            ShowLyricTranslation = _settings.ShowLyricTranslation,
            ShowLyricSearchStatus = _settings.ShowLyricSearchStatus,
            LyricMatchScoreThreshold = _settings.GetLyricMatchScoreThreshold(),
            LyricMatchPreferredScoreThreshold = _settings.GetLyricMatchPreferredScoreThreshold(),
            LyricsFallback = _settings.GetLyricsFallback(),
            EnableWordScanning = _settings.EnableWordScanning,
            LyricRollEasing = _settings.LyricRollEasing.Normalized(),
            LyricRollDurationMs = AppSettings.ClampLyricRollDurationMs(_settings.LyricRollDurationMs),
            SingleLineRollEasing = _settings.SingleLineRollEasing.Normalized(),
            SingleLineRollDurationMs = AppSettings.ClampLyricRollDurationMs(_settings.SingleLineRollDurationMs),
            TranslationRollEasing = _settings.TranslationRollEasing.Normalized(),
            TranslationRollDurationMs = AppSettings.ClampLyricRollDurationMs(_settings.TranslationRollDurationMs),
            ToolWindowTheme = _settings.ToolWindowTheme,
            UiLanguage = _settings.UiLanguage,
            SpectrumDisplayMode = _settings.SpectrumDisplayMode.ToString(),
            SpectrumAudioAccessGranted = _settings.SpectrumAudioAccessGranted,
            FontSize = _settings.FontSize,
            ShowCover = _settings.ShowCover,
            SingleLineLyrics = _settings.SingleLineLyrics,
            EnableControlPanel = _settings.EnableControlPanel,
            ControlPanelTriggerMethod = _settings.ControlPanelTriggerMethod,
            ControlPanelTriggerCover = _settings.ControlPanelTriggerCover,
            ShowPlayerExtensions = _settings.GetShowPlayerExtensions(),
            NeteaseOpenPlayerEnabled = _settings.NeteaseOpenPlayerEnabled,
            NeteasePlaybackOrderEnabled = _settings.NeteasePlaybackOrderEnabled,
            NeteaseFavoriteShortcutEnabled = _settings.NeteaseFavoriteShortcutEnabled,
            NeteaseFavoriteShortcut = _settings.NeteaseFavoriteShortcut ?? NeteasePlayerExtension.DefaultFavoriteShortcut,
            NeteaseDefaultFavoriteShortcut = NeteasePlayerExtension.DefaultFavoriteShortcut,
            KugouFavoriteShortcut = _settings.KugouFavoriteShortcut ?? KugouPlayerExtensionAdapter.DefaultFavoriteShortcut,
            QqMusicFavoriteShortcut = _settings.QqMusicFavoriteShortcut ?? QqMusicPlayerExtensionAdapter.DefaultFavoriteShortcut,
            ControlPanelTriggerLyrics = _settings.ControlPanelTriggerLyrics,
            EnableFloatingControlPanel = _settings.EnableFloatingControlPanel,
            ShowFloatingPlayerExtensions = _settings.GetShowPlayerExtensions(),
            ShowFloatingBackground = _settings.ShowFloatingBackground,
            FloatingLyricsLayoutScalePercent = _settings.FloatingLyricsLayoutScalePercent,
            EmbeddedPanelBrightness = _settings.EmbeddedPanelBrightness,
            EmbeddedPanelTintOpacity = _settings.EmbeddedPanelTintOpacity,
            EmbeddedPanelBlurAmount = _settings.EmbeddedPanelBlurAmount,
            FloatingPanelBrightness = _settings.FloatingPanelBrightness,
            FloatingPanelTintOpacity = _settings.FloatingPanelTintOpacity,
            FloatingPanelBlurAmount = _settings.FloatingPanelBlurAmount,
            CoverSize = _settings.CoverSize,
            CoverGap = _settings.CoverGap,
            CoverCornerRadius = _settings.CoverCornerRadius,
            LyricsLayoutScalePercent = _settings.LyricsLayoutScalePercent,
            EffectiveFontSize = layoutMetrics.FontSize,
            EffectiveCoverSize = layoutMetrics.CoverSize,
            EffectiveCoverGap = layoutMetrics.CoverGap,
            EffectiveCoverCornerRadius = layoutMetrics.CoverCornerRadius,
            EffectiveWindowWidth = AppSettings.ClampEffectiveWindowWidth(
                _settings.GetWindowWidth(),
                _settings.UseFloatingWindow
                    ? SystemParameters.WorkArea.Width
                    : taskbarConstraints.MaxWidth),
            FontFamily = fontFamily,
            FloatingFontFamily = fontFamily,
            FontWeight = fontWeight,
            FloatingFontWeight = fontWeight,
            ForegroundColorMode = _settings.ForegroundColorMode,
            FloatingForegroundColorMode = _settings.FloatingForegroundColorMode,
            ForegroundColor = _settings.ForegroundColor,
            FloatingForegroundColor = _settings.FloatingForegroundColor,
            ShowBackground = _settings.ShowBackground,
            BackgroundOpacity = _settings.BackgroundOpacity,
            ShowBorder = _settings.ShowBorder,
            ShowTextShadow = _settings.ShowTextShadow,
            FloatingShowTextShadow = _settings.FloatingShowTextShadow,
            WindowWidth = _settings.WindowWidth,
            FloatingWindowWidth = _settings.FloatingWindowWidth,
            TaskbarAvoidanceEnabled = _settings.TaskbarAvoidanceEnabled,
            LyricsTextAlignment = _settings.LyricsTextAlignment,
            CoverPosition = _settings.CoverPosition,
            TaskbarXAnchorPercent = xAnchor ?? 0,
            TaskbarYAnchorPercent = yAnchor ?? 50,
            ForceAlwaysOnTop = _settings.ForceAlwaysOnTop,
            FloatingWindowLayer = _settings.FloatingWindowLayer,
            UseFloatingWindow = _settings.UseFloatingWindow,
            TaskbarEmbeddingAvailable = inputBounds.IsSupported,
            TaskbarMaxWidth = inputBounds.MaxTaskbarWidth,
            TaskbarMaxHeight = inputBounds.MaxTaskbarHeight,
            TaskbarMaxScalePercent = inputBounds.MaxScalePercent,
            TaskbarMaxFontSize = inputBounds.MaxFontSize,
            TaskbarMaxCoverSize = inputBounds.MaxCoverSize,
            TaskbarMaxCoverGap = inputBounds.MaxCoverGap,
            TaskbarMaxWindowWidth = inputBounds.MaxWindowWidth,
            TaskbarEmbeddingStatus = _taskbarEmbeddingStatus,
            LyricsDisplayMode = _settings.LyricsDisplayMode,
            SelectedDisplayIds = _settings.SelectedDisplayIds.ToList(),
            AvailableDisplays = availableDisplays
                .Select(display => new WebDisplayMonitor
                {
                    Id = display.Id,
                    Name = display.Name,
                    IsPrimary = display.IsPrimary,
                    Width = display.Width,
                    Height = display.Height
                })
                .ToList(),
            AppVersion = UpdateChecker.GetCurrentVersion(),
            RepositoryUrl = UpdateChecker.RepositoryUrl
        };
        _taskbarEmbeddingStatus = null;
        return payload;
    }

    private Dictionary<string, object> CreateLyricsLayoutPreview(bool includeInputBounds)
    {
        var availableDisplays = DisplayMonitorService.GetDisplays();
        var targetDisplays = LyricsDisplayTargetSelector.Select(
            availableDisplays,
            _settings.LyricsDisplayMode,
            _settings.SelectedDisplayIds);
        var taskbarConstraints = TaskbarEmbeddingLayoutPolicy.FromDisplays(targetDisplays);
        var previewDisplay = targetDisplays.FirstOrDefault(display => display.IsPrimary) ?? (targetDisplays.Count > 0 ? targetDisplays[0] : null);
        var previewDpi = previewDisplay?.PixelsPerDip ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        var metrics = CreateEmbeddedLayoutPreviewMetrics(_settings, previewDpi,
            previewDisplay is null ? null : TaskbarPlacementService.GetTaskbarBounds(previewDisplay, previewDpi));
        return CreateLyricsLayoutPreviewPayload(
            _settings,
            metrics,
            taskbarConstraints,
            SystemParameters.WorkArea.Width,
            includeInputBounds);
    }

    internal static Dictionary<string, object> CreateLyricsLayoutPreviewPayload(
        AppSettings settings,
        LyricsLayoutMetrics metrics,
        TaskbarEmbeddingConstraints taskbarConstraints,
        double fallbackWidth,
        bool includeInputBounds)
    {
        var preview = new Dictionary<string, object>
        {
            ["scalePercent"] = settings.LyricsLayoutScalePercent,
            ["floatingLyricsLayoutScalePercent"] = settings.FloatingLyricsLayoutScalePercent,
            ["floatingWindowWidth"] = settings.FloatingWindowWidth,
            ["fontSize"] = AppSettings.ClampFontSize(settings.FontSize),
            ["coverSize"] = AppSettings.ClampCoverSize(settings.CoverSize),
            ["coverGap"] = AppSettings.ClampCoverGap(settings.CoverGap),
            ["coverCornerRadius"] = AppSettings.ClampCoverCornerRadius(
                settings.CoverCornerRadius,
                AppSettings.ClampCoverSize(settings.CoverSize)),
            ["effectiveFontSize"] = metrics.FontSize,
            ["effectiveCoverSize"] = metrics.CoverSize,
            ["effectiveCoverGap"] = metrics.CoverGap,
            ["effectiveCoverCornerRadius"] = metrics.CoverCornerRadius,
            ["effectiveWindowWidth"] = AppSettings.ClampEffectiveWindowWidth(
                settings.GetWindowWidth(),
                settings.UseFloatingWindow || !taskbarConstraints.IsSupported
                    ? fallbackWidth
                    : taskbarConstraints.MaxWidth)
        };

        if (!includeInputBounds)
        {
            return preview;
        }

        var inputBounds = TaskbarEmbeddingLayoutPolicy.GetInputBounds(
            settings,
            taskbarConstraints,
            fallbackWidth);
        preview["taskbarEmbeddingAvailable"] = inputBounds.IsSupported;
        preview["taskbarMaxWidth"] = inputBounds.MaxTaskbarWidth;
        preview["taskbarMaxHeight"] = inputBounds.MaxTaskbarHeight;
        preview["taskbarMaxScalePercent"] = inputBounds.MaxScalePercent;
        preview["taskbarMaxFontSize"] = inputBounds.MaxFontSize;
        preview["taskbarMaxCoverSize"] = inputBounds.MaxCoverSize;
        preview["taskbarMaxCoverGap"] = inputBounds.MaxCoverGap;
        preview["taskbarMaxWindowWidth"] = inputBounds.MaxWindowWidth;
        return preview;
    }

    internal static LyricsLayoutMetrics CreateEmbeddedLayoutPreviewMetrics(AppSettings settings, double pixelsPerDip, TaskbarBounds? taskbar = null)
    {
        // These readouts belong to the embedded settings card even while the floating window is active.
        var embeddedSettings = settings.Clone();
        embeddedSettings.UseFloatingWindow = false;
        return LyricsLayoutMetrics.Create(embeddedSettings, pixelsPerDip, taskbar);
    }

    private List<string> NormalizeSourceOrder(IEnumerable<string>? order)
    {
        return PlayerSourceIdentity.NormalizeOrder(order,
            _settings.CustomPlayerSources.Select(source => source.SourceAppUserModelId));
    }

    private static string NormalizeFontWeight(string? value)
    {
        return value?.Trim() switch
        {
            "Light" => "Light",
            "Normal" => "Normal",
            "Medium" => "Medium",
            "SemiBold" => "SemiBold",
            "Bold" => "Bold",
            _ => "SemiBold"
        };
    }

    private void ApplyWebSettingUpdate(string? key, JsonElement? value)
    {
        if (key is null || value is null)
        {
            return;
        }

        var element = value.Value;
        if (_playerExtensions.TryUpdateSetting(_settings, key, element)) return;

        const string playerLyricOffsetPrefix = "playerLyricOffset:";
        const string playerLyricProvidersPrefix = "playerLyricProviders:";
        const string playerSkipLyricSearchPrefix = "playerSkipLyricSearch:";
        const string customPlayerEnabledPrefix = "customPlayerEnabled:";
        if (key.StartsWith(customPlayerEnabledPrefix, StringComparison.Ordinal))
        {
            if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                _settings.SetCustomPlayerSourceEnabled(key[customPlayerEnabledPrefix.Length..], element.GetBoolean());
            }
            return;
        }
        if (key.StartsWith(playerSkipLyricSearchPrefix, StringComparison.Ordinal))
        {
            if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                _settings.SetPlayerSkipLyricSearch(key[playerSkipLyricSearchPrefix.Length..], element.GetBoolean());
            }
            return;
        }
        if (key.StartsWith(playerLyricProvidersPrefix, StringComparison.Ordinal))
        {
            if (SettingsWebMessageRouter.TryParseLyricProviderPreferences(element, out var providers))
            {
                _settings.SetPlayerLyricProviders(key[playerLyricProvidersPrefix.Length..], providers);
            }
            return;
        }
        if (key.StartsWith(playerLyricOffsetPrefix, StringComparison.Ordinal))
        {
            var sourceApp = key[playerLyricOffsetPrefix.Length..];
            var offset = (int)Math.Round(ReadDouble(
                element,
                _settings.GetPlayerLyricOffsetMilliseconds(sourceApp)));
            _settings.SetPlayerLyricOffsetMilliseconds(sourceApp, offset);
            return;
        }

        var hotkeyDefinition = MediaHotkeyCatalog.Definitions
            .FirstOrDefault(definition => string.Equals(definition.SettingKey, key, StringComparison.Ordinal));
        if (hotkeyDefinition is not null)
        {
            var hotkeySettings = EnsureMediaHotkeySettings();
            hotkeyDefinition.WriteBinding(
                hotkeySettings,
                ReadHotkeyBinding(element, hotkeyDefinition.ReadBinding(hotkeySettings)));
            return;
        }

        var hotkeyToggle = MediaHotkeyCatalog.Definitions
            .FirstOrDefault(definition => string.Equals(definition.EnabledSettingKey, key, StringComparison.Ordinal));
        if (hotkeyToggle is not null)
        {
            var hotkeySettings = EnsureMediaHotkeySettings();
            hotkeySettings.SetActionEnabled(hotkeyToggle.Action,
                ReadBool(element, hotkeySettings.IsActionEnabled(hotkeyToggle.Action)));
            return;
        }

        if (_settings.UseFloatingWindow && key is "windowWidth" or "lyricsLayoutScalePercent" or
            "taskbarAvoidanceEnabled" or "taskbarXAnchorPercent" or "taskbarYAnchorPercent" or "showBackground" or "backgroundOpacity" or
            "showBorder" or "enableControlPanel" or "controlPanelTriggerMethod" or "controlPanelTriggerCover" or "controlPanelTriggerLyrics" or
            "embeddedPanelBrightness" or "embeddedPanelTintOpacity" or "embeddedPanelBlurAmount" or
            "foregroundColor" or "foregroundColorMode" or "showTextShadow") return;
        if (!_settings.UseFloatingWindow && key is "forceAlwaysOnTop" or "floatingWindowLayer" or "enableFloatingControlPanel" or
            "showFloatingBackground" or
            "floatingPanelBrightness" or "floatingPanelTintOpacity" or "floatingPanelBlurAmount" or
            "floatingForegroundColor" or "floatingForegroundColorMode" or "floatingShowTextShadow") return;

        switch (key)
        {
            case "enableQQMusic":
                _settings.EnableQQMusic = ReadBool(element, _settings.EnableQQMusic);
                break;
            case "enableNetease":
                _settings.EnableNetease = ReadBool(element, _settings.EnableNetease);
                break;
            case "enableKugou":
                _settings.EnableKugou = ReadBool(element, _settings.EnableKugou);
                break;
            case "enableSpotify":
                _settings.EnableSpotify = ReadBool(element, _settings.EnableSpotify);
                break;
            case "enableBrowser":
                _settings.EnableBrowser = ReadBool(element, _settings.EnableBrowser);
                break;
            case "enableAppleMusic":
                _settings.EnableAppleMusic = ReadBool(element, _settings.EnableAppleMusic);
                break;
            case "enableSodaMusic":
                _settings.EnableSodaMusic = ReadBool(element, _settings.EnableSodaMusic);
                break;
            case "enableFoobar2000":
                _settings.EnableFoobar2000 = ReadBool(element, _settings.EnableFoobar2000);
                break;
            case "enableLocalLyrics":
                _settings.EnableLocalLyrics = ReadBool(element, _settings.EnableLocalLyrics);
                break;
            case "localMusicFolders":
                _settings.LocalMusicFolders = NormalizeLocalMusicFolders(ReadStringList(element));
                break;
            case "enableGlobalMediaHotkeys":
                EnsureMediaHotkeySettings().Enabled = ReadBool(element, EnsureMediaHotkeySettings().Enabled);
                break;
            case "showLyricsOnStartup":
                _settings.ShowLyricsOnStartup = ReadBool(element, _settings.ShowLyricsOnStartup);
                break;
            case "autoHideWhenNoPlayback":
                _settings.AutoHideWhenNoPlayback = ReadBool(element, _settings.AutoHideWhenNoPlayback);
                break;
            case "startWithWindows":
                if (element.ValueKind is JsonValueKind.True or JsonValueKind.False ||
                    (element.ValueKind == JsonValueKind.String && bool.TryParse(element.GetString(), out _)))
                {
                    StartupService.SetEnabled(ReadBool(element, _settings.StartWithWindows));
                    _settings.StartWithWindows = StartupService.IsRegistered();
                }
                break;
            case "showLyricTranslation":
                _settings.ShowLyricTranslation = ReadBool(element, _settings.ShowLyricTranslation);
                break;
            case "showLyricSearchStatus":
                _settings.ShowLyricSearchStatus = ReadBool(element, _settings.ShowLyricSearchStatus);
                break;
            case "lyricMatchScoreThreshold":
                {
                    var nextMin = LyricMatchingPolicy.NormalizeMinimumAcceptedMatchScore(
                        (int)Math.Round(ReadDouble(element, _settings.GetLyricMatchScoreThreshold()), MidpointRounding.AwayFromZero));
                    _settings.LyricMatchScoreThreshold = nextMin;
                    if (_settings.GetLyricMatchPreferredScoreThreshold() < nextMin)
                    {
                        _settings.LyricMatchPreferredScoreThreshold = nextMin;
                    }
                }
                break;
            case "lyricMatchPreferredScoreThreshold":
                {
                    var rawPref = Math.Clamp(
                        (int)Math.Round(ReadDouble(element, _settings.GetLyricMatchPreferredScoreThreshold()), MidpointRounding.AwayFromZero),
                        LyricMatchingPolicy.MinimumConfigurableImmediateScore,
                        LyricMatchingPolicy.MaximumConfigurableImmediateScore);
                    if (rawPref < _settings.GetLyricMatchScoreThreshold())
                    {
                        _settings.LyricMatchScoreThreshold = LyricMatchingPolicy.NormalizeMinimumAcceptedMatchScore(rawPref);
                    }
                    _settings.LyricMatchPreferredScoreThreshold = LyricMatchingPolicy.NormalizeImmediateAcceptanceScore(
                        rawPref, _settings.LyricMatchScoreThreshold);
                }
                break;
            case "lyricMatchScoreThresholds":
                if (element.ValueKind == JsonValueKind.Object)
                {
                    var nextMin = element.TryGetProperty("minScore", out var minEl)
                        ? (int)Math.Round(ReadDouble(minEl, _settings.GetLyricMatchScoreThreshold()), MidpointRounding.AwayFromZero)
                        : _settings.GetLyricMatchScoreThreshold();
                    var nextPref = element.TryGetProperty("preferredScore", out var prefEl)
                        ? (int)Math.Round(ReadDouble(prefEl, _settings.GetLyricMatchPreferredScoreThreshold()), MidpointRounding.AwayFromZero)
                        : _settings.GetLyricMatchPreferredScoreThreshold();
                    (_settings.LyricMatchScoreThreshold, _settings.LyricMatchPreferredScoreThreshold) =
                        LyricMatchingPolicy.NormalizeScoreThresholds(nextMin, nextPref);
                }
                break;
            case "lyricsFallback":
                if (LyricsFallbackSettings.TryRead(element, out var fallback) &&
                    (!fallback.UsesSpectrum || _settings.SpectrumAudioAccessGranted))
                {
                    _settings.LyricsFallback = fallback;
                    _settings.SyncFallbackSpectrumMode();
                }
                break;
            case "enableWordScanning":
                _settings.EnableWordScanning = ReadBool(element, _settings.EnableWordScanning);
                break;
            case "lyricRollEasing":
                if (LyricRollEasingSettings.TryRead(element, out var rollEasing))
                {
                    _settings.LyricRollEasing = rollEasing;
                }
                break;
            case "lyricRollDurationMs":
                _settings.LyricRollDurationMs = AppSettings.ClampLyricRollDurationMs(
                    (int)Math.Round(ReadDouble(element, _settings.LyricRollDurationMs), MidpointRounding.AwayFromZero));
                break;
            case "singleLineRollEasing":
                if (LyricRollEasingSettings.TryRead(element, out var singleLineRollEasing))
                {
                    _settings.SingleLineRollEasing = singleLineRollEasing;
                }
                break;
            case "singleLineRollDurationMs":
                _settings.SingleLineRollDurationMs = AppSettings.ClampLyricRollDurationMs(
                    (int)Math.Round(ReadDouble(element, _settings.SingleLineRollDurationMs), MidpointRounding.AwayFromZero));
                break;
            case "translationRollEasing":
                if (LyricRollEasingSettings.TryRead(element, out var translationRollEasing))
                {
                    _settings.TranslationRollEasing = translationRollEasing;
                }
                break;
            case "translationRollDurationMs":
                _settings.TranslationRollDurationMs = AppSettings.ClampLyricRollDurationMs(
                    (int)Math.Round(ReadDouble(element, _settings.TranslationRollDurationMs), MidpointRounding.AwayFromZero));
                break;
            case "toolWindowTheme":
                if (Enum.TryParse<ToolWindowTheme>(ReadString(element, _settings.ToolWindowTheme.ToString()), true, out var toolWindowTheme))
                {
                    _settings.ToolWindowTheme = toolWindowTheme;
                }
                break;
            case "spectrumDisplayMode":
                var spectrumDisplayMode = ReadString(element, SpectrumDisplayMode.Disabled.ToString());
                if (Enum.TryParse<SpectrumDisplayMode>(spectrumDisplayMode, true, out var parsedSpectrumDisplayMode))
                {
                    _settings.SetLegacySpectrumMode(parsedSpectrumDisplayMode == SpectrumDisplayMode.Disabled ||
                        _settings.SpectrumAudioAccessGranted
                            ? parsedSpectrumDisplayMode
                            : SpectrumDisplayMode.Disabled);
                }
                break;
            case "showBackground":
                _settings.ShowBackground = ReadBool(element, _settings.ShowBackground);
                break;
            case "showBorder":
                _settings.ShowBorder = ReadBool(element, _settings.ShowBorder);
                break;
            case "showTextShadow":
                _settings.ShowTextShadow = ReadBool(element, _settings.ShowTextShadow);
                break;
            case "floatingShowTextShadow":
                _settings.FloatingShowTextShadow = ReadBool(element, _settings.FloatingShowTextShadow);
                break;
            case "forceAlwaysOnTop":
                _settings.ForceAlwaysOnTop = ReadBool(element, _settings.ForceAlwaysOnTop);
                _settings.FloatingWindowLayer = _settings.ForceAlwaysOnTop ? FloatingWindowLayer.Fullscreen : FloatingWindowLayer.Window;
                break;
            case "floatingWindowLayer":
                if (element.ValueKind == JsonValueKind.String &&
                    Enum.TryParse<FloatingWindowLayer>(element.GetString(), out var layer) && Enum.IsDefined(layer))
                {
                    _settings.FloatingWindowLayer = layer;
                    _settings.ForceAlwaysOnTop = layer == FloatingWindowLayer.Fullscreen;
                }
                break;
            case "uiLanguage":
                _settings.UiLanguage = Text.NormalizeLanguagePreference(ReadString(element, _settings.UiLanguage));
                break;
            case "useFloatingWindow":
                ApplyFloatingWindowSetting(ReadBool(element, _settings.UseFloatingWindow));
                break;
            case "lyricsDisplayMode":
                _settings.LyricsDisplayMode = ReadEnum(element, _settings.LyricsDisplayMode);
                break;
            case "selectedDisplayIds":
                _settings.SelectedDisplayIds = ReadStringList(element);
                _settings.NormalizeDisplaySelection();
                break;
            case "fontSize":
                _settings.FontSize = AppSettings.ClampFontSize(ReadDouble(element, _settings.FontSize));
                break;
            case "showCover":
                _settings.ShowCover = ReadBool(element, _settings.ShowCover);
                break;
            case "singleLineLyrics":
                _settings.SingleLineLyrics = ReadBool(element, _settings.SingleLineLyrics);
                break;
            case "enableControlPanel":
                _settings.EnableControlPanel = ReadBool(element, _settings.EnableControlPanel);
                break;
            case "controlPanelTriggerMethod":
                _settings.ControlPanelTriggerMethod = ReadEnum(element, _settings.ControlPanelTriggerMethod);
                break;
            case "controlPanelTriggerCover":
                _settings.ControlPanelTriggerCover = ReadBool(element, _settings.ControlPanelTriggerCover);
                break;
            case "showPlayerExtensions":
            case "showFloatingPlayerExtensions":
                if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    _settings.ShowPlayerExtensions = _settings.ShowFloatingPlayerExtensions = element.GetBoolean();
                break;
            case "controlPanelTriggerLyrics":
                _settings.ControlPanelTriggerLyrics = ReadBool(element, _settings.ControlPanelTriggerLyrics);
                break;
            case "enableFloatingControlPanel":
                _settings.EnableFloatingControlPanel = ReadBool(element, _settings.EnableFloatingControlPanel);
                break;
            case "showFloatingBackground":
                _settings.ShowFloatingBackground = ReadBool(element, _settings.ShowFloatingBackground);
                break;
            case "floatingPanelBrightness":
                _settings.FloatingPanelBrightness = ReadDouble(element, _settings.FloatingPanelBrightness);
                break;
            case "embeddedPanelBrightness":
                _settings.EmbeddedPanelBrightness = ReadDouble(element, _settings.EmbeddedPanelBrightness);
                break;
            case "embeddedPanelTintOpacity":
                _settings.EmbeddedPanelTintOpacity = ReadDouble(element, _settings.EmbeddedPanelTintOpacity);
                break;
            case "embeddedPanelBlurAmount":
                _settings.EmbeddedPanelBlurAmount = ReadDouble(element, _settings.EmbeddedPanelBlurAmount);
                break;
            case "floatingPanelTintOpacity":
                _settings.FloatingPanelTintOpacity = ReadDouble(element, _settings.FloatingPanelTintOpacity);
                break;
            case "floatingPanelBlurAmount":
                _settings.FloatingPanelBlurAmount = ReadDouble(element, _settings.FloatingPanelBlurAmount);
                break;
            case "coverSize":
                _settings.CoverSize = AppSettings.ClampCoverSize(ReadDouble(element, _settings.CoverSize));
                _settings.CoverCornerRadius = AppSettings.ClampCoverCornerRadius(_settings.CoverCornerRadius, _settings.CoverSize);
                break;
            case "coverGap":
                _settings.CoverGap = AppSettings.ClampCoverGap(ReadDouble(element, _settings.CoverGap));
                break;
            case "coverCornerRadius":
                _settings.CoverCornerRadius = AppSettings.ClampCoverCornerRadius(ReadDouble(element, _settings.CoverCornerRadius), _settings.CoverSize);
                break;
            case "lyricsLayoutScalePercent":
                _settings.LyricsLayoutScalePercent = AppSettings.ClampLyricsLayoutScalePercent(
                    ReadDouble(element, _settings.LyricsLayoutScalePercent));
                break;
            case "fontFamily":
            case "floatingFontFamily":
                if (element.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(element.GetString()))
                    _settings.FontFamily = _settings.FloatingFontFamily = AppSettings.NormalizeFontFamily(element.GetString());
                break;
            case "fontWeight":
            case "floatingFontWeight":
                if (element.ValueKind == JsonValueKind.String &&
                    element.GetString() is "Light" or "Normal" or "Medium" or "SemiBold" or "Bold")
                    _settings.FontWeight = _settings.FloatingFontWeight = NormalizeFontWeight(element.GetString());
                break;
            case "foregroundColor":
                _settings.ForegroundColorMode = ForegroundColorMode.Custom;
                _settings.ForegroundColor = NormalizeColor(ReadString(element, _settings.ForegroundColor));
                break;
            case "floatingForegroundColor":
                _settings.FloatingForegroundColorMode = ForegroundColorMode.Custom;
                _settings.FloatingForegroundColor = NormalizeColor(ReadString(element, _settings.FloatingForegroundColor));
                break;
            case "foregroundColorMode":
                _settings.ForegroundColorMode = ReadForegroundColorMode(element, _settings.ForegroundColorMode);
                ApplyForegroundColorMode(forFloating: false);
                break;
            case "floatingForegroundColorMode":
                _settings.FloatingForegroundColorMode = ReadForegroundColorMode(element, _settings.FloatingForegroundColorMode);
                ApplyForegroundColorMode(forFloating: true);
                break;
            case "backgroundOpacity":
                _settings.BackgroundOpacity = Math.Clamp(ReadDouble(element, _settings.BackgroundOpacity), 0, 1);
                break;
            case "windowWidth":
                if (_settings.UseFloatingWindow) break;
                _settings.WindowWidth = Math.Clamp(
                    ReadDouble(element, _settings.WindowWidth),
                    AppSettings.MinimumWindowWidth,
                    AppSettings.MaximumWindowWidth);
                break;
            case "taskbarAvoidanceEnabled":
                _settings.TaskbarAvoidanceEnabled = ReadBool(element, _settings.TaskbarAvoidanceEnabled);
                break;
            case "lyricsTextAlignment":
                _settings.NormalizeLyricsTextAlignment();
                var textAlignment = ReadString(element, string.Empty);
                if (Enum.TryParse<LyricsTextAlignment>(textAlignment, ignoreCase: true, out var parsedTextAlignment) &&
                    Enum.IsDefined(parsedTextAlignment))
                {
                    _settings.LyricsTextAlignment = parsedTextAlignment;
                }
                break;
            case "coverPosition":
                _settings.NormalizeCoverPosition();
                var coverPosition = ReadString(element, string.Empty);
                if (Enum.TryParse<CoverPosition>(coverPosition, ignoreCase: true, out var parsedCoverPosition) &&
                    Enum.IsDefined(parsedCoverPosition))
                {
                    _settings.CoverPosition = parsedCoverPosition;
                }
                break;
            case "taskbarXAnchorPercent":
                _settings.TaskbarXAnchorPercent = ReadTaskbarAnchorPercent(element, _settings.TaskbarXAnchorPercent);
                break;
            case "taskbarYAnchorPercent":
                _settings.TaskbarYAnchorPercent = ReadTaskbarAnchorPercent(element, _settings.TaskbarYAnchorPercent);
                break;
        }

        if (!_settings.UseFloatingWindow && IsTaskbarBoundedLayoutSetting(key))
        {
            ClampEmbeddedLayoutToCurrentDisplays();
        }
    }

    private void ApplyFloatingWindowSetting(bool useFloatingWindow)
    {
        if (useFloatingWindow || !_settings.UseFloatingWindow)
        {
            _settings.UseFloatingWindow = useFloatingWindow;
            return;
        }

        var constraints = GetCurrentTaskbarConstraints();
        var result = TaskbarEmbeddingLayoutPolicy.NormalizeForEmbedding(_settings, constraints);
        if (!result.CanEmbed)
        {
            _taskbarEmbeddingStatus = result.Message;
            _settings.UseFloatingWindow = true;
            return;
        }

        _settings.UseFloatingWindow = false;
        if (result.Changed)
        {
            _taskbarEmbeddingStatus = result.Message;
        }
    }

    private void ClampEmbeddedLayoutToCurrentDisplays()
    {
        TaskbarEmbeddingLayoutPolicy.ClampToConstraints(
            _settings,
            GetCurrentTaskbarConstraints());
    }

    private TaskbarEmbeddingConstraints GetCurrentTaskbarConstraints()
    {
        var displays = DisplayMonitorService.GetDisplays();
        var targetDisplays = LyricsDisplayTargetSelector.Select(
            displays,
            _settings.LyricsDisplayMode,
            _settings.SelectedDisplayIds);
        return TaskbarEmbeddingLayoutPolicy.FromDisplays(targetDisplays);
    }

    private static bool IsTaskbarBoundedLayoutSetting(string? key)
    {
        return key is "fontSize" or
            "singleLineLyrics" or
            "showCover" or
            "coverSize" or
            "coverGap" or
            "coverCornerRadius" or
            "lyricsLayoutScalePercent" or
            "windowWidth" or
            "lyricsDisplayMode" or
            "selectedDisplayIds";
    }

    private void ResetMediaHotkey(JsonElement? value)
    {
        if (value is null ||
            !Enum.TryParse<MediaHotkeyAction>(ReadString(value.Value, string.Empty), true, out var action))
        {
            return;
        }

        EnsureMediaHotkeySettings().ResetBinding(action);
    }

    private GlobalMediaHotkeySettings EnsureMediaHotkeySettings()
    {
        return _settings.GlobalMediaHotkeys ??= new GlobalMediaHotkeySettings();
    }

    private static bool IsMediaHotkeySetting(string? key)
    {
        return key == "enableGlobalMediaHotkeys" ||
            MediaHotkeyCatalog.Definitions.Any(definition =>
                string.Equals(definition.SettingKey, key, StringComparison.Ordinal) ||
                string.Equals(definition.EnabledSettingKey, key, StringComparison.Ordinal));
    }

    private static bool RequiresSettingsStateRefresh(string? key)
    {
        return key is "foregroundColorMode" or "floatingForegroundColorMode" or "spectrumDisplayMode" or "useFloatingWindow" or "showCover" or
            "controlPanelTriggerMethod" or "controlPanelTriggerCover" or "controlPanelTriggerLyrics" || IsMediaHotkeySetting(key);
    }

    private static bool IsLyricsLayoutSetting(string? key)
    {
        return key is "showCover" or
            "singleLineLyrics" or
            "fontSize" or
            "coverSize" or
            "coverGap" or
            "coverCornerRadius" or
            "lyricsLayoutScalePercent" or
            "windowWidth" or
            "lyricsDisplayMode" or
            "selectedDisplayIds";
    }

    private static bool IsPreviewableSetting(string? key)
    {
        return key is
            "backgroundOpacity" or
            "embeddedPanelBrightness" or
            "embeddedPanelTintOpacity" or
            "embeddedPanelBlurAmount" or
            "floatingPanelBrightness" or
            "floatingPanelTintOpacity" or
            "coverGap" or
            "coverCornerRadius" or
            "lyricsLayoutScalePercent" or
            "windowWidth" or
            "taskbarXAnchorPercent" or
            "taskbarYAnchorPercent";
    }

    internal static double? ReadTaskbarAnchorPercent(JsonElement element, double? fallback) =>
        AppSettings.NormalizeTaskbarAnchorPercent(ReadDouble(element, double.NaN)) ?? fallback;

    private static string ReadHotkeyBinding(JsonElement element, string fallback)
    {
        var binding = ReadString(element, fallback).Trim();
        return binding.Length <= 64 ? binding : fallback;
    }

    private void ApplySourceOrder(JsonElement? value)
    {
        if (value is null || value.Value.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        _settings.SourceRecognitionOrder = NormalizeSourceOrder(value.Value.EnumerateArray()
            .Select(x => x.GetString())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!));
    }

    private static readonly int[] NativeColorDialogCustomColors = new int[16];

    private async Task PickForegroundColorAsync()
    {
        Drawing.Color? initialColor = null;
        if (TryParseMediaColor(_settings.GetForegroundColor(), out var currentColor))
        {
            initialColor = Drawing.Color.FromArgb(currentColor.R, currentColor.G, currentColor.B);
        }

        if (!TryPickNativeColor(initialColor, out var pickedColor))
        {
            return;
        }

        var selectedHex = $"#FF{pickedColor.R:X2}{pickedColor.G:X2}{pickedColor.B:X2}";
        if (_settings.UseFloatingWindow)
        {
            _settings.FloatingForegroundColor = selectedHex;
            _settings.FloatingForegroundColorMode = ForegroundColorMode.Custom;
        }
        else
        {
            _settings.ForegroundColor = selectedHex;
            _settings.ForegroundColorMode = ForegroundColorMode.Custom;
        }
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
    }

    private bool TryPickNativeColor(Drawing.Color? initialColor, out Drawing.Color selectedColor)
    {
        selectedColor = default;
        var customColorsHandle = GCHandle.Alloc(NativeColorDialogCustomColors, GCHandleType.Pinned);
        try
        {
            const uint ccRgbInit = 0x00000001;
            const uint ccFullOpen = 0x00000002;
            var rgbResult = initialColor is { } c
                ? (uint)(c.R | (c.G << 8) | (c.B << 16))
                : 0u;
            var chooseColor = new NativeChooseColor
            {
                Size = (uint)Marshal.SizeOf<NativeChooseColor>(),
                OwnerHandle = new WindowInteropHelper(this).Handle,
                RgbResult = rgbResult,
                CustomColors = customColorsHandle.AddrOfPinnedObject(),
                Flags = ccFullOpen | (initialColor.HasValue ? ccRgbInit : 0u)
            };

            if (!ChooseColorW(ref chooseColor))
            {
                return false;
            }

            var r = (byte)(chooseColor.RgbResult & 0xFF);
            var g = (byte)((chooseColor.RgbResult >> 8) & 0xFF);
            var b = (byte)((chooseColor.RgbResult >> 16) & 0xFF);
            selectedColor = Drawing.Color.FromArgb(r, g, b);
            return true;
        }
        finally
        {
            customColorsHandle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeChooseColor
    {
        public uint Size;
        public IntPtr OwnerHandle;
        public IntPtr InstanceHandle;
        public uint RgbResult;
        public IntPtr CustomColors;
        public uint Flags;
        public IntPtr CustomData;
        public IntPtr HookProc;
        public string? TemplateName;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChooseColorW(ref NativeChooseColor chooseColor);

    private async Task PickLocalFolderAsync()
    {
        var dialog = new OpenFolderDialog
        {
            Title = Text.T("UI_ChooseALocalMusicFolder")
        };

        var initialFolder = _settings.LocalMusicFolders.FirstOrDefault(Directory.Exists);
        if (!string.IsNullOrWhiteSpace(initialFolder))
        {
            dialog.InitialDirectory = initialFolder;
        }

        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        _settings.LocalMusicFolders = NormalizeLocalMusicFolders(
            _settings.LocalMusicFolders.Append(dialog.FolderName));
        await SaveSettingsAndNotifyWebAsync();
        await PushSettingsToWebAsync();
    }

    private void ApplyForegroundColorMode(bool forFloating)
    {
        ForegroundColorPolicy.ApplySelectedMode(
            _settings,
            App.IsSystemUiUsingLightTheme(),
            forFloating);
    }

    private void OnUpdateChanged(UpdateCheckResult result)
    {
        if (_isClosed) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_isClosed && ReferenceEquals(UpdateChecker.Current, result))
            {
                TaskObserver.Observe(PushCheckedUpdateAsync(result), "update status notification");
                TaskObserver.Observe(LoadUpdateNotesAsync(result), "automatic update release notes");
            }
        }));
    }

    private void OnUpdateActionChanged()
    {
        if (UpdateChecker.Current is { } result)
        {
            OnUpdateChanged(result);
            return;
        }

        if (_isClosed || UpdateService?.Current is not { } action) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_isClosed) return;
            TaskObserver.Observe(PushStandaloneUpdateAsync(action), "standalone update action status");
        }));
    }

    private Task PushStandaloneUpdateAsync(UpdateActionSnapshot action) =>
        PushUpdateStatusToWebAsync(new UpdateStatusPayload
        {
            State = action.State,
            CurrentVersion = UpdateChecker.GetCurrentVersion(),
            ProgressPercent = action.Progress,
            CanCancel = action.State is "downloading" or "verifying",
            ReasonCode = action.ErrorCode,
            Message = action.ErrorCode is { } errorCode ? Text.T($"Update_Reason_{errorCode}") : ""
        });

    private Task PushCheckedUpdateAsync(UpdateCheckResult result, string? noticeError = null)
    {
        var action = UpdateService?.Current;
        var asset = AppUpdateService.SelectAsset(result);
        var supported = UpdateService?.Supported == true;
        var notes = result.NotesTask?.IsCompletedSuccessfully == true ? result.NotesTask.Result : null;
        var app = System.Windows.Application.Current as App;
        var reasonCode = action?.ErrorCode;
        if (reasonCode is null && result.HasUpdate)
            reasonCode = !supported ? "Unsupported" : asset is null ? "AssetUnavailable" : null;

        return PushUpdateStatusToWebAsync(new UpdateStatusPayload
        {
            State = action?.State ?? (result.HasUpdate ? "available" : "latest"),
            HasUpdate = result.HasUpdate,
            NoticeDismissed = app?.IsUpdateNoticeDismissed(result) == true,
            NoticeIgnored = app?.IsUpdateNoticeIgnored(result) == true,
            NoticeError = noticeError,
            Message = action is null ? (result.HasUpdate
                ? notes?.IsCumulative == true
                    ? Text.Format("Update_CumulativeDetected", result.CurrentVersion, result.Version)
                    : Text.T("Update_Detected")
                : Text.T("UI_YouAreUpToDate")) : "",
            Version = result.Version,
            Url = result.Url,
            CurrentVersion = result.CurrentVersion,
            CanApply = action?.State == "readyToRestart",
            CanCancel = action?.State is "downloading" or "verifying",
            CanDownload = supported && asset is not null,
            DownloadSizeBytes = asset?.Size,
            ProgressPercent = action?.Progress,
            ReasonCode = reasonCode,
            ReleaseNotesHtml = notes?.Html,
            ReleaseNotes = notes?.Markdown,
            NotesComplete = notes?.Complete,
            IsCumulativeUpdate = notes?.IsCumulative
        });
    }
    private async Task LoadUpdateNotesAsync(UpdateCheckResult result)
    {
        if (result.Release is not { } release) return;
        Task<UpdateNotes> notesTask;
        lock (result) notesTask = result.NotesTask ??= UpdateReleaseNotes.LoadAsync(release, result.CurrentVersion);
        await notesTask;
        if (!_isClosed && ReferenceEquals(UpdateChecker.Current, result)) await PushCheckedUpdateAsync(result);
    }
    private async Task CheckForUpdatesAsync()
    {
        if (UpdateService?.IsBusy == true) return;
        UpdateService?.ResetForCheck();
        await PushUpdateStatusToWebAsync(new UpdateStatusPayload
        {
            State = "checking",
            Message = Text.T("UI_CheckingForUpdates_26")
        });

        try
        {

            var result = await UpdateChecker.CheckLatestAsync();
            if (result.State == UpdateCheckState.Error)
            {
                await PushUpdateStatusToWebAsync(new UpdateStatusPayload
                {
                    State = "error",
                    Message = Text.T("UI_CouldNotReadTheLatestVersionInformation")
                });
                return;
            }

            await PushCheckedUpdateAsync(result);
            await LoadUpdateNotesAsync(result);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            await PushUpdateStatusToWebAsync(new UpdateStatusPayload
            {
                State = "error",
                Message = Text.T("UI_UpdateCheckFailedPleaseRetryLater")
            });
        }
    }

    private async Task PushUpdateStatusToWebAsync(UpdateStatusPayload payload)
    {
        payload.Sequence = Interlocked.Increment(ref _updateStatusSequence);
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "updateStatus", payload));
    }

    private async Task PushWindowStateToWebAsync()
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        var state = WindowState == WindowState.Maximized ? "maximized" : "normal";
        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch("settingsApp", "windowState", state));
    }

    private static void OpenExternalLink(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http"))
        {
            return;
        }

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
    }

    private bool SaveSettings()
    {
        _settings.NormalizeControlPanelTriggers();
        if (System.Windows.Application.Current is App app)
        {
            return app.SaveSettings(_settings.Clone());
        }

        return false;
    }

    private async Task<bool> SaveSettingsAndNotifyWebAsync()
    {
        var success = SaveSettings();
        await NotifySettingsSaveResultAsync(success);
        return success;
    }

    private async Task NotifySettingsSaveResultAsync(bool success)
    {
        if (!_isWebReady || SettingsWebView.CoreWebView2 is null)
        {
            return;
        }

        await SettingsWebView.ExecuteScriptAsync(
            WebViewMessageScriptFactory.Dispatch(
                "settingsApp",
                "settingsSaveResult",
                new { success }));
    }

    private static bool ReadBool(JsonElement element, bool fallback)
    {
        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(element.GetString(), out var value) => value,
            _ => fallback
        };
    }

    private static double ReadDouble(JsonElement element, double fallback)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Number when element.TryGetDouble(out var value) && double.IsFinite(value) => value,
            JsonValueKind.String when double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) => value,
            _ => fallback
        };
    }

    private static string ReadString(JsonElement element, string fallback)
    {
        return element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? fallback
            : fallback;
    }

    private static TEnum ReadEnum<TEnum>(JsonElement element, TEnum fallback)
        where TEnum : struct, Enum
    {
        return element.ValueKind == JsonValueKind.String &&
            Enum.TryParse<TEnum>(element.GetString(), ignoreCase: true, out var value)
                ? value
                : fallback;
    }

    private static List<string> ReadStringList(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            return element.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() : null)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!)
                .ToList();
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString()?
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToList() ?? new List<string>();
        }

        return new List<string>();
    }

    private static List<string> NormalizeLocalMusicFolders(IEnumerable<string>? folders)
    {
        return (folders ?? Enumerable.Empty<string>())
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim().Trim('"'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string NormalizeColor(string color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return AppSettings.LightForegroundColor;
        }

        var trimmed = color.Trim();
        return trimmed.Length == 7 && trimmed.StartsWith('#')
            ? $"#FF{trimmed[1..]}"
            : trimmed;
    }

    private static ForegroundColorMode ReadForegroundColorMode(JsonElement element, ForegroundColorMode fallback)
    {
        if (element.ValueKind == JsonValueKind.String &&
            Enum.TryParse<ForegroundColorMode>(element.GetString(), out var stringValue) &&
            Enum.IsDefined(stringValue))
        {
            return stringValue;
        }

        if (element.ValueKind == JsonValueKind.Number &&
            element.TryGetInt32(out var intValue) &&
            Enum.IsDefined(typeof(ForegroundColorMode), intValue))
        {
            return (ForegroundColorMode)intValue;
        }

        return fallback;
    }

    private static bool TryParseMediaColor(string? color, out System.Windows.Media.Color parsedColor)
    {
        parsedColor = Colors.White;
        if (string.IsNullOrWhiteSpace(color))
        {
            return false;
        }

        try
        {
            if (System.Windows.Media.ColorConverter.ConvertFromString(color.Trim()) is System.Windows.Media.Color mediaColor)
            {
                parsedColor = mediaColor;
                return true;
            }
        }
        catch (FormatException)
        {
            return false;
        }

        return false;
    }

    private static void CopySettings(AppSettings source, AppSettings target)
    {
        target.HasSeenGettingStarted = source.HasSeenGettingStarted;
        target.HasCheckedNeteasePlugins = source.HasCheckedNeteasePlugins;
        target.SourceRecognitionOrder = source.SourceRecognitionOrder.ToList();
        target.CustomPlayerSources = source.CustomPlayerSources.ToList();
        target.EnableNetease = source.EnableNetease;
        target.EnableQQMusic = source.EnableQQMusic;
        target.EnableKugou = source.EnableKugou;
        target.EnableSpotify = source.EnableSpotify;
        target.EnableAppleMusic = source.EnableAppleMusic;
        target.EnableSodaMusic = source.EnableSodaMusic;
        target.EnableFoobar2000 = source.EnableFoobar2000;
        target.EnableBrowser = source.EnableBrowser;
        source.NormalizePlayerSources();
        target.PlayerSources = source.PlayerSources.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Clone(),
            StringComparer.OrdinalIgnoreCase);
        target.EnableLocalLyrics = source.EnableLocalLyrics;
        target.LocalMusicFolders = NormalizeLocalMusicFolders(source.LocalMusicFolders);
        target.GlobalMediaHotkeys = (source.GlobalMediaHotkeys ?? new GlobalMediaHotkeySettings()).Clone();
        target.ShowLyricsOnStartup = source.ShowLyricsOnStartup;
        target.AutoHideWhenNoPlayback = source.AutoHideWhenNoPlayback;
        target.StartWithWindows = source.StartWithWindows;
        target.LastUpdateCheckUtc = source.LastUpdateCheckUtc;
        target.LastNotifiedUpdateVersion = source.LastNotifiedUpdateVersion;
        target.ShowLyricTranslation = source.ShowLyricTranslation;
        target.ShowLyricSearchStatus = source.ShowLyricSearchStatus;
        target.LyricMatchScoreThreshold = source.GetLyricMatchScoreThreshold();
        target.LyricMatchPreferredScoreThreshold = source.GetLyricMatchPreferredScoreThreshold();
        target.LyricsFallback = source.LyricsFallback?.Normalized();
        target.EnableWordScanning = source.EnableWordScanning;
        target.LyricRollEasing = source.LyricRollEasing.Normalized();
        target.LyricRollDurationMs = AppSettings.ClampLyricRollDurationMs(source.LyricRollDurationMs);
        target.SingleLineRollEasing = source.SingleLineRollEasing.Normalized();
        target.SingleLineRollDurationMs = AppSettings.ClampLyricRollDurationMs(source.SingleLineRollDurationMs);
        target.TranslationRollEasing = source.TranslationRollEasing.Normalized();
        target.TranslationRollDurationMs = AppSettings.ClampLyricRollDurationMs(source.TranslationRollDurationMs);
        target.ToolWindowTheme = source.ToolWindowTheme;
        target.SpectrumDisplayMode = source.SpectrumDisplayMode;
        target.SpectrumAudioAccessGranted = source.SpectrumAudioAccessGranted;
        target.UseSafeFontSizeRange = source.UseSafeFontSizeRange;
        target.FontSize = source.FontSize;
        target.UseSafeCoverSizeRange = source.UseSafeCoverSizeRange;
        target.ShowCover = source.ShowCover;
        target.SingleLineLyrics = source.SingleLineLyrics;
        target.EnableControlPanel = source.EnableControlPanel;
        target.ControlPanelTriggerMethod = source.ControlPanelTriggerMethod;
        target.ControlPanelTriggerCover = source.ControlPanelTriggerCover;
        target.LegacyDisplayPreferencesFromFloating = source.LegacyDisplayPreferencesFromFloating;
        target.ShowPlayerExtensions = source.ShowPlayerExtensions;
        target.NeteaseOpenPlayerEnabled = source.NeteaseOpenPlayerEnabled;
        target.NeteasePlaybackOrderEnabled = source.NeteasePlaybackOrderEnabled;
        target.NeteaseFavoriteShortcutEnabled = source.NeteaseFavoriteShortcutEnabled;
        target.NeteaseFavoriteShortcut = source.NeteaseFavoriteShortcut;
        target.KugouFavoriteShortcut = source.KugouFavoriteShortcut;
        target.QqMusicFavoriteShortcut = source.QqMusicFavoriteShortcut;
        target.ControlPanelTriggerLyrics = source.ControlPanelTriggerLyrics;
        target.EnableFloatingControlPanel = source.EnableFloatingControlPanel;
        target.ShowFloatingPlayerExtensions = source.ShowFloatingPlayerExtensions;
        target.ShowFloatingBackground = source.ShowFloatingBackground;
        target.FloatingLyricsLayoutScalePercent = source.FloatingLyricsLayoutScalePercent;
        target.EmbeddedPanelBrightness = source.EmbeddedPanelBrightness;
        target.EmbeddedPanelTintOpacity = source.EmbeddedPanelTintOpacity;
        target.EmbeddedPanelBlurAmount = source.EmbeddedPanelBlurAmount;
        target.FloatingPanelBrightness = source.FloatingPanelBrightness;
        target.FloatingPanelTintOpacity = source.FloatingPanelTintOpacity;
        target.FloatingPanelBlurAmount = source.FloatingPanelBlurAmount;
        target.CoverSize = source.CoverSize;
        target.CoverGap = source.CoverGap;
        target.CoverCornerRadius = source.CoverCornerRadius;
        target.LyricsLayoutScalePercent = source.LyricsLayoutScalePercent;
        target.FontFamily = source.FontFamily;
        target.FloatingFontFamily = source.FloatingFontFamily;
        target.FontWeight = source.FontWeight;
        target.FloatingFontWeight = source.FloatingFontWeight;
        target.ForegroundColorMode = source.ForegroundColorMode;
        target.FloatingForegroundColorMode = source.FloatingForegroundColorMode;
        target.ForegroundColor = source.ForegroundColor;
        target.FloatingForegroundColor = source.FloatingForegroundColor;
        target.ShowBackground = source.ShowBackground;
        target.BackgroundOpacity = source.BackgroundOpacity;
        target.ShowBorder = source.ShowBorder;
        target.ShowTextShadow = source.ShowTextShadow;
        target.FloatingShowTextShadow = source.FloatingShowTextShadow;
        target.WindowWidth = source.WindowWidth;
        target.FloatingWindowWidth = source.FloatingWindowWidth;
        target.HorizontalAnchor = source.HorizontalAnchor;
        target.TaskbarAvoidanceEnabled = source.TaskbarAvoidanceEnabled;
        target.LyricsTextAlignment = source.LyricsTextAlignment;
        target.CoverPosition = source.CoverPosition;
        target.XOffset = source.XOffset;
        target.YOffset = source.YOffset;
        target.TaskbarXAnchorPercent = source.TaskbarXAnchorPercent;
        target.TaskbarYAnchorPercent = source.TaskbarYAnchorPercent;
        target.ForceAlwaysOnTop = source.ForceAlwaysOnTop;
        target.FloatingWindowLayer = source.FloatingWindowLayer;
        target.UseFloatingWindow = source.UseFloatingWindow;
        target.LyricsDisplayMode = source.LyricsDisplayMode;
        target.SelectedDisplayIds = source.SelectedDisplayIds.ToList();
    }

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnWindowThemeChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        Dispatcher.BeginInvoke(ApplyWindowTheme);
    }

    private void ApplyWindowTheme()
    {
        NativeWindowTheme.Apply(this, SettingsWebView);
    }

    private sealed class CurrentTrackOffsetPayload
    {
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string SourceApp { get; set; } = string.Empty;
        public string LyricSource { get; set; } = string.Empty;
        public int DurationSeconds { get; set; }
        public bool LyricSourceReady { get; set; }
        public int PlayerOffsetMilliseconds { get; set; }
        public int TrackOffsetMilliseconds { get; set; }
        public int EffectiveOffsetMilliseconds { get; set; }
    }

    private sealed class TrackOffsetQueryPayload
    {
        public int RequestId { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 50;
        public string Search { get; set; } = string.Empty;
        public string LyricSource { get; set; } = "All";
        public string Sort { get; set; } = "updated";
    }

    private sealed class TrackOffsetEntriesPagePayload
    {
        public int RequestId { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int PageCount { get; set; }
        public int TotalCount { get; set; }
        public int UnfilteredCount { get; set; }
        public List<string> LyricSources { get; set; } = new();
        public List<TrackOffsetEntryPayload> Entries { get; set; } = new();
    }

    private sealed class TrackOffsetEntryPayload
    {
        public TrackLyricOffsetRecordKey Key { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string SourceApp { get; set; } = string.Empty;
        public string LyricSource { get; set; } = string.Empty;
        public int DurationSeconds { get; set; }
        public int OffsetMilliseconds { get; set; }
        public DateTimeOffset UpdatedAtUtc { get; set; }
    }

    private sealed class TrackOffsetMutationPayload
    {
        public TrackLyricOffsetRecordKey? Key { get; set; }
        public int OffsetMilliseconds { get; set; }
    }

    private sealed class WebLanguageOption
    {
        public string Value { get; set; } = "";
        public string Name { get; set; } = "";
    }

    private sealed class WebSettingsPayload
    {
        public string UiLanguage { get; set; } = "";
        public List<string> SourceRecognitionOrder { get; set; } = new();
        public List<CustomPlayerSource> CustomPlayerSources { get; set; } = [];
        public bool EnableNetease { get; set; }
        public bool EnableQQMusic { get; set; }
        public bool EnableKugou { get; set; }
        public bool EnableSpotify { get; set; }
        public bool EnableAppleMusic { get; set; }
        public bool EnableSodaMusic { get; set; }
        public bool EnableFoobar2000 { get; set; }
        public bool EnableBrowser { get; set; }
        public Dictionary<string, int> PlayerLyricOffsets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<LyricProviderPreference>> PlayerLyricProviders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, bool> PlayerSkipLyricSearch { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> DefaultPlayerLyricOffsets { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public bool EnableLocalLyrics { get; set; }
        public List<string> LocalMusicFolders { get; set; } = new();
        public bool EnableGlobalMediaHotkeys { get; set; }
        public string HotkeyTogglePlayPause { get; set; } = "";
        public string HotkeyPreviousTrack { get; set; } = "";
        public string HotkeyNextTrack { get; set; } = "";
        public string HotkeySeekBackward { get; set; } = "";
        public string HotkeySeekForward { get; set; } = "";
        public string HotkeyToggleLyricsVisibility { get; set; } = "";
        public string HotkeyToggleTranslation { get; set; } = "";
        public string HotkeyToggleWordScanning { get; set; } = "";
        public string HotkeyToggleDisplayMode { get; set; } = "";
        public Dictionary<string, string> MediaHotkeyStatuses { get; set; } = new(StringComparer.Ordinal);
        public List<WebMediaHotkeyDefinition> MediaHotkeys { get; set; } = [];
        public bool ShowLyricsOnStartup { get; set; }
        public bool AutoHideWhenNoPlayback { get; set; }
        public bool StartWithWindows { get; set; }
        public bool ShowLyricTranslation { get; set; }
        public bool ShowLyricSearchStatus { get; set; }
        public int LyricMatchScoreThreshold { get; set; }
        public int LyricMatchPreferredScoreThreshold { get; set; }
        public LyricsFallbackSettings LyricsFallback { get; set; } = new();
        public bool EnableWordScanning { get; set; }
        public LyricRollEasingSettings LyricRollEasing { get; set; } = LyricRollEasingSettings.CreateDefault();
        public int LyricRollDurationMs { get; set; } = AppSettings.DefaultLyricRollDurationMs;
        public LyricRollEasingSettings SingleLineRollEasing { get; set; } = LyricRollEasingSettings.CreateDefaultSingleLine();
        public int SingleLineRollDurationMs { get; set; } = AppSettings.DefaultSingleLineRollDurationMs;
        public LyricRollEasingSettings TranslationRollEasing { get; set; } = LyricRollEasingSettings.CreateDefault();
        public int TranslationRollDurationMs { get; set; } = AppSettings.DefaultTranslationRollDurationMs;
        public ToolWindowTheme ToolWindowTheme { get; set; }
        public string SpectrumDisplayMode { get; set; } = TaskbarLyrics.App.SpectrumDisplayMode.Disabled.ToString();
        public bool SpectrumAudioAccessGranted { get; set; }
        public double FontSize { get; set; }
        public bool ShowCover { get; set; }
        public bool SingleLineLyrics { get; set; }
        public bool EnableControlPanel { get; set; }
        public ControlPanelTriggerMethod ControlPanelTriggerMethod { get; set; }
        public bool ControlPanelTriggerCover { get; set; }
        public bool ShowPlayerExtensions { get; set; }
        public bool NeteaseOpenPlayerEnabled { get; set; }
        public bool NeteasePlaybackOrderEnabled { get; set; }
        public bool NeteaseFavoriteShortcutEnabled { get; set; }
        public string NeteaseFavoriteShortcut { get; set; } = string.Empty;
        public string KugouFavoriteShortcut { get; set; } = string.Empty;
        public string QqMusicFavoriteShortcut { get; set; } = string.Empty;
        public string NeteaseDefaultFavoriteShortcut { get; set; } = string.Empty;
        public bool ControlPanelTriggerLyrics { get; set; }
        public bool EnableFloatingControlPanel { get; set; }
        public bool ShowFloatingPlayerExtensions { get; set; }
        public bool ShowFloatingBackground { get; set; }
        public double FloatingLyricsLayoutScalePercent { get; set; }
        public double EmbeddedPanelBrightness { get; set; }
        public double EmbeddedPanelTintOpacity { get; set; }
        public double EmbeddedPanelBlurAmount { get; set; }
        public double FloatingPanelBrightness { get; set; }
        public double FloatingPanelTintOpacity { get; set; }
        public double FloatingPanelBlurAmount { get; set; }
        public double CoverSize { get; set; }
        public double CoverGap { get; set; }
        public double CoverCornerRadius { get; set; }
        public double LyricsLayoutScalePercent { get; set; }
        public double EffectiveFontSize { get; set; }
        public double EffectiveCoverSize { get; set; }
        public double EffectiveCoverGap { get; set; }
        public double EffectiveCoverCornerRadius { get; set; }
        public double EffectiveWindowWidth { get; set; }
        public string FontFamily { get; set; } = "";
        public string FloatingFontFamily { get; set; } = "";
        public string FontWeight { get; set; } = "";
        public string FloatingFontWeight { get; set; } = "";
        public ForegroundColorMode ForegroundColorMode { get; set; }
        public ForegroundColorMode FloatingForegroundColorMode { get; set; }
        public string ForegroundColor { get; set; } = "";
        public string FloatingForegroundColor { get; set; } = "";
        public bool ShowBackground { get; set; }
        public double BackgroundOpacity { get; set; }
        public bool ShowBorder { get; set; }
        public bool ShowTextShadow { get; set; }
        public bool FloatingShowTextShadow { get; set; }
        public double WindowWidth { get; set; }
        public double FloatingWindowWidth { get; set; }
        public bool TaskbarAvoidanceEnabled { get; set; }
        public LyricsTextAlignment LyricsTextAlignment { get; set; }
        public CoverPosition CoverPosition { get; set; }
        public double TaskbarXAnchorPercent { get; set; }
        public double TaskbarYAnchorPercent { get; set; }
        public bool ForceAlwaysOnTop { get; set; }
        public FloatingWindowLayer FloatingWindowLayer { get; set; }
        public bool UseFloatingWindow { get; set; }
        public bool TaskbarEmbeddingAvailable { get; set; }
        public double TaskbarMaxWidth { get; set; }
        public double TaskbarMaxHeight { get; set; }
        public double TaskbarMaxScalePercent { get; set; }
        public double TaskbarMaxFontSize { get; set; }
        public double TaskbarMaxCoverSize { get; set; }
        public double TaskbarMaxCoverGap { get; set; }
        public double TaskbarMaxWindowWidth { get; set; }
        public string? TaskbarEmbeddingStatus { get; set; }

        public LyricsDisplayMode LyricsDisplayMode { get; set; }

        public List<string> SelectedDisplayIds { get; set; } = [];

        public List<WebDisplayMonitor> AvailableDisplays { get; set; } = [];
        public string AppVersion { get; set; } = "";
        public string RepositoryUrl { get; set; } = "";
    }

    private sealed class WebDisplayMonitor
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public bool IsPrimary { get; set; }

        public int Width { get; set; }

        public int Height { get; set; }
    }

    private sealed class WebMediaHotkeyDefinition
    {
        public string Action { get; set; } = "";

        public string SettingKey { get; set; } = "";

        public string StatusKey { get; set; } = "";

        public string DisplayName { get; set; } = "";

        public string EnabledSettingKey { get; set; } = "";

        public bool IsEnabled { get; set; }
    }

    private sealed class UpdateStatusPayload
    {
        public long Sequence { get; set; }
        public string CurrentVersion { get; set; } = "";
        public bool CanApply { get; set; }
        public bool CanCancel { get; set; }
        public bool CanDownload { get; set; }
        public long? DownloadSizeBytes { get; set; }
        public double? ProgressPercent { get; set; }
        public string? ReasonCode { get; set; }
        public string? ReleaseNotesHtml { get; set; }
        public string? ReleaseNotes { get; set; }
        public bool? NotesComplete { get; set; }
        public bool? IsCumulativeUpdate { get; set; }
        public bool? HasUpdate { get; set; }
        public bool NoticeDismissed { get; set; }
        public bool NoticeIgnored { get; set; }
        public string? NoticeError { get; set; }
        public string State { get; set; } = "";

        public string Message { get; set; } = "";

        public string Version { get; set; } = "";

        public string Url { get; set; } = "";
    }

}
