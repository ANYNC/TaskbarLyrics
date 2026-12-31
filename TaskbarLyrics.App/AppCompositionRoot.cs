using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;

namespace TaskbarLyrics.App;

internal sealed record MusicSessionServices(
    IMusicSessionProvider SessionProvider,
    IMediaPlaybackController PlaybackController,
    IPlayerRecognitionController PlayerRecognitionController,
    PlayerExtensionController? PlayerExtensions = null);

internal interface IAppCompositionRoot : IDisposable
{
    FloatingWindowPlacement CreateFloatingWindowPlacement(System.Windows.Window window);
    MusicSessionServices CreateMusicSessionServices();
    PlayerExtensionRegistry PlayerExtensions => PlayerExtensionRegistry.Empty;

    LyricSyncService CreateLyricSyncService(
        AppSettings settings,
        TrackLyricOffsetStore trackLyricOffsetStore,
        IMusicSessionProvider musicSessionProvider);

    LyricDiagnosticRunner CreateLyricDiagnosticRunner();
    LyricDiagnosticRunner CreateLyricDiagnosticRunner(AppSettings settings);

    ValueTask<ResolvedLyricCacheStoreResult> RememberResolvedLyricsAsync(
        TrackInfo track,
        ResolvedLyrics resolvedLyrics,
        CancellationToken cancellationToken);

    void ClearLyricCache();

    LocalMediaCoverProvider? CreateLocalMediaCoverProvider(AppSettings settings);

    IReadOnlyCollection<string> GetEnabledPlayerSources(AppSettings settings);
}

internal sealed class AppCompositionRoot : IAppCompositionRoot
{
    internal static BetterNcmSetup CreatePluginSetup() => new();

