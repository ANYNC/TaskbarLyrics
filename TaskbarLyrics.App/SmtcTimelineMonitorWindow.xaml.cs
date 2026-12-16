using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

internal readonly record struct MonitorPlaybackSnapshot(
    LyricPlaybackDiagnostics Lyrics,
    TrackInfo? Track,
    long? SessionRevision,
    uint? NativeTrackId,
    PlayerExtensionViewState? ExtensionState,
    bool ExtensionPanelVisible,
    string StabilityGateState,
    string DisplayMode,
    bool SkipLyricSearch,
    bool? PreferOfficialDirect,
    int MatchScoreMinimum,
    int MatchScorePreferred,
    string AppVersion);

internal sealed record SmtcMonitorPayloadPair(object Meta, object Tick);

public partial class SmtcTimelineMonitorWindow : Window
{
    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SmtcMusicSessionProvider _provider;
    private readonly Func<MonitorPlaybackSnapshot> _getPlayback;
    private readonly DispatcherTimer _timer;
    private bool _isWebReady;
    private bool _isClosed;
    private string? _lastMetaJson;
    private bool _hadDiagnostics;

    internal SmtcTimelineMonitorWindow(
        SmtcMusicSessionProvider provider,
        Func<MonitorPlaybackSnapshot> getPlayback)
    {
        InitializeComponent();
        AppIconProvider.ApplyWindowIcon(this);
        _provider = provider;
        _getPlayback = getPlayback;
        ApplyWindowTheme();

        WindowStartupLocation = WindowStartupLocation.Manual;
        var work = SystemParameters.WorkArea;
        Height = Math.Min(Height, work.Height - 2);
        Width = Math.Min(Width, work.Width - 2);
        Left = work.Left + 1;
        Top = Math.Max(work.Top, work.Bottom - Height - 1);

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _timer.Tick += (_, _) => PushDiagnostics();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
        NativeWindowTheme.ThemeChanged += OnWindowThemeChanged;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        NativeWindowTheme.AttachFramelessWindowChrome(this);
        ApplyWindowTheme();
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        TaskObserver.Observe(InitializeWebViewAndStartTimerAsync(), "SMTC timeline monitor initialization");
    }

