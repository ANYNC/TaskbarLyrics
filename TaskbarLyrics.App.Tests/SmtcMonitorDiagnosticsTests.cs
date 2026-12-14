using System.Text.Json;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class SmtcMonitorDiagnosticsTests
{
    [Fact]
    public void CreatePayloadsSplitsMetaAndTickWithExtensionAndModuleDiagnostics()
    {
        var capturedUtc = new DateTimeOffset(2026, 12, 14, 11, 15, 51, 613, TimeSpan.Zero);
        var resolvedUtc = new DateTimeOffset(2026, 12, 14, 11, 15, 40, 125, TimeSpan.Zero);
        var diagnostics = new SmtcTimelineDiagnostics(
            CapturedAtUtc: capturedUtc,
            SourceAppUserModelId: "KuGou.exe",
            NormalizedSource: "Kugou",
            ResolvedSource: "Kugou",
            IsPlaying: true,
            RawPosition: TimeSpan.Zero,
            LastUpdatedTimeUtc: DateTimeOffset.MinValue,
            LastUpdateAge: TimeSpan.Zero,
            ExtrapolatedPosition: TimeSpan.Zero,
            SelectedPosition: TimeSpan.FromSeconds(61),
            StrategyName: "KugouPlayerMemoryTimeline",
            Title: "Song",
            Artist: "Artist",
            IsFallbackSnapshot: false)
        {
            TimelineSource = TimelineSourceKind.KugouMemory,
            SmtcTimelineMissing = true
        };

        var lyrics = new LyricPlaybackDiagnostics(
            Source: "Kugou",
            Acquisition: LyricAcquisitionKind.MemoryCache,
            MatchPath: LyricMatchPath.OfficialDirect,
            OfficialFallbackReason: OfficialLyricFallbackReason.None,
            CurrentDuration: TimeSpan.FromSeconds(200),
            FirstMatchDuration: TimeSpan.FromSeconds(200),
            Trigger: LyricLookupTrigger.TrackChanged,
            ResolutionElapsed: TimeSpan.FromMilliseconds(12),
            ResolvedAtUtc: resolvedUtc,
            LookupCount: 1,
            NetworkRetryCount: 0,
            RequestId: "req-1",
            OfficialIdentity: new OfficialTrackIdentity("HASH123", null, "Kugou.Memory"),
            Content: new LyricContentDiagnostics(
                "cand-1",
                LyricPayloadFormat.Krc,
                LyricTimingKind.WordTimed,
                HasTranslation: true,
                QueryVariant: "direct-hash",
                IdentityScore: null,
                TimingProvenance: LyricTimingProvenance.ProviderSupplied,
                IsPureMusic: false))
        {
            ActiveLineIndex = 4,
            TotalLines = 30,
            ActiveLineTimestamp = TimeSpan.FromSeconds(60.2)
        };

        var extension = new PlayerExtensionViewState(
            SettingsSourceId: "Kugou",
            ShowOpenApp: true,
            ShowPlaybackOrder: false,
            ShowFavorite: true,
            OpenAppSupported: true,
            PlaybackOrderSupported: false,
            FavoriteSupported: true,
            CanOpenApp: true,
            CanChangeOrder: false,
            CanToggleFavorite: true,
            MissingFavoriteShortcut: false,
            Order: null,
            OrderPending: false,
            OrderFailed: false,
            Favorite: FavoriteStatus.Unknown,
            FavoritePending: false,
            FavoriteFeedbackKey: null,
            IsFavoriteReadOnly: true);

        var playback = new MonitorPlaybackSnapshot(
            Lyrics: lyrics,
            Track: new TrackInfo("Kugou|Song|Artist", "Song", "Artist", "Album", "Kugou", TimeSpan.FromSeconds(200)),
            SessionRevision: 9,
            NativeTrackId: 105884474,
            ExtensionState: extension,
            ExtensionPanelVisible: false,
            StabilityGateState: "Stable",
            DisplayMode: "Lyrics",
            SkipLyricSearch: false,
            PreferOfficialDirect: true,
            MatchScoreMinimum: 80,
            MatchScorePreferred: 95,
            AppVersion: "1.7.6");

        var module = new PlayerModuleDiagnostics(
            ModuleName: "kugou.dll",
            Status: "Ready",
            Fingerprint: "0x6B113F64/0x2625000",
            HasLyricHashLayout: true);

        var pair = SmtcTimelineMonitorWindow.CreatePayloads(
            diagnostics,
            playback,
            new LyricOffsetDiagnostics(0, 50, 50),
            module,
            officialFailureDetail: "IgnoredWhenNoFallback");

        using var metaDoc = JsonDocument.Parse(JsonSerializer.Serialize(pair.Meta));
        using var tickDoc = JsonDocument.Parse(JsonSerializer.Serialize(pair.Tick));
        var meta = metaDoc.RootElement;
        var tick = tickDoc.RootElement;

        Assert.Equal("1.7.6", meta.GetProperty("appVersion").GetString());
        Assert.Equal("105884474", meta.GetProperty("nativeTrackId").GetString());
        Assert.Equal("HASH123", meta.GetProperty("lyricIdentity").GetString());
        Assert.Equal("Succeeded", meta.GetProperty("officialLookupState").GetString());
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("officialFailureDetail").ValueKind);
        Assert.Equal("ProviderSupplied", meta.GetProperty("lyricTimingProvenance").GetString());
        Assert.Equal("PanelClosed(OnDemand)", meta.GetProperty("favoriteStatus").GetString());
        Assert.Equal("Open(On), Favorite(On)", meta.GetProperty("extensionCapabilities").GetString());
        Assert.Equal("kugou.dll", meta.GetProperty("moduleName").GetString());
        Assert.Equal("0x6B113F64/0x2625000", meta.GetProperty("moduleFingerprint").GetString());
        Assert.True(meta.GetProperty("moduleLyricHashLayout").GetBoolean());
        Assert.Equal("2026-12-14T11:15:40.125Z", meta.GetProperty("lyricResolvedAtUtc").GetString());

        Assert.Equal("KugouMemory", tick.GetProperty("timelineSource").GetString());
        Assert.True(tick.GetProperty("smtcTimelineMissing").GetBoolean());
        Assert.Equal(61050, tick.GetProperty("lyricPositionMs").GetDouble());
        Assert.Equal(4, tick.GetProperty("activeLineIndex").GetInt32());
        Assert.Equal(30, tick.GetProperty("totalLines").GetInt32());
        Assert.Equal(60200, tick.GetProperty("activeLineTimestampMs").GetDouble());
        Assert.Equal("2026-12-14T11:15:51.613Z", tick.GetProperty("capturedAtUtc").GetString());
        Assert.Equal(JsonValueKind.Null, tick.GetProperty("lastUpdatedUtc").ValueKind);
    }

    [Fact]
    public void CreatePayloadsExposesOfficialFailureDetailOnlyWhenFallbackOccurred()
    {
        var diagnostics = new SmtcTimelineDiagnostics(
            CapturedAtUtc: DateTimeOffset.UtcNow,
            SourceAppUserModelId: "QQMusic.exe",
            NormalizedSource: "QQMusic",
            ResolvedSource: "QQMusic",
            IsPlaying: true,
            RawPosition: TimeSpan.FromSeconds(10),
            LastUpdatedTimeUtc: DateTimeOffset.UtcNow,
            LastUpdateAge: TimeSpan.FromMilliseconds(20),
            ExtrapolatedPosition: TimeSpan.FromSeconds(10.02),
            SelectedPosition: TimeSpan.FromSeconds(10.02),
            StrategyName: "CommonExtrapolated",
            Title: "Song",
            Artist: "Artist",
            IsFallbackSnapshot: false)
        {
            TimelineSource = TimelineSourceKind.NativeSmtc
        };

        var lyrics = new LyricPlaybackDiagnostics(
            Source: "QQMusic",
            Acquisition: LyricAcquisitionKind.Remote,
            MatchPath: LyricMatchPath.KeywordSearch,
            OfficialFallbackReason: OfficialLyricFallbackReason.IdentifierUnavailable,
            CurrentDuration: TimeSpan.FromSeconds(180),
            FirstMatchDuration: TimeSpan.FromSeconds(180),
            Trigger: LyricLookupTrigger.TrackChanged,
            ResolutionElapsed: TimeSpan.FromMilliseconds(120),
            ResolvedAtUtc: DateTimeOffset.UtcNow,
            LookupCount: 1,
            NetworkRetryCount: 0,
            RequestId: "req-2",
            OfficialIdentity: null,
            Content: null);

        var playback = new MonitorPlaybackSnapshot(
            Lyrics: lyrics,
            Track: null,
            SessionRevision: 1,
            NativeTrackId: null,
            ExtensionState: null,
            ExtensionPanelVisible: false,
            StabilityGateState: "PendingWeakChange",
            DisplayMode: "Lyrics",
            SkipLyricSearch: false,
            PreferOfficialDirect: true,
            MatchScoreMinimum: 80,
            MatchScorePreferred: 95,
            AppVersion: "1.7.6");

        var pair = SmtcTimelineMonitorWindow.CreatePayloads(
            diagnostics,
            playback,
            default,
            new PlayerModuleDiagnostics("QQMusic.dll", "LayoutMismatch", null, IdSlot: null),
            officialFailureDetail: "QQMusic.LayoutMismatch");

        using var metaDoc = JsonDocument.Parse(JsonSerializer.Serialize(pair.Meta));
        using var tickDoc = JsonDocument.Parse(JsonSerializer.Serialize(pair.Tick));

        Assert.Equal("Fallback(IdentifierUnavailable)", metaDoc.RootElement.GetProperty("officialLookupState").GetString());
        Assert.Equal("QQMusic.LayoutMismatch", metaDoc.RootElement.GetProperty("officialFailureDetail").GetString());
        Assert.Equal("LayoutMismatch", metaDoc.RootElement.GetProperty("moduleStatus").GetString());
        Assert.Equal("PendingWeakChange", tickDoc.RootElement.GetProperty("stabilityGateState").GetString());
    }

    [Fact]
    public void ModuleReadersReportNotProbedBeforeFirstRead()
    {
        var qqReader = new QqMusicCurrentSongReader();
        var qqDiag = qqReader.GetDiagnostics();
        Assert.Equal("QQMusic.dll", qqDiag.ModuleName);
        Assert.Equal("NotProbed", qqDiag.Status);
        Assert.Null(qqDiag.Fingerprint);

        using var kugouTimeline = new KugouPlayerMemoryTimeline();
        var kugouDiag = kugouTimeline.GetDiagnostics();
        Assert.Equal("kugou.dll", kugouDiag.ModuleName);
        Assert.Equal("NotProbed", kugouDiag.Status);
        Assert.Null(kugouDiag.Fingerprint);
    }
}