    internal static PlayerExtensionRegistry BuiltInPlayerExtensions { get; } = new([
        new NeteasePlayerExtensionAdapter(),
        new KugouPlayerExtensionAdapter(),
        new QqMusicPlayerExtensionAdapter()
    ]);
    public PlayerExtensionRegistry PlayerExtensions { get; } = BuiltInPlayerExtensions;
    public AppUpdateService Updates { get; } = new();
    private readonly Lazy<FloatingWindowPositionStore> _floatingWindowPositions = new(() => new FloatingWindowPositionStore(
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TaskbarLyrics", "floating-window-positions.json")));

    public FloatingWindowPlacement CreateFloatingWindowPlacement(System.Windows.Window window) => new(window, _floatingWindowPositions.Value);
    private readonly SqliteLyricCache _lyricCache = SqliteLyricCache.CreateDefault();
    private readonly IResolvedLyricCache _resolvedLyricCache;
    private readonly Action? _clearPipelineCache;

    public AppCompositionRoot()
    {
        _resolvedLyricCache = _lyricCache;
    }

    internal AppCompositionRoot(
        IResolvedLyricCache resolvedLyricCache,
        Action? clearPipelineCache = null)
    {
        _resolvedLyricCache = resolvedLyricCache ??
            throw new ArgumentNullException(nameof(resolvedLyricCache));
        _clearPipelineCache = clearPipelineCache;
    }

    public MusicSessionServices CreateMusicSessionServices()
    {
        var provider = new SmtcMusicSessionProvider();
        return new MusicSessionServices(provider, provider, provider, new PlayerExtensionController(PlayerExtensions, provider));
    }

    public LyricSyncService CreateLyricSyncService(
        AppSettings settings,
        TrackLyricOffsetStore trackLyricOffsetStore,
        IMusicSessionProvider musicSessionProvider)
    {
        var coordinator = CreateLyricResolutionCoordinator(settings, SqliteLyricCache.Pipeline, _resolvedLyricCache,
            musicSessionProvider is SmtcMusicSessionProvider smtc ? smtc.ReadOfficialLyricSongIdAsync : null);
        return new LyricSyncService(
            coordinator,
            sourceApp => TimeSpan.FromMilliseconds(settings.GetPlayerLyricOffsetMilliseconds(sourceApp)),
            (track, lyricSource) => TimeSpan.FromMilliseconds(
                trackLyricOffsetStore.GetOffsetMilliseconds(track, lyricSource)));
    }

    internal static LyricResolutionCoordinator CreateLyricResolutionCoordinator(
        AppSettings settings,
        ILyricPipelineCache cache,
        IResolvedLyricCache? resolvedLyricCache = null,
        Func<TrackInfo, CancellationToken, Task<OfficialTrackIdentity?>>? officialSongIdReader = null)
    {
        var minimumMatchScore = settings.GetLyricMatchScoreThreshold();
        var immediateAcceptanceScore = settings.GetLyricMatchPreferredScoreThreshold();
        var localProvider = settings.EnableLocalLyrics && settings.LocalMusicFolders.Count > 0
            ? new LocalLyricProvider(settings.LocalMusicFolders, minimumMatchScore, immediateAcceptanceScore)
            : null;
        return new LyricResolutionCoordinator(
            CreateOnlineLyricSources(),
            [new LyricifyPayloadDecoder()],
            [new LyricifyPayloadParser()],
            cache,
            localProvider: localProvider,
            resolvedLyricCache: resolvedLyricCache,
            sourceSelectionResolver: track => settings.GetLyricSourceSelection(track.SourceApp),
            minimumAcceptedMatchScore: minimumMatchScore,
            immediateAcceptanceScore: immediateAcceptanceScore,
            officialSongIdReader: officialSongIdReader);
    }

    public LyricDiagnosticRunner CreateLyricDiagnosticRunner() =>
        new(
            CreateOnlineLyricSources(),
            [new LyricifyPayloadDecoder()],
            [new LyricifyPayloadParser()]);

    public LyricDiagnosticRunner CreateLyricDiagnosticRunner(AppSettings settings) =>
        new(
            CreateOnlineLyricSources(),
            [new LyricifyPayloadDecoder()],
            [new LyricifyPayloadParser()],
            sourceSelectionResolver: track => settings.GetLyricSourceSelection(track.SourceApp),
            minimumAcceptedMatchScore: settings.GetLyricMatchScoreThreshold(),
            immediateAcceptanceScore: settings.GetLyricMatchPreferredScoreThreshold());

    private static ILyricSource[] CreateOnlineLyricSources() =>
        [new QqMusicLyricSource(), new QqMusicV2LyricSource(), new KugouLyricSource(),
         new NeteaseLyricSource(), new LrcLibLyricSource()];

    public async ValueTask<ResolvedLyricCacheStoreResult> RememberResolvedLyricsAsync(
        TrackInfo track,
        ResolvedLyrics resolvedLyrics,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _resolvedLyricCache.PrepareAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return _resolvedLyricCache is IContextualResolvedLyricCache contextual
            ? contextual.StoreWithResult(track, resolvedLyrics, LyricSourceSelection.ManualCacheContext)
            : _resolvedLyricCache.StoreWithResult(track, resolvedLyrics);
    }

    public void ClearLyricCache()
    {
        _clearPipelineCache?.Invoke();
        _resolvedLyricCache.Clear();
    }

    public void Dispose()
    {
        Updates.Dispose();
        if (!ReferenceEquals(_resolvedLyricCache, _lyricCache) && _resolvedLyricCache is IDisposable disposable)
        {
            disposable.Dispose();
        }
        _lyricCache.Dispose();
    }

    public LocalMediaCoverProvider? CreateLocalMediaCoverProvider(AppSettings settings)
    {
        return settings.EnableLocalLyrics && settings.LocalMusicFolders.Count > 0
            ? new LocalMediaCoverProvider(settings.LocalMusicFolders)
            : null;
    }

    public IReadOnlyCollection<string> GetEnabledPlayerSources(AppSettings settings)
    {
        var sources = new List<string>();
        if (settings.EnableQQMusic) sources.Add("QQMusic");
        if (settings.EnableNetease) sources.Add("Netease");
        if (settings.EnableKugou) sources.Add("Kugou");
        if (settings.EnableSpotify) sources.Add("Spotify");
        var overridden = settings.CustomPlayerSources.Select(source => PlayerSourceIdentity.NormalizeAdditional(source.SourceAppUserModelId))
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (settings.EnableAppleMusic && !overridden.Contains("AppleMusic")) sources.Add("AppleMusic");
        if (settings.EnableSodaMusic && !overridden.Contains("SodaMusic")) sources.Add("SodaMusic");
        if (settings.EnableFoobar2000 && !overridden.Contains("Foobar2000")) sources.Add("Foobar2000");
        if (settings.EnableBrowser) sources.Add("Browser");
        sources.AddRange(settings.CustomPlayerSources.Where(source => source.Enabled)
            .Select(source => source.SourceAppUserModelId));
        return sources;
    }
}