    private async Task InitializeWebViewAndStartTimerAsync()
    {
        await InitializeWebViewAsync();
        if (!_isClosed)
        {
            _timer.Start();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        NativeWindowTheme.ThemeChanged -= OnWindowThemeChanged;
        _timer.Stop();

        if (MonitorWebView.CoreWebView2 is not null)
        {
            MonitorWebView.CoreWebView2.WebMessageReceived -= WebMessageReceived;
            MonitorWebView.CoreWebView2.Navigate("about:blank");
        }

        MonitorWebView.Dispose();
    }

    private async Task InitializeWebViewAsync()
    {
        if (_isWebReady || _isClosed)
        {
            return;
        }

        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TaskbarLyrics",
            "WebView2",
            "SmtcMonitor");
        var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        if (_isClosed)
        {
            return;
        }

        try
        {
            await MonitorWebView.EnsureCoreWebView2Async(environment);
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

        var core = MonitorWebView.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsBuiltInErrorPageEnabled = false;
        core.WebMessageReceived += WebMessageReceived;

        await core.AddScriptToExecuteOnDocumentCreatedAsync(Text.CreateWebBootstrap());
        if (_isClosed) return;

        var htmlPath = Path.Combine(AppContext.BaseDirectory, "Web", "SmtcMonitor", "index.html");
        MonitorWebView.Source = new Uri(htmlPath);
        _isWebReady = true;
    }

    internal void ReloadForUiLanguage()
    {
        TaskObserver.Observe(ReloadForUiLanguageAsync(), "SMTC monitor language reload");
    }

    private async Task ReloadForUiLanguageAsync()
    {
        if (_isClosed || MonitorWebView.CoreWebView2 is null)
        {
            return;
        }

        await MonitorWebView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(Text.CreateWebBootstrap());
        if (!_isClosed)
        {
            _lastMetaJson = null;
            MonitorWebView.CoreWebView2.Reload();
        }
    }

    internal static SmtcMonitorPayloadPair CreatePayloads(
        SmtcTimelineDiagnostics diagnostics,
        MonitorPlaybackSnapshot playback,
        LyricOffsetDiagnostics offsets,
        PlayerModuleDiagnostics? module,
        string? officialFailureDetail)
    {
        var drift = diagnostics.ExtrapolatedPosition - diagnostics.RawPosition;
        var lyric = playback.Lyrics;
        var nativeId = lyric.OfficialIdentity?.NativeId ??
            playback.NativeTrackId?.ToString(CultureInfo.InvariantCulture) ??
            playback.Track?.SongId;
        var identitySource = lyric.OfficialIdentity?.Source ??
            (playback.NativeTrackId.HasValue && diagnostics.ResolvedSource == "Kugou" ? "Kugou.Timeline" :
            playback.Track?.SongId is not null ? "SMTC" : null);

        var extension = playback.ExtensionState;
        var extensionCapabilities = BuildExtensionCapabilities(extension);
        var favoriteStatus = FormatFavoriteStatus(extension, playback.ExtensionPanelVisible);
        var playbackOrder = extension?.PlaybackOrderSupported == true
            ? extension.Order?.ToString() ?? "Unknown"
            : "Unsupported";
        var officialLookupState = FormatOfficialLookupState(lyric, playback.PreferOfficialDirect);
        var officialDetail = lyric.OfficialFallbackReason != OfficialLyricFallbackReason.None
            ? officialFailureDetail
            : null;
        var durationDeltaMs = lyric.FirstMatchDuration is { } first && playback.Track is { Duration: var current } &&
            first > TimeSpan.Zero && current > TimeSpan.Zero
            ? (double?)(current - first).TotalMilliseconds
            : null;

        var meta = new
        {
            appVersion = playback.AppVersion,
            title = diagnostics.Title,
            artist = diagnostics.Artist,
            album = playback.Track?.Album ?? string.Empty,
            sourceAppUserModelId = diagnostics.SourceAppUserModelId,
            normalizedSource = diagnostics.NormalizedSource,
            resolvedSource = diagnostics.ResolvedSource,
            sessionRevision = playback.SessionRevision,
            displayMode = playback.DisplayMode,
            skipLyricSearch = playback.SkipLyricSearch,
            preferOfficialDirect = playback.PreferOfficialDirect,
            matchScoreMinimum = playback.MatchScoreMinimum,
            matchScorePreferred = playback.MatchScorePreferred,
            lyricSource = lyric.Source,
            lyricAcquisition = lyric.Acquisition.ToString(),
            lyricMatchPath = lyric.MatchPath.ToString(),
            lyricOfficialFallback = lyric.OfficialFallbackReason.ToString(),
            lyricLookupTrigger = lyric.Trigger.ToString(),
            lyricResolutionElapsedMs = lyric.ResolutionElapsed?.TotalMilliseconds,
            lyricResolvedAtLocal = FormatLocalTime(lyric.ResolvedAtUtc),
            lyricResolvedAtUtc = FormatIsoUtc(lyric.ResolvedAtUtc),
            lyricLookupCount = lyric.LookupCount,
            lyricRetryCount = lyric.NetworkRetryCount,
            lyricRequestId = lyric.RequestId,
            nativeTrackId = nativeId,
            lyricIdentity = lyric.OfficialIdentity?.LyricId,
            identitySource,
            officialLookupState,
            officialFailureDetail = officialDetail,
            lyricCandidateId = lyric.Content?.CandidateId,
            lyricQueryVariant = lyric.Content?.QueryVariant,
            lyricFormat = lyric.Content?.Format.ToString(),
            lyricTiming = lyric.Content?.Timing.ToString(),
            lyricTimingProvenance = lyric.Content?.TimingProvenance.ToString(),
            lyricIsPureMusic = lyric.Content?.IsPureMusic ?? false,
            lyricTranslation = lyric.Content?.HasTranslation,
            lyricScore = lyric.Content?.IdentityScore,
            firstMatchDurationMs = lyric.FirstMatchDuration?.TotalMilliseconds,
            durationDeltaMs,
            playerOffsetMs = offsets.PlayerOffsetMilliseconds,
            trackOffsetMs = offsets.TrackOffsetMilliseconds,
            effectiveOffsetMs = offsets.EffectiveOffsetMilliseconds,
            extensionEnabled = extension?.IsVisible ?? false,
            extensionCapabilities,
            playbackOrder,
            favoriteStatus,
            moduleName = module?.ModuleName,
            moduleStatus = module?.Status,
            moduleFingerprint = module?.Fingerprint,
            moduleLyricHashLayout = module?.HasLyricHashLayout,
            moduleIdSlot = module?.IdSlot
        };

        var tick = new
        {
            capturedAtLocal = FormatLocalTime(diagnostics.CapturedAtUtc),
            capturedAtUtc = FormatIsoUtc(diagnostics.CapturedAtUtc),
            lastUpdatedLocal = FormatLocalTime(diagnostics.LastUpdatedTimeUtc),
            lastUpdatedUtc = FormatIsoUtc(diagnostics.LastUpdatedTimeUtc),
            isPlaying = diagnostics.IsPlaying,
            isFallback = diagnostics.IsFallbackSnapshot,
            stabilityGateState = playback.StabilityGateState,
            timelineSource = ResolveTimelineSource(diagnostics),
            smtcTimelineMissing = diagnostics.SmtcTimelineMissing,
            strategy = diagnostics.StrategyName,
            rawMs = diagnostics.RawPosition.TotalMilliseconds,
            extrapolatedMs = diagnostics.ExtrapolatedPosition.TotalMilliseconds,
            driftMs = drift.TotalMilliseconds,
            selectedMs = diagnostics.SelectedPosition.TotalMilliseconds,
            lyricPositionMs = diagnostics.SelectedPosition.TotalMilliseconds + offsets.EffectiveOffsetMilliseconds,
            lastUpdateAgeMs = diagnostics.LastUpdateAge.TotalMilliseconds,
            durationMs = playback.Track?.Duration.TotalMilliseconds,
            activeLineIndex = lyric.ActiveLineIndex,
            totalLines = lyric.TotalLines,
            activeLineTimestampMs = lyric.ActiveLineTimestamp?.TotalMilliseconds
        };

        return new SmtcMonitorPayloadPair(meta, tick);
    }

    private void PushDiagnostics(bool forceFull = false)
    {
        if (!_isWebReady || MonitorWebView.CoreWebView2 is null)
        {
            return;
        }

        var diagnostics = _provider.GetLastTimelineDiagnostics();
        if (diagnostics is null)
        {
            if (_hadDiagnostics || forceFull)
            {
                _hadDiagnostics = false;
                _lastMetaJson = null;
                DispatchToWeb("setData", null, "SMTC timeline monitor update");
            }
            return;
        }

        var playback = _getPlayback();
        var offsets = _provider.GetCurrentLyricOffsets();
        var module = _provider.GetModuleDiagnostics(diagnostics.ResolvedSource);
        var payloads = CreatePayloads(
            diagnostics,
            playback,
            offsets,
            module,
            _provider.LastOfficialFailureDetail);

        var metaJson = JsonSerializer.Serialize(payloads.Meta, CompactJsonOptions);
        if (forceFull || !_hadDiagnostics || !string.Equals(metaJson, _lastMetaJson, StringComparison.Ordinal))
        {
            _lastMetaJson = metaJson;
            _hadDiagnostics = true;
            DispatchToWeb("setMeta", payloads.Meta, "SMTC timeline monitor metadata update");
        }

        DispatchToWeb("setTick", payloads.Tick, "SMTC timeline monitor tick update");
    }

    private static string ResolveTimelineSource(SmtcTimelineDiagnostics diagnostics)
    {
        if (diagnostics.TimelineSource != TimelineSourceKind.None)
        {
            return diagnostics.TimelineSource.ToString();
        }

        return diagnostics.StrategyName switch
        {
            "KugouPlayerMemoryTimeline" => nameof(TimelineSourceKind.KugouMemory),
            "KugouLocalFileTimeline" => nameof(TimelineSourceKind.KugouLocalFile),
            _ => diagnostics.IsFallbackSnapshot ? nameof(TimelineSourceKind.None) : nameof(TimelineSourceKind.NativeSmtc)
        };
    }

    private static string FormatOfficialLookupState(LyricPlaybackDiagnostics lyric, bool? preferOfficialDirect)
    {
        if (lyric.MatchPath == LyricMatchPath.OfficialDirect)
        {
            return "Succeeded";
        }

        if (lyric.OfficialFallbackReason != OfficialLyricFallbackReason.None)
        {
            return $"Fallback({lyric.OfficialFallbackReason})";
        }

        if (preferOfficialDirect == false)
        {
            return "Disabled";
        }

        return preferOfficialDirect == true ? "NotTriggered" : "NotApplicable";
    }

    private static string BuildExtensionCapabilities(PlayerExtensionViewState? state)
    {
        if (state is null || state.SettingsSourceId is null)
        {
            return "None";
        }

        var items = new List<string>(3);
        if (state.OpenAppSupported) items.Add(state.ShowOpenApp ? "Open(On)" : "Open(Off)");
        if (state.PlaybackOrderSupported) items.Add(state.ShowPlaybackOrder ? "Order(On)" : "Order(Off)");
        if (state.FavoriteSupported) items.Add(state.ShowFavorite ? "Favorite(On)" : "Favorite(Off)");
        return items.Count == 0 ? "None" : string.Join(", ", items);
    }

    private static string FormatFavoriteStatus(PlayerExtensionViewState? state, bool panelVisible)
    {
        if (state is null || !state.FavoriteSupported)
        {
            return "Unsupported";
        }

        if (!state.ShowFavorite)
        {
            return "Disabled";
        }

        if (state.FavoritePending)
        {
            return "Pending";
        }

        if (!panelVisible && state.Favorite == FavoriteStatus.Unknown)
        {
            return "PanelClosed(OnDemand)";
        }

        var suffix = state.IsFavoriteReadOnly ? " (ReadOnly)" : string.Empty;
        return state.Favorite + suffix;
    }

    private static string? FormatLocalTime(DateTimeOffset? value)
    {
        if (value is not { } timestamp || timestamp <= DateTimeOffset.UnixEpoch)
        {
            return null;
        }

        return timestamp.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    private static string? FormatIsoUtc(DateTimeOffset? value)
    {
        if (value is not { } timestamp || timestamp <= DateTimeOffset.UnixEpoch)
        {
            return null;
        }

        return timestamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    }

    private void WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var messageJson = e.TryGetWebMessageAsString();
        if (string.IsNullOrWhiteSpace(messageJson))
        {
            messageJson = e.WebMessageAsJson;
        }

        var message = WebViewMessageRouter.Parse(messageJson);
        if (message is null)
        {
            Log.Diagnostic("SMTC-WEB", "MessageRejected Reason='InvalidV1Envelope'");
            return;
        }

        if (!IsKnownMessageType(message.Type))
        {
            Log.Diagnostic("SMTC-WEB", "MessageRejected Reason='UnknownType'");
            return;
        }

        if (message.Payload is not { ValueKind: JsonValueKind.Object } payload)
        {
            Log.Diagnostic("SMTC-WEB", "MessageRejected Reason='PayloadNotObject'");
            return;
        }

        switch (message.Type)
        {
            case "ready":
                _lastMetaJson = null;
                PushDiagnostics(forceFull: true);
                DispatchToWeb("setTopmost", Topmost, "SMTC timeline monitor topmost update");
                break;
            case "copy":
                HandleCopyRequest(payload);
                break;
            case "toggleTopmost":
                Topmost = !Topmost;
                DispatchToWeb("setTopmost", Topmost, "SMTC timeline monitor topmost update");
                break;
            case "pause":
                _timer.Stop();
                DispatchToWeb("setPaused", true, "SMTC timeline monitor pause update");
                break;
            case "resume":
                _timer.Start();
                DispatchToWeb("setPaused", false, "SMTC timeline monitor resume update");
                PushDiagnostics(forceFull: true);
                break;
            case "windowDrag":
                NativeWindowInteraction.BeginDrag(this);
                break;
            case "windowResizeStart":
                if (TryReadResizeEdge(payload, out var edge))
                {
                    NativeWindowInteraction.BeginResize(this, edge);
                }
                else
                {
                    Log.Diagnostic("SMTC-WEB", "MessageRejected Reason='InvalidResizeEdge'");
                }
                break;
            case "windowMinimize":
                WindowState = WindowState.Minimized;
                break;
            case "windowClose":
                Close();
                break;
        }
    }

    private void HandleCopyRequest(JsonElement payload)
    {
        if (!payload.TryGetProperty("text", out var textElement) ||
            textElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(textElement.GetString()))
        {
            Log.Diagnostic("SMTC-WEB", "CopyFailed Reason='InvalidTextPayload'");
            DispatchToWeb("copyResult", new { success = false, message = Text.T("UI_NoDiagnosticDataToCopy") }, "SMTC copy result");
            return;
        }

        try
        {
            System.Windows.Clipboard.SetText(textElement.GetString()!);
            DispatchToWeb("copyResult", new { success = true }, "SMTC copy result");
        }
        catch (Exception exception)
        {
            Log.Diagnostic(
                "SMTC-WEB",
                $"CopyFailed Reason='ClipboardException' Exception='{exception.GetType().Name}' HResult=0x{exception.HResult:X8}");
            DispatchToWeb("copyResult", new { success = false, message = Text.T("UI_CopyFailedPleaseRetry") }, "SMTC copy result");
        }
    }

    private void DispatchToWeb(string type, object? payload, string operation)
    {
        if (!_isWebReady || MonitorWebView.CoreWebView2 is null)
        {
            return;
        }

        TaskObserver.Observe(
            MonitorWebView.ExecuteScriptAsync(
                WebViewMessageScriptFactory.Dispatch("smtcMonitor", type, payload)),
            operation);
    }

    private static bool IsKnownMessageType(string? type)
    {
        return type is "ready" or
            "copy" or
            "toggleTopmost" or
            "pause" or
            "resume" or
            "windowDrag" or
            "windowResizeStart" or
            "windowMinimize" or
            "windowClose";
    }

    private static bool TryReadResizeEdge(JsonElement payload, out string edge)
    {
        edge = string.Empty;
        if (!payload.TryGetProperty("edge", out var edgeElement) ||
            edgeElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        edge = edgeElement.GetString() ?? string.Empty;
        return edge is "left" or
            "right" or
            "top" or
            "topLeft" or
            "topRight" or
            "bottom" or
            "bottomLeft" or
            "bottomRight";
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
        NativeWindowTheme.Apply(this, MonitorWebView);
    }
}
