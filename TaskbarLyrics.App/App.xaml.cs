using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using TaskbarLyrics.Core.Services;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

public partial class App : System.Windows.Application, IDisposable
{
    private AutomaticUpdateScheduler? _updateScheduler;
    private string? _dismissedUpdateVersion;


    private SettingsStore? _settingsStore;
    private TrayService? _trayService;
    internal NeteasePluginGuide NeteaseGuide { get; } = new();
    private SettingsWindow? _settingsWindow;
    private SpectrumTuningWindow? _spectrumTuningWindow;
    private LyricsWindowHost? _lyricsWindowHost;
    private TrackLyricOffsetStore? _trackLyricOffsetStore;
    private GlobalMediaHotkeyService? _mediaHotkeyService;
    private AppCompositionRoot? _compositionRoot;
    private TaskbarEmbeddingConstraints? _taskbarScaleConstraints;
    private CancellationTokenSource? _activationServerCancellation;
    private SpectrumTuningSettings _spectrumTuningSettings = SpectrumTuningSettings.CreateDefault();
    private int _isDisposed;
    private Stopwatch? _shutdownStopwatch;

    public AppSettings Settings { get; private set; } = new();

    internal AppUpdateService? Updates => _compositionRoot?.Updates;
    internal Task ExitForUpdateAsync() => ExitApplicationAsync();
    public bool IsExiting { get; private set; }
    public bool UserWantsLyricsVisible { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (!SingleInstanceService.EnsureCurrentInstance())
        {
            Environment.Exit(0);
            return;
        }

        base.OnStartup(e);
        Log.EnsureLogsDirectory();
        TaskObserver.Observe(BundledWpfFontService.WarmUpAsync(), "bundled WPF font cache warmup");

        // 初始化 SQLite 别名与纯音乐映射库
        TaskbarLyrics.Core.Database.SongSearchMapDbContext.InitializeDatabase();

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TaskbarLyrics",
            "settings.json");

        _settingsStore = new SettingsStore(settingsPath);
        Settings = _settingsStore.Load();
        if (_settingsStore.LoadFailed && UpdateStartup.AwaitingConfirmation)
        {
            _settingsStore = null;
            Shutdown(1);
            return;
        }
        Text.ApplyPreference(Settings.UiLanguage);
        Settings.FontFamily = AppSettings.NormalizeFontFamily(Settings.FontFamily);
        Settings.FloatingFontFamily = AppSettings.NormalizeFontFamily(Settings.FloatingFontFamily);
        Settings.SpectrumTuning ??= SpectrumTuningSettings.CreateDefault();
        Settings.GlobalMediaHotkeys ??= new GlobalMediaHotkeySettings();
        NativeWindowTheme.SetMode(Settings.ToolWindowTheme);
        _spectrumTuningSettings = Settings.SpectrumTuning.Clone();
        ApplyStartupForegroundColor(Settings);
        Settings.StartWithWindows = StartupService.IsRegistered();
        var startupDisplays = DisplayMonitorService.GetDisplays();
        var startupTargets = LyricsDisplayTargetSelector.Select(
            startupDisplays,
            Settings.LyricsDisplayMode,
            Settings.SelectedDisplayIds);
        var startupConstraints = TaskbarEmbeddingLayoutPolicy.FromDisplays(startupTargets);
        _taskbarScaleConstraints = startupConstraints;
        var migratedPosition = MigrateEmbeddedPosition(Settings, startupTargets);
        if (startupTargets.Count > 0 && NormalizeStartupWindowPresentation(
                Settings,
                startupConstraints,
                out var presentationMessage))
        {
            _settingsStore.Save(Settings);
            Log.Warn(presentationMessage);
        }
        else if (migratedPosition)
        {
            _settingsStore.Save(Settings);
        }

