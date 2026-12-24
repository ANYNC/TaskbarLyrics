using TaskbarLyrics.Core.Abstractions;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.Core.Tests;

public sealed class LyricDiagnosticRunnerTests
{
    [Fact]
    public async Task RunAsyncWaitsForEverySourceAndSelectsTheHighestTrustResult()
    {
        var track = CreateTrack();
        var delays = new Dictionary<LyricProviderId, int>
        {
            [KnownLyricProviders.QQMusic] = 120,
            [KnownLyricProviders.QQMusicV2] = 20,
            [KnownLyricProviders.Kugou] = 15,
            [KnownLyricProviders.Netease] = 35,
            [KnownLyricProviders.LrcLib] = 5
        };
        var sources = KnownLyricProviders.OnlineTrustOrder
            .Select(providerId => CreateSuccessfulSource(providerId, delays[providerId]))
            .ToArray();

        var runner = CreateRunner(sources);

        var report = await runner.RunAsync(track);

        Assert.Null(report.Error);
        Assert.Equal(
            KnownLyricProviders.OnlineTrustOrder.Select(providerId => providerId.Value),
            report.Providers.Select(provider => provider.ProviderId));
        Assert.All(report.Providers, provider =>
        {
            Assert.Equal(LyricSourceTerminalState.Succeeded, provider.State);
            Assert.NotEmpty(provider.Candidates);
        });
        Assert.All(sources, source => Assert.Equal(1, source.SearchCalls));
        Assert.Equal(KnownLyricProviders.QQMusic.Value, report.Selection!.ProviderId);
        Assert.Equal("QQMusic-candidate", report.Selection.CandidateId);
        Assert.True(report.Providers.Single(provider => provider.ProviderId == KnownLyricProviders.QQMusic.Value).Selected);
        Assert.All(
            report.Providers.Where(provider => provider.ProviderId != KnownLyricProviders.QQMusic.Value),
            provider => Assert.False(provider.Selected));
    }

    [Fact]
    public async Task RunAsyncReportsAdmissionReasonsAndSortedCandidateMetadataKeys()
    {
        var source = new TestSource(KnownLyricProviders.QQMusic);
        source.SearchHandler = (plan, _) => Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
        ([
            CreateCandidate(
                source,
                plan,
                "rejected",
                "A Completely Different Song",
                new Dictionary<string, string>
                {
                    ["rejected-key"] = "value"
                }),
            CreateCandidate(
                source,
                plan,
                "admitted",
                plan.OriginalTrack.Title,
                new Dictionary<string, string>
                {
                    ["zeta"] = "last",
                    ["alpha"] = "first"
                })
        ]);
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(source, candidate));

        var report = await CreateRunner([source]).RunAsync(CreateTrack());

        var provider = Assert.Single(report.Providers);
        var rejected = Assert.Single(provider.Candidates, candidate => candidate.CandidateId == "rejected");
        Assert.False(rejected.IsAdmitted);
        Assert.False(rejected.IsHighConfidence);
        Assert.True(rejected.Score < LyricMatchingPolicy.MinimumAcceptedMatchScore);
        Assert.Contains("below-admission-threshold", rejected.RejectionReasons);
        Assert.Collection(rejected.FetchMetadataKeys, key => Assert.Equal("rejected-key", key));