        _compositionRoot = new AppCompositionRoot();
        _trackLyricOffsetStore = new TrackLyricOffsetStore();
        _lyricsWindowHost = new LyricsWindowHost(
            Settings, _trackLyricOffsetStore, _compositionRoot,
            () => Dispatcher.BeginInvoke(OpenSettingsWindow),
            () => ToggleMediaHotkeyAction(MediaHotkeyAction.ToggleTranslation),
            SaveFloatingSize,
            sourceId => Dispatcher.BeginInvoke(() => OpenSettingsWindow("sources", focusCurrentTrack: false, playerSourceId: sourceId)));
        _mediaHotkeyService = new GlobalMediaHotkeyService(ExecuteMediaHotkeyAsync);
        _mediaHotkeyService.Apply(Settings.GlobalMediaHotkeys);

        if (Settings.ShowLyricsOnStartup)
        {
            _lyricsWindowHost.Show();
        }
        UserWantsLyricsVisible = Settings.ShowLyricsOnStartup;

        _lyricsWindowHost.ApplySpectrumTuning(_spectrumTuningSettings);
        _trayService = new TrayService(
            ToggleLyricsWindow,
            () => GetEnabledMediaHotkeyBinding(MediaHotkeyAction.ToggleLyricsVisibility),
            () => ToggleMediaHotkeyAction(MediaHotkeyAction.ToggleTranslation),
            () => GetEnabledMediaHotkeyBinding(MediaHotkeyAction.ToggleTranslation),
            () => ToggleMediaHotkeyAction(MediaHotkeyAction.ToggleWordScanning),
            () => GetEnabledMediaHotkeyBinding(MediaHotkeyAction.ToggleWordScanning),
            ToggleControlPanel,
            () => new TrayToggleState(UserWantsLyricsVisible, Settings.ShowLyricTranslation,
                Settings.EnableWordScanning, Settings.GetEnableControlPanel()),
            SetSpectrumDisplayMode,
            () => Settings.SpectrumDisplayMode,
            () => OpenSettingsWindow("lyricDiagnostics", focusCurrentTrack: false),
            OpenSettingsWindow,
            ExitApplication,
            SetDisplayMode,
            () => Settings.UseFloatingWindow,
            () => GetEnabledMediaHotkeyBinding(MediaHotkeyAction.ToggleDisplayMode));
        StartActivationServer();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        if (UpdateStartup.AwaitingConfirmation)
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                TaskObserver.Observe(ConfirmStartupAsync(), "update startup confirmation")));
        else if (UpdateStartup.RolledBack)
            _trayService.ShowNotification("TaskbarLyrics", Text.T("Update_RolledBack"));
        TaskObserver.Observe(Task.Run(() => TaskbarLyrics.Updates.UpdateMaintenance.Sweep(AppContext.BaseDirectory)), "update cleanup");
        _updateScheduler = new AutomaticUpdateScheduler(RunAutomaticUpdateCheckAsync);
        _updateScheduler.SetEnabled(true);
        if (!Settings.HasSeenGettingStarted)
        {
            OpenSettingsWindow("gettingStarted", focusCurrentTrack: false);
        }
    }

    private async Task ConfirmStartupAsync()
    {
        if (IsExiting) return;
        if (await UpdateStartup.ConfirmAsync())
            _trayService?.ShowNotification("TaskbarLyrics", Text.Format("Update_Installed", UpdateChecker.GetCurrentVersion()),
                onClick: () => OpenSettingsWindow("about", focusCurrentTrack: false));
        else
            await ExitApplicationAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogShutdownStage("OnExit.Begin");
        Dispose();
        base.OnExit(e);
        LogShutdownStage("OnExit.End");
        Log.Diagnostic("SHUTDOWN", $"Stage='Completed' ElapsedMs={_shutdownStopwatch!.ElapsedMilliseconds}");
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        LogShutdownStage("Dispose.Begin");
        _updateScheduler?.Dispose();
        _activationServerCancellation?.Cancel();
        _activationServerCancellation?.Dispose();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        LogShutdownStage("Dispose.ActivationAndEvents.End");
        _settingsStore?.Save(Settings);
        LogShutdownStage("Dispose.SaveSettings.End");
        _spectrumTuningWindow?.Close();
        LogShutdownStage("Dispose.SpectrumWindow.End");
        _mediaHotkeyService?.Dispose();
        LogShutdownStage("Dispose.Hotkeys.End");
        _lyricsWindowHost?.Dispose();
        LogShutdownStage("Dispose.LyricsHost.End");
        _compositionRoot?.Dispose();
        LogShutdownStage("Dispose.CompositionRoot.End");
        _trayService?.Dispose();
        LogShutdownStage("Dispose.Tray.End");
        _trackLyricOffsetStore?.Dispose();
        LogShutdownStage("Dispose.TrackOffsets.End");
        SingleInstanceService.Release();
        GC.SuppressFinalize(this);
        LogShutdownStage("Dispose.End");
    }

    internal void ResetFloatingPositions() => _lyricsWindowHost?.ResetFloatingPositions();

    public bool SaveSettings(AppSettings settings)
    {
        var currentSettings = Settings;
        var nextSettings = settings.Clone();
        // The settings window edits a snapshot that can predate an update check or notice action.
        nextSettings.HasCheckedNeteasePlugins = currentSettings.HasCheckedNeteasePlugins;
        nextSettings.LastUpdateCheckUtc = currentSettings.LastUpdateCheckUtc;
        nextSettings.LastNotifiedUpdateVersion = currentSettings.LastNotifiedUpdateVersion;
        nextSettings.IgnoredUpdateVersion = currentSettings.IgnoredUpdateVersion;
        if (!nextSettings.SpectrumAudioAccessGranted)
        {
            nextSettings.SetLegacySpectrumMode(SpectrumDisplayMode.Disabled);
        }

        nextSettings.SpectrumTuning = Settings.SpectrumTuning.Clone();
        nextSettings.GlobalMediaHotkeys ??= new GlobalMediaHotkeySettings();
        if (!nextSettings.TaskbarXAnchorPercent.HasValue || !nextSettings.TaskbarYAnchorPercent.HasValue)
        {
            MigrateEmbeddedPosition(nextSettings, LyricsDisplayTargetSelector.Select(
                DisplayMonitorService.GetDisplays(), nextSettings.LyricsDisplayMode, nextSettings.SelectedDisplayIds));
        }
        var uiLanguageChanged = !string.Equals(
            currentSettings.UiLanguage, nextSettings.UiLanguage, StringComparison.Ordinal);
        var changes = AppSettingsChangeSet.Create(currentSettings, nextSettings);
        NativeWindowTheme.SetMode(nextSettings.ToolWindowTheme);
        Settings = nextSettings;
        _taskbarScaleConstraints = GetTaskbarScaleConstraints(nextSettings);
        var saved = _settingsStore?.Save(Settings) ?? false;
        if (uiLanguageChanged)
        {
            ApplyUiLanguageChange();
        }

        if (changes.RequiresLyricsWindowApply)
        {
            _lyricsWindowHost?.ApplySettings(Settings);
            if (_settingsWindow is not null)
            {
                TaskObserver.Observe(
                    _settingsWindow.ApplyExternalSettingsAsync(Settings.Clone()),
                    "settings window state update");
            }
        }

        if (changes.GlobalMediaHotkeysChanged)
        {
            _mediaHotkeyService?.Apply(Settings.GlobalMediaHotkeys);
        }

        return saved;
    }

    private void ApplyUiLanguageChange()
    {
        Text.ApplyPreference(Settings.UiLanguage);
        // Let the settings message handler finish before reloading its WebView and the other surfaces.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _settingsWindow?.ReloadForUiLanguage();
            _lyricsWindowHost?.ApplyUiLanguage();
            _spectrumTuningWindow?.ReloadForUiLanguage();
        }), DispatcherPriority.Background);
    }

    private void SaveFloatingSize(FloatingWindowSize size)
    {
        // Resize originates on the lyrics STA; merge only its two fields on the application dispatcher.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsExiting || !Settings.UseFloatingWindow) return;
            if (!SaveSettings(size.ApplyTo(Settings))) Log.Warn("Floating window size could not be saved.");
        }));
    }

    public void PreviewSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _lyricsWindowHost?.PreviewSettings(settings);
    }

    public IReadOnlyDictionary<string, string> GetMediaHotkeyStatuses()
    {
        return _mediaHotkeyService?.GetStatusSnapshot()
            ?? new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["toggleLyricsVisibility"] = Text.T("UI_NotRegistered"),
                ["togglePlayPause"] = Text.T("UI_NotRegistered"),
                ["previousTrack"] = Text.T("UI_NotRegistered"),
                ["nextTrack"] = Text.T("UI_NotRegistered"),
                ["seekBackward"] = Text.T("UI_NotRegistered"),
                ["seekForward"] = Text.T("UI_NotRegistered"),
                ["toggleTranslation"] = Text.T("UI_NotRegistered"),
                ["toggleWordScanning"] = Text.T("UI_NotRegistered")
            };
    }

    private async Task RunAutomaticUpdateCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (Updates?.IsBusy == true) await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
            var result = await UpdateChecker.CheckLatestAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.HasUpdate && !IsUpdateNoticeIgnored(result) &&
                !result.MatchesAvailableVersion(Settings.LastNotifiedUpdateVersion))
            {
                Settings.LastNotifiedUpdateVersion = result.Version;
                _trayService?.ShowNotification(Text.T("UI_TaskbarLyricsUpdateAvailable"),
                    Text.Format("Update_AvailableNotification", result.Version, result.CurrentVersion),
                    onClick: () =>
                    {
                        if (!IsExiting) OpenSettingsWindow("about", focusCurrentTrack: false, updateVersion: result.Version);
                    });
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            Log.Debug($"Automatic update check failed: {ex.GetType().Name}");
        }
        Settings.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
        _settingsStore?.Save(Settings);
    }

    internal bool IsUpdateNoticeIgnored(UpdateCheckResult result) =>
        result.MatchesAvailableVersion(Settings.IgnoredUpdateVersion);

    internal bool IsUpdateNoticeDismissed(UpdateCheckResult result) =>
        result.MatchesAvailableVersion(_dismissedUpdateVersion);

    internal bool SetUpdateNoticePreference(UpdateCheckResult result, bool ignore)
    {
        if (!ignore)
        {
            _dismissedUpdateVersion = result.Version;
            return true;
        }

        var settings = Settings.Clone();
        settings.IgnoredUpdateVersion = result.Version;
        if (_settingsStore?.Save(settings) != true) return false;
        Settings.IgnoredUpdateVersion = settings.IgnoredUpdateVersion;
        return true;
    }
    internal static void ApplyStartupForegroundColor(AppSettings settings)
    {
        ForegroundColorPolicy.ApplyStartup(settings, IsSystemUiUsingLightTheme());
    }

    internal static bool NormalizeStartupWindowPresentation(
        AppSettings settings,
        TaskbarEmbeddingConstraints constraints,
        out string message)
    {
        ArgumentNullException.ThrowIfNull(settings);
        message = string.Empty;
        if (settings.UseFloatingWindow)
        {
            return false;
        }

        var result = TaskbarEmbeddingLayoutPolicy.NormalizeForEmbedding(settings, constraints);
        message = result.Message;
        if (result.CanEmbed)
        {
            return result.Changed;
        }

        settings.UseFloatingWindow = true;
        return true;
    }

    internal static bool ApplySystemThemeForegroundColor(AppSettings settings)
    {
        return ForegroundColorPolicy.ApplySystemTheme(settings, IsSystemUiUsingLightTheme());
    }

    internal static bool IsApplicationUsingLightTheme()
    {
        return ReadLightThemePreference("AppsUseLightTheme");
    }

    internal static bool IsSystemUiUsingLightTheme()
    {
        return ReadLightThemePreference("SystemUsesLightTheme");
    }

    private static bool ReadLightThemePreference(string valueName)
    {
        const string personalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        using var key = Registry.CurrentUser.OpenSubKey(personalizeKey);
        return key?.GetValue(valueName) is not int value || value != 0;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window or UserPreferenceCategory.General)
            QueueTaskbarScaleRefresh();
        if (e.Category is not (UserPreferenceCategory.Color or UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle))
        {
            return;
        }

        NativeWindowTheme.RefreshSystemTheme();

        Dispatcher.BeginInvoke(() =>
        {
            if (ApplySystemThemeForegroundColor(Settings))
            {
                _settingsStore?.Save(Settings);
                _lyricsWindowHost?.ApplySettings(Settings);
                if (_settingsWindow is not null)
                {
                    TaskObserver.Observe(
                        _settingsWindow.ApplyExternalSettingsAsync(Settings.Clone()),
                        "settings window state update");
                }
            }
        });
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => QueueTaskbarScaleRefresh();

    private void QueueTaskbarScaleRefresh()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsExiting || Volatile.Read(ref _isDisposed) != 0) return;
            var constraints = GetTaskbarScaleConstraints(Settings);
            var scale = TaskbarEmbeddingLayoutPolicy.ScaleForTaskbarHeightChange(Settings, _taskbarScaleConstraints, constraints);
            _taskbarScaleConstraints = constraints;
            var scaleChanged = Math.Abs(scale - Settings.LyricsLayoutScalePercent) > 0.001;
            if (scaleChanged)
            {
                // Merge only the embedded scale on the settings owner's dispatcher.
                var adjusted = Settings.Clone();
                adjusted.LyricsLayoutScalePercent = scale;
                if (!SaveSettings(adjusted)) Log.Warn("Taskbar layout scale could not be saved.");
            }
            // Saving an inactive embedded scale does not apply the floating window or refresh settings.
            if (_settingsWindow is not null && (!scaleChanged || Settings.UseFloatingWindow))
            {
                TaskObserver.Observe(_settingsWindow.ApplyExternalSettingsAsync(Settings.Clone()), "taskbar layout bounds update");
            }
        }), DispatcherPriority.ContextIdle);
    }

    private static TaskbarEmbeddingConstraints GetTaskbarScaleConstraints(AppSettings settings) =>
        TaskbarEmbeddingLayoutPolicy.FromDisplays(LyricsDisplayTargetSelector.Select(
            DisplayMonitorService.GetDisplays(), settings.LyricsDisplayMode, settings.SelectedDisplayIds));

    private static bool MigrateEmbeddedPosition(AppSettings settings, IReadOnlyList<DisplayMonitor> targets)
    {
        if (targets.Count == 0 || (settings.TaskbarXAnchorPercent.HasValue && settings.TaskbarYAnchorPercent.HasValue)) return false;
        var display = targets.FirstOrDefault(item => item.IsPrimary) ?? targets[0];
        return EmbeddedTaskbarAnchor.GetEmbeddingBounds(display) is { } bounds &&
            EmbeddedTaskbarPosition.MigrateLegacy(settings, bounds, display.PixelsPerDip);
    }

    private void ToggleLyricsWindow()
    {
        if (_lyricsWindowHost is null)
        {
            return;
        }

        if (UserWantsLyricsVisible)
        {
            UserWantsLyricsVisible = false;
            _lyricsWindowHost.Hide();
        }
        else
        {
            UserWantsLyricsVisible = true;
            _lyricsWindowHost.Show();
        }
    }

    private string GetEnabledMediaHotkeyBinding(MediaHotkeyAction action) =>
        Settings.GlobalMediaHotkeys is { Enabled: true } hotkeys && hotkeys.IsActionEnabled(action)
            ? hotkeys.GetBinding(action)
            : string.Empty;

    private void ToggleControlPanel()
    {
        var next = Settings.Clone();
        if (next.UseFloatingWindow) next.EnableFloatingControlPanel = !next.EnableFloatingControlPanel;
        else next.EnableControlPanel = !next.EnableControlPanel;
        if (!SaveSettings(next)) Log.Warn("Control panel setting could not be saved.");
    }

    internal static AppSettings CreateDisplayModeSettings(AppSettings current, bool useFloatingWindow,
        TaskbarEmbeddingConstraints constraints, out string message)
    {
        var next = current.Clone();
        next.UseFloatingWindow = useFloatingWindow;
        message = string.Empty;
        if (!useFloatingWindow) NormalizeStartupWindowPresentation(next, constraints, out message);
        return next;
    }

    private void SetDisplayMode(bool useFloatingWindow)
    {
        if (IsExiting || Settings.UseFloatingWindow == useFloatingWindow) return;
        var next = CreateDisplayModeSettings(Settings, useFloatingWindow, GetTaskbarScaleConstraints(Settings), out var message);
        if (next.UseFloatingWindow != Settings.UseFloatingWindow && !SaveSettings(next))
            Log.Warn("Display mode could not be saved.");
        if (!string.IsNullOrEmpty(message))
            _trayService?.ShowNotification(Text.T("UI_DisplayMode_23"), message, TrayNotificationIcon.Info);
    }

    private void SetSpectrumDisplayMode(SpectrumDisplayMode mode)
    {
        if (mode != SpectrumDisplayMode.Disabled && !Settings.SpectrumAudioAccessGranted)
        {
            OpenSettingsWindow("lyrics", focusCurrentTrack: false);
            if (_settingsWindow is not null)
            {
                TaskObserver.Observe(
                    _settingsWindow.RequestSpectrumDisplayModeAsync(mode),
                    "spectrum audio access confirmation");
            }

            return;
        }

        Settings.SetLegacySpectrumMode(mode);

        _settingsStore?.Save(Settings);
        _lyricsWindowHost?.ApplySettings(Settings);
        if (_settingsWindow is not null)
        {
            TaskObserver.Observe(
                _settingsWindow.ApplyExternalSettingsAsync(Settings.Clone()),
                "settings window state update");
        }
    }

    public void OpenSmtcTimelineMonitorWindow()
    {
        _lyricsWindowHost?.OpenSmtcTimelineMonitorWindow();
    }

    private void ToggleMediaHotkeyAction(MediaHotkeyAction action)
    {
        TaskObserver.Observe(
            ExecuteMediaHotkeyAsync(action, CancellationToken.None),
            $"hotkey {action}");
    }

    private Task ExecuteMediaHotkeyAsync(MediaHotkeyAction action, CancellationToken cancellationToken)
    {
        if (IsExiting || cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        return Dispatcher.InvokeAsync(
            () => ExecuteMediaHotkeyOnUiThreadAsync(action, cancellationToken),
            DispatcherPriority.Normal,
            cancellationToken).Task.Unwrap();
    }

    private Task ExecuteMediaHotkeyOnUiThreadAsync(MediaHotkeyAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (action == MediaHotkeyAction.ToggleDisplayMode)
        {
            SetDisplayMode(!Settings.UseFloatingWindow);
            return Task.CompletedTask;
        }
        if (action == MediaHotkeyAction.ToggleLyricsVisibility)
        {
            ToggleLyricsWindow();
            return Task.CompletedTask;
        }

        if (action == MediaHotkeyAction.ToggleTranslation)
        {
            var toggled = Settings.Clone();
            toggled.ShowLyricTranslation = !Settings.ShowLyricTranslation;
            SaveSettings(toggled);
            return Task.CompletedTask;
        }

        if (action == MediaHotkeyAction.ToggleWordScanning)
        {
            var toggled = Settings.Clone();
            toggled.EnableWordScanning = !Settings.EnableWordScanning;
            SaveSettings(toggled);
            return Task.CompletedTask;
        }

        return _lyricsWindowHost?.ExecuteMediaHotkeyAsync(action, cancellationToken) ?? Task.CompletedTask;
    }

    public void ShowLyricsWindow()
    {
        if (_lyricsWindowHost is null)
        {
            return;
        }

        UserWantsLyricsVisible = true;
        _lyricsWindowHost.Show();
    }

    public void MarkLyricsHiddenByUser()
    {
        UserWantsLyricsVisible = false;
    }

    public void MarkLyricsVisibleBySystem()
    {
        UserWantsLyricsVisible = true;
    }

    private void OpenSettingsWindow()
    {
        OpenSettingsWindow(pageId: null, focusCurrentTrack: false);
    }

    internal void CheckNeteaseOnFirstPlayback() => Dispatcher.BeginInvoke(() =>
        TaskObserver.Observe(CheckNeteaseOnFirstPlaybackAsync(), "first NetEase playback"));

    private async Task CheckNeteaseOnFirstPlaybackAsync()
    {
        if (IsExiting || !Settings.EnableNetease || Settings.HasCheckedNeteasePlugins) return;
        var environment = await Task.Run(() => BetterNcmEnvironment.Inspect(BetterNcmPaths.Discover()));
        if (IsExiting || _isDisposed != 0) return;
        if (NeteasePluginGuide.TryComplete(Settings, environment, () =>
            _trayService?.TryShowNotification(Text.T("UI_NetEaseCloudMusic"), Text.T("UI_PluginFirstPlayback"),
                TrayNotificationIcon.Info, ShowNeteasePlugins) == true))
            RememberNeteasePluginGuide();
    }

    internal void RememberNeteasePluginGuide()
    {
        if (Settings.HasCheckedNeteasePlugins || IsExiting) return;
        Settings.HasCheckedNeteasePlugins = true;
        if (_settingsStore is { LoadFailed: false } store && !store.Save(Settings))
            Log.Warn("Could not save the NetEase plugin guide state.");
    }

    internal void ShowNeteasePlugins() => Dispatcher.BeginInvoke(() =>
    {
        if (!IsExiting) OpenSettingsWindow("sources", false, managePlugins: true);
    });

    private void OpenSettingsWindow(string? pageId, bool focusCurrentTrack, string? playerSourceId = null,
        string? updateVersion = null, bool managePlugins = false)
    {
        if (_settingsWindow is { IsVisible: true })
        {
            NativeWindowTheme.BringToFront(_settingsWindow);
            if (!string.IsNullOrWhiteSpace(pageId))
            {
                TaskObserver.Observe(
                    _settingsWindow.NavigateToPageAsync(pageId, focusCurrentTrack, playerSourceId, updateVersion, managePlugins),
                    "settings navigation");
            }
            return;
        }

        if (_trackLyricOffsetStore is null || _compositionRoot is null)
        {
            return;
        }

        _settingsWindow = new SettingsWindow(
            Settings.Clone(),
            _trackLyricOffsetStore,
            () => _lyricsWindowHost?.GetCurrentTrackLyricsContextAsync()
                ?? Task.FromResult<CurrentTrackLyricsContext?>(null),
            () => _compositionRoot.CreateLyricDiagnosticRunner(Settings),
            (track, resolved, cancellationToken) => _lyricsWindowHost?.TryApplyResolvedLyricsAsync(
                track,
                resolved,
                cancellationToken) ?? Task.FromResult(false),
            (track, resolved, cancellationToken) => _compositionRoot.RememberResolvedLyricsAsync(
                track,
                resolved,
                cancellationToken).AsTask(),
            _compositionRoot.ClearLyricCache,
            _compositionRoot.PlayerExtensions);
        _settingsWindow.Closed += SettingsWindow_Closed;
        NativeWindowTheme.BringToFront(_settingsWindow);
        if (!string.IsNullOrWhiteSpace(pageId))
        {
            TaskObserver.Observe(
                _settingsWindow.NavigateToPageAsync(pageId, focusCurrentTrack, playerSourceId, updateVersion, managePlugins),
                "settings navigation");
        }
    }

    private void StartActivationServer()
    {
        _activationServerCancellation = new CancellationTokenSource();
        var activationTask = Task.Run(() => SingleInstanceService.ListenForActivationAsync(
            () => Dispatcher.InvokeAsync(OpenSettingsWindow).Task,
            _activationServerCancellation.Token));
        TaskObserver.Observe(activationTask, "single-instance activation listener");
    }

    private void SettingsWindow_Closed(object? sender, EventArgs e)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= SettingsWindow_Closed;
            _settingsWindow = null;
        }
    }

    public void OpenSpectrumTuningWindow()
    {
        if (!Settings.SpectrumAudioAccessGranted)
        {
            SetSpectrumDisplayMode(SpectrumDisplayMode.PureMusicOrNoLyrics);
            return;
        }

        if (Settings.SpectrumDisplayMode == SpectrumDisplayMode.Disabled)
        {
            SetSpectrumDisplayMode(SpectrumDisplayMode.PureMusicOrNoLyrics);
        }

        if (_spectrumTuningWindow is { IsVisible: true })
        {
            _lyricsWindowHost?.SetSpectrumPreviewEnabled(true);
            NativeWindowTheme.BringToFront(_spectrumTuningWindow);
            return;
        }

        _lyricsWindowHost?.SetSpectrumPreviewEnabled(true);
        _spectrumTuningWindow = new SpectrumTuningWindow(_spectrumTuningSettings, ApplySpectrumTuning);
        _spectrumTuningWindow.Closed += SpectrumTuningWindow_Closed;
        NativeWindowTheme.BringToFront(_spectrumTuningWindow);
    }

    private void ApplySpectrumTuning(SpectrumTuningSettings settings)
    {
        _spectrumTuningSettings = settings.Clone();
        Settings.SpectrumTuning = _spectrumTuningSettings.Clone();
        _settingsStore?.Save(Settings);
        _lyricsWindowHost?.ApplySpectrumTuning(_spectrumTuningSettings);
    }

    private void SpectrumTuningWindow_Closed(object? sender, EventArgs e)
    {
        _lyricsWindowHost?.SetSpectrumPreviewEnabled(false);
        if (_spectrumTuningWindow is not null)
        {
            _spectrumTuningWindow.Closed -= SpectrumTuningWindow_Closed;
            _spectrumTuningWindow = null;
        }
    }

    public void RetrySpectrumCapture()
    {
        _lyricsWindowHost?.RetrySpectrumCapture();
    }

    private void ExitApplication()
    {
        TaskObserver.Observe(ExitApplicationAsync(), "application shutdown");
    }

    private async Task ExitApplicationAsync()
    {
        if (IsExiting)
        {
            return;
        }

        IsExiting = true;
        LogShutdownStage("ExitRequested");
        Log.Debug($"[SHUTDOWN] Floating={Settings.UseFloatingWindow} SettingsVisible={_settingsWindow?.IsVisible == true}");
        if (_mediaHotkeyService is not null)
        {
            LogShutdownStage("Hotkeys.Stop.Begin");
            await _mediaHotkeyService.StopAsync(TimeSpan.FromSeconds(1));
            LogShutdownStage("Hotkeys.Stop.End");
        }

        LogShutdownStage("LyricsHost.Close.Begin");
        if (_lyricsWindowHost is not null) await _lyricsWindowHost.CloseAsync();
        LogShutdownStage("LyricsHost.Close.End");
        LogShutdownStage("Shutdown.Request");
        Shutdown();
        LogShutdownStage("Shutdown.Return");
    }

    private void LogShutdownStage(string stage)
    {
        _shutdownStopwatch ??= Stopwatch.StartNew();
        Log.Debug($"[SHUTDOWN] Scope='App' Stage='{stage}' ElapsedMs={_shutdownStopwatch.ElapsedMilliseconds} ThreadId={Environment.CurrentManagedThreadId}");
    }
}