        var admitted = Assert.Single(provider.Candidates, candidate => candidate.CandidateId == "admitted");
        Assert.True(admitted.IsAdmitted);
        Assert.True(admitted.IsHighConfidence);
        Assert.True(admitted.Score >= LyricMatchingPolicy.MinimumAcceptedMatchScore);
        Assert.Collection(
            admitted.FetchMetadataKeys,
            key => Assert.Equal("alpha", key),
            key => Assert.Equal("zeta", key));
        Assert.Equal("admitted", report.Selection!.CandidateId);
    }

    [Fact]
    public async Task ResolveCandidateAsyncCanForceARejectedCandidateUsingItsExactIdentity()
    {
        var track = CreateTrack();
        var source = new TestSource(KnownLyricProviders.QQMusic);
        source.SearchHandler = (plan, _) => Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
        ([
            CreateCandidate(source, plan, "rejected", "A Completely Different Song")
        ]);
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(source, candidate));
        using var runner = CreateRunner([source]);

        var report = await runner.RunAsync(track);
        var resolved = await runner.ResolveCandidateAsync(track, "QQMusic", "rejected");

        Assert.Null(report.Selection);
        Assert.NotNull(resolved);
        Assert.Equal("rejected", resolved.CandidateId);
        Assert.Equal("lyrics:rejected", resolved.Content.Lines[0].Text);
        Assert.Equal(1, source.FetchCalls);
    }

    [Fact]
    public async Task ResolveCandidateAsyncRejectsUnknownCandidateAndDifferentTrack()
    {
        var track = CreateTrack();
        var source = CreateSuccessfulSource(KnownLyricProviders.QQMusic, searchDelayMilliseconds: 0);
        using var runner = CreateRunner([source]);
        await runner.RunAsync(track);

        Assert.True(runner.MatchesOriginalTrack(track with { SongId = "late-id", Duration = TimeSpan.FromSeconds(183) }));
        Assert.False(runner.MatchesOriginalTrack(track with { Title = "Another song" }));
        Assert.False(runner.MatchesOriginalTrack(track with { SourceApp = "Another player" }));
        Assert.Null(await runner.ResolveCandidateAsync(track, "QQMusic", "unknown"));
        Assert.Null(await runner.ResolveCandidateAsync(
            track with { Title = "Another song" },
            "QQMusic",
            "QQMusic-candidate"));
    }

    [Fact]
    public async Task ResolveCandidateAsyncRejectsPayloadWithAStaleCandidateIdentity()
    {
        var source = new TestSource(KnownLyricProviders.QQMusic);
        source.SearchHandler = (plan, _) => Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
        ([CreateCandidate(source, plan, "candidate", plan.OriginalTrack.Title)]);
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(
            new RawLyricPayload(
                source.ProviderId,
                "different-candidate",
                LyricPayloadFormat.PlainText,
                "stale lyrics",
                null,
                false,
                false,
                new Dictionary<string, string>(StringComparer.Ordinal)));
        using var runner = CreateRunner([source]);

        var report = await runner.RunAsync(CreateTrack());

        Assert.Null(report.Selection);
        Assert.Null(await runner.ResolveCandidateAsync(CreateTrack(), "QQMusic", "candidate"));
    }

    [Fact]
    public async Task RunAsyncUsesNoOpCacheAndDoesNotReuseResultsAcrossRuns()
    {
        var source = CreateSuccessfulSource(KnownLyricProviders.QQMusic, searchDelayMilliseconds: 0);

        var firstReport = await CreateRunner([source]).RunAsync(CreateTrack());
        var secondReport = await CreateRunner([source]).RunAsync(CreateTrack());

        Assert.Equal(LyricAcquisitionKind.Remote, firstReport.Selection!.Acquisition);
        Assert.Equal(LyricAcquisitionKind.Remote, secondReport.Selection!.Acquisition);
        Assert.Equal(2, source.SearchCalls);
        Assert.Equal(2, source.FetchCalls);
    }

    [Fact]
    public async Task RunAsyncPropagatesCancellationToEveryInFlightSource()
    {
        var sources = KnownLyricProviders.OnlineTrustOrder
            .Select(providerId => CreateCancellationSensitiveSource(providerId))
            .ToArray();
        var runner = CreateRunner(sources, sourceTimeout: TimeSpan.FromSeconds(30));
        using var cancellation = new CancellationTokenSource();
        var run = runner.RunAsync(CreateTrack(), cancellation.Token);

        await Task.WhenAll(sources.Select(source => source.SearchStarted.Task))
            .WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await run);
        await Task.WhenAll(sources.Select(source => source.SearchCancelled.Task))
            .WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task RunAsyncWithCustomQuerySearchesCustomMetadataAndBindsApplyToOriginalTrack()
    {
        var originalTrack = new TrackInfo(
            "apple-track",
            "Sunny Day",
            "Jay Chou",
            "Ye Hui Mei",
            "AppleMusic",
            TimeSpan.FromSeconds(269),
            SongId: "am-song-1");
        LyricSearchPlan? capturedPlan = null;
        var source = new TestSource(KnownLyricProviders.QQMusic);
        source.SearchHandler = (plan, _) =>
        {
            capturedPlan = plan;
            return Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
            ([
                new SourceTrackCandidate(
                    KnownLyricProviders.QQMusic,
                    "qq-qingtian",
                    "晴天",
                    ["周杰伦"],
                    "叶惠美",
                    TimeSpan.FromSeconds(269),
                    plan.Variants[0].Id,
                    new Dictionary<string, string>(StringComparer.Ordinal))
            ]);
        };
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(source, candidate));
        var mappingCalls = 0;
        var mappingResolver = new CountingMappingResolver(() =>
        {
            mappingCalls++;
            return new LyricMapping("Wrong Mapped Title", "Wrong Artist", null, false);
        });
        using var runner = CreateRunner([source], mappingResolver: mappingResolver);

        var report = await runner.RunAsync(
            originalTrack,
            new LyricDiagnosticCustomQuery("晴天", "周杰伦", ""));

        Assert.NotNull(capturedPlan);
        Assert.Equal("晴天", capturedPlan!.OriginalTrack.Title);
        Assert.Equal(["周杰伦"], capturedPlan.OriginalTrack.Artists);
        Assert.Equal(string.Empty, capturedPlan.OriginalTrack.Album);
        Assert.Equal(TimeSpan.FromSeconds(269), capturedPlan.OriginalTrack.Duration);
        Assert.Null(capturedPlan.OriginalTrack.SongId);
        Assert.Equal(0, mappingCalls);
        Assert.True(report.UsedCustomQuery);
        Assert.Equal("Sunny Day", report.OriginalTrack.Title);
        Assert.Equal("晴天", report.EffectiveTrack!.Title);
        Assert.Equal("qq-qingtian", report.Selection!.CandidateId);

        Assert.True(runner.MatchesOriginalTrack(originalTrack));
        Assert.False(runner.MatchesOriginalTrack(report.EffectiveTrack!));
        var resolvedForOriginal = await runner.ResolveCandidateAsync(originalTrack, "QQMusic", "qq-qingtian");
        Assert.NotNull(resolvedForOriginal);
        Assert.Equal("qq-qingtian", resolvedForOriginal!.CandidateId);

        var resolvedForSwitchedTrack = await runner.ResolveCandidateAsync(
            originalTrack with { Title = "Another Track" },
            "QQMusic",
            "qq-qingtian");
        Assert.Null(resolvedForSwitchedTrack);
    }

    [Fact]
    public async Task RunAsyncHonorsCustomMatchScoreThresholdAndNeverAdmitsZeroScoreConflicts()
    {
        var track = CreateTrack();
        var source = new TestSource(KnownLyricProviders.QQMusic);
        source.SearchHandler = (plan, _) => Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
        ([
            new SourceTrackCandidate(
                KnownLyricProviders.QQMusic,
                "conflict-live",
                "Diagnostic Song (Live)",
                ["Diagnostic Artist"],
                "Diagnostic Album",
                TimeSpan.FromMinutes(3),
                plan.Variants[0].Id,
                new Dictionary<string, string>(StringComparer.Ordinal)),
            new SourceTrackCandidate(
                KnownLyricProviders.QQMusic,
                "borderline",
                "Diagnostic Song",
                ["Zzz Unrelated Singer"],
                "Different Album",
                TimeSpan.FromSeconds(192),
                plan.Variants[0].Id,
                new Dictionary<string, string>(StringComparer.Ordinal))
        ]);
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(source, candidate));

        using var defaultRunner = CreateRunner([source], minimumAcceptedMatchScore: 80);
        var defaultReport = await defaultRunner.RunAsync(track);
        var borderlineDefault = Assert.Single(defaultReport.Providers[0].Candidates, c => c.CandidateId == "borderline");
        Assert.False(borderlineDefault.IsAdmitted);
        Assert.InRange(borderlineDefault.Score, 60, 79);
        Assert.Null(defaultReport.Selection);
        Assert.Equal(80, defaultReport.MinimumAcceptedMatchScore);

        using var relaxedRunner = CreateRunner([source], minimumAcceptedMatchScore: 60);
        var relaxedReport = await relaxedRunner.RunAsync(track);
        var conflictRelaxed = Assert.Single(relaxedReport.Providers[0].Candidates, c => c.CandidateId == "conflict-live");
        var borderlineRelaxed = Assert.Single(relaxedReport.Providers[0].Candidates, c => c.CandidateId == "borderline");
        Assert.False(conflictRelaxed.IsAdmitted);
        Assert.Equal(0, conflictRelaxed.Score);
        Assert.Contains("identity-conflict", conflictRelaxed.RejectionReasons);
        Assert.True(borderlineRelaxed.IsAdmitted);
        Assert.Equal("borderline", relaxedReport.Selection!.CandidateId);
        Assert.Equal(60, relaxedReport.MinimumAcceptedMatchScore);
        Assert.Equal(95, relaxedReport.ImmediateAcceptanceScore);
    }

    [Fact]
    public async Task RunAsyncHonorsCustomImmediateAcceptanceScoreAndLinksCrossScriptCap()
    {
        var track = new TrackInfo(
            "cross-script-track",
            "晴天",
            "Jay Chou",
            "叶惠美",
            "AppleMusic",
            TimeSpan.FromSeconds(269));
        var qq = new TestSource(KnownLyricProviders.QQMusic);
        qq.SearchHandler = (plan, _) => Task.FromResult<IReadOnlyList<SourceTrackCandidate>>
        ([
            new SourceTrackCandidate(
                KnownLyricProviders.QQMusic,
                "qq-cross",
                "晴天",
                ["周杰伦"],
                "叶惠美",
                TimeSpan.FromSeconds(269),
                plan.Variants[0].Id,
                new Dictionary<string, string>(StringComparer.Ordinal))
        ]);
        qq.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(qq, candidate));

        using var runner = CreateRunner([qq], minimumAcceptedMatchScore: 30, immediateAcceptanceScore: 90);
        var report = await runner.RunAsync(track);
        var candidate = Assert.Single(report.Providers[0].Candidates);

        Assert.Equal(30, report.MinimumAcceptedMatchScore);
        Assert.Equal(90, report.ImmediateAcceptanceScore);
        Assert.Equal(89, candidate.Score);
        Assert.True(candidate.IsAdmitted);
        Assert.False(candidate.IsHighConfidence);

        using var exactOnlyRunner = CreateRunner([qq], minimumAcceptedMatchScore: 90, immediateAcceptanceScore: 90);
        var exactOnlyReport = await exactOnlyRunner.RunAsync(track);
        var rejectedCrossScript = Assert.Single(exactOnlyReport.Providers[0].Candidates);
        Assert.Equal(89, rejectedCrossScript.Score);
        Assert.False(rejectedCrossScript.IsAdmitted);
    }

    private static LyricDiagnosticRunner CreateRunner(
        IEnumerable<TestSource> sources,
        TimeSpan? sourceTimeout = null,
        ILyricMappingResolver? mappingResolver = null,
        int minimumAcceptedMatchScore = LyricMatchingPolicy.MinimumAcceptedMatchScore,
        int immediateAcceptanceScore = LyricMatchingPolicy.ImmediateAcceptanceScore) =>
        new(
            sources,
            Array.Empty<ILyricPayloadDecoder>(),
            [new PlainTextLyricParser()],
            mappingResolver: mappingResolver,
            trustPolicy: new LyricProviderTrustPolicy(
                KnownLyricProviders.OnlineTrustOrder.Where(providerId => sources.Any(source => source.ProviderId == providerId)),
                sources.Select(source => source.ProviderId)),
            sourceTimeout: sourceTimeout,
            minimumAcceptedMatchScore: minimumAcceptedMatchScore,
            immediateAcceptanceScore: immediateAcceptanceScore);

    private static TestSource CreateSuccessfulSource(
        LyricProviderId providerId,
        int searchDelayMilliseconds)
    {
        var source = new TestSource(providerId);
        source.SearchHandler = async (plan, cancellationToken) =>
        {
            if (searchDelayMilliseconds > 0)
            {
                await Task.Delay(searchDelayMilliseconds, cancellationToken);
            }

            return [CreateCandidate(source, plan, $"{providerId.Value}-candidate", plan.OriginalTrack.Title)];
        };
        source.FetchHandler = (candidate, _) => Task.FromResult<RawLyricPayload?>(CreatePayload(source, candidate));
        return source;
    }

    private static TestSource CreateCancellationSensitiveSource(LyricProviderId providerId)
    {
        var source = new TestSource(providerId);
        source.SearchHandler = async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Array.Empty<SourceTrackCandidate>();
        };
        return source;
    }

    private static SourceTrackCandidate CreateCandidate(
        TestSource source,
        LyricSearchPlan plan,
        string candidateId,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        var track = plan.OriginalTrack;
        return new SourceTrackCandidate(
            source.ProviderId,
            candidateId,
            title,
            track.Artists,
            track.Album,
            track.Duration,
            plan.Variants[0].Id,
            metadata ?? new Dictionary<string, string>(StringComparer.Ordinal));
    }

    private static RawLyricPayload CreatePayload(TestSource source, SourceTrackCandidate candidate) =>
        new(
            source.ProviderId,
            candidate.CandidateId,
            LyricPayloadFormat.PlainText,
            $"lyrics:{candidate.CandidateId}",
            null,
            false,
            false,
            new Dictionary<string, string>(StringComparer.Ordinal));

    private static TrackInfo CreateTrack() =>
        new(
            "diagnostic-track",
            "Diagnostic Song",
            "Diagnostic Artist",
            "Diagnostic Album",
            "TestPlayer",
            TimeSpan.FromMinutes(3));

    private sealed class TestSource(LyricProviderId providerId) : StubLyricSource(providerId)
    {
        public TaskCompletionSource<bool> SearchStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> SearchCancelled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int SearchCalls { get; private set; }
        public int FetchCalls { get; private set; }

        public override async Task<IReadOnlyList<SourceTrackCandidate>> SearchAsync(
            LyricSearchPlan plan,
            CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            SearchStarted.TrySetResult(true);
            try
            {
                return await base.SearchAsync(plan, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SearchCancelled.TrySetResult(true);
                throw;
            }
        }

        public override async Task<RawLyricPayload?> FetchAsync(
            SourceTrackCandidate candidate,
            CancellationToken cancellationToken = default)
        {
            FetchCalls++;
            return await base.FetchAsync(candidate, cancellationToken);
        }
    }

    private sealed class CountingMappingResolver(Func<LyricMapping> resolve) : ILyricMappingResolver
    {
        public LyricMapping Resolve(TrackInfo track) => resolve();
    }

}
