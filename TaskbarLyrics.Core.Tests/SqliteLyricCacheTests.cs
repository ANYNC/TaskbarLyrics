using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Services;
using Xunit;

namespace TaskbarLyrics.Core.Tests;

public sealed class SqliteLyricCacheTests : IDisposable
{
    private const string ManualContext = LyricSourceSelection.ManualCacheContext;
    private const string DatabaseFile = "lyrics-cache-v2.db";
    private const string RawFile = "lyric-pipeline-raw-v1.json";
    private const string ParsedFile = "lyric-pipeline-parsed-v1.json";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sqlite-lyric-cache-{Guid.NewGuid():N}");

    [Fact]
    public async Task ImportsRawAndManualSelectionsWithoutImportingParsedRecords()
    {
        Directory.CreateDirectory(_directory);
        var track = CreateTrack("song");
        var raw = CreateRaw("candidate", new string('a', 50_000));
        var lyrics = CreateLyrics(raw.CandidateId, new string('中', 18_000));
        var legacy = new LyricPipelineCache(
            new JsonLyricCacheStore<RawLyricCacheEnvelope>(Path.Combine(_directory, RawFile)),
            new JsonLyricCacheStore<ParsedLyricCacheEnvelope>(Path.Combine(_directory, ParsedFile)));
        legacy.StoreRaw(raw, DateTimeOffset.UtcNow);
        legacy.StoreParsed(raw, lyrics.Content, "parser", "1", "1");
        var resolvedPath = Path.Combine(_directory, JsonResolvedLyricCache.DefaultFileName);
        using (var oldResolved = new JsonResolvedLyricCache(resolvedPath))
        {
            Assert.True(oldResolved.Store(track, lyrics, ManualContext));
        }
        // Old files may carry a UTF-8 BOM, and a single record can exceed the read buffer.
        File.WriteAllText(resolvedPath, File.ReadAllText(resolvedPath), new UTF8Encoding(true));

        using (var cache = new SqliteLyricCache(_directory))
        {
            await cache.PrepareAsync(CancellationToken.None);
            Assert.False(cache.TryGet(track, out _));
            Assert.True(cache.TryGet(track with { Album = "Different title release" }, ManualContext, out var stored));
            Assert.Equal(LyricAcquisitionKind.DiskCache, stored!.Acquisition);
            Assert.Equal(lyrics.Content.Lines[0].Text, stored.Content.Lines[0].Text);
            Assert.Equal(1L, Count("legacy_import"));

            await cache.Pipeline.PrepareAsync(CancellationToken.None);
            Assert.True(cache.Pipeline.TryGetRaw(raw.ProviderId, raw.CandidateId, out var loadedRaw, out var firstRead));
            Assert.Equal(raw.OriginalLyrics, loadedRaw!.OriginalLyrics);
            Assert.Equal(LyricAcquisitionKind.DiskCache, firstRead);
            Assert.True(cache.Pipeline.TryGetRaw(raw.ProviderId, raw.CandidateId, out _, out var secondRead));
            Assert.Equal(LyricAcquisitionKind.DiskCache, secondRead);
            Assert.False(cache.Pipeline.TryGetParsed(loadedRaw, "parser", "1", "1", out _, out _));

            var refreshed = CreateLyrics(raw.CandidateId, "refreshed separately").Content;
            cache.Pipeline.StoreParsed(raw, refreshed, "parser", "1", "2");
            Assert.False(cache.Pipeline.TryGetParsed(loadedRaw, "parser", "1", "2", out _, out _));
            Assert.Equal(2L, Count("legacy_import"));
            Assert.Equal(2L, Count("cache_entry"));
            Assert.Equal(1L, Count("lyric_content"));
            cache.Pipeline.Invalidate(raw.ProviderId, raw.CandidateId);
            Assert.Equal(1L, Count("lyric_content"));
        }

        Assert.True(File.Exists(Path.Combine(_directory, RawFile)));
        Assert.True(File.Exists(Path.Combine(_directory, ParsedFile)));
        Assert.True(File.Exists(resolvedPath));
        using var reopened = new SqliteLyricCache(_directory);
        Assert.False(reopened.Pipeline.TryGetRaw(raw.ProviderId, raw.CandidateId, out _, out _));
        Assert.True(reopened.TryGet(track, ManualContext, out var pinned));
        Assert.Equal(lyrics.Content.Lines[0].Text, pinned!.Content.Lines[0].Text);
    }

    [Fact]
    public async Task OpeningAnExistingDatabasePrunesParsedRowsAndRetainsReferencedLyrics()
    {
        var track = CreateTrack("song");
        var raw = CreateRaw("candidate", "cached original");
        const string selectedText = "selected lyric";
        using (var existing = new SqliteLyricCache(_directory))
        {
            existing.Pipeline.StoreRaw(raw, DateTimeOffset.UtcNow);
            Assert.True(existing.Store(track, CreateLyrics(raw.CandidateId, selectedText), ManualContext));
        }

        var databasePath = Path.Combine(_directory, DatabaseFile);
        using (var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            ForeignKeys = true,
            Pooling = false
        }.ToString()))
        {
            database.Open();
            using var seed = database.CreateCommand();
            seed.CommandText = """
                INSERT INTO lyric_content(id, payload) VALUES (zeroblob(32), zeroblob(1048576));
                INSERT INTO cache_entry(kind, cache_key, metadata, content_id)
                    SELECT 2, 'SHARED', X'7B7D', content_id FROM cache_entry WHERE kind = 3;
                INSERT INTO cache_entry(kind, cache_key, metadata, content_id)
                    VALUES (2, 'INTERMEDIATE', X'7B7D', zeroblob(32));
                """;
            seed.ExecuteNonQuery();
        }

        var oldDatabaseBytes = new FileInfo(databasePath).Length;
        using var reopened = new SqliteLyricCache(_directory);
        await reopened.PrepareAsync(CancellationToken.None);

        Assert.Equal(2L, Count("cache_entry"));
        Assert.Equal(1L, Count("lyric_content"));
        Assert.True(new FileInfo(databasePath).Length < oldDatabaseBytes);
        Assert.True(reopened.TryGet(track, ManualContext, out var remembered));
        Assert.Equal(selectedText, remembered!.Content.Lines[0].Text);
        Assert.True(reopened.Pipeline.TryGetRaw(raw.ProviderId, raw.CandidateId, out var restored, out _));
        Assert.Equal(raw.OriginalLyrics, restored!.OriginalLyrics);
    }

    [Fact]
    public async Task CancellationLeavesPreparationAvailableForTheNextRequest()
    {
        using var cache = new SqliteLyricCache(_directory);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cache.PrepareAsync(cancellation.Token));
        Assert.False(File.Exists(Path.Combine(_directory, DatabaseFile)));

        await cache.PrepareAsync(CancellationToken.None);
        Assert.Equal(1L, Count("legacy_import"));
    }

    [Fact]
    public void IncompleteMigrationRollsBackAndCanBeRetriedWithRepairedJson()
    {
        Directory.CreateDirectory(_directory);
        var track = CreateTrack("song");
        var path = Path.Combine(_directory, JsonResolvedLyricCache.DefaultFileName);
        using (var oldCache = new JsonResolvedLyricCache(path))
        {
            Assert.True(oldCache.Store(track, CreateLyrics("candidate", "line"), ManualContext));
        }

        var validJson = File.ReadAllText(path);
        var invalidJson = validJson + "{";
        File.WriteAllText(path, invalidJson);
        using (var cache = new SqliteLyricCache(_directory))
        {
            Assert.False(cache.TryGet(track, ManualContext, out _));
            Assert.Equal(0L, Count("cache_entry"));
            Assert.Equal(0L, Count("lyric_content"));
            Assert.Equal(0L, Count("legacy_import"));
        }
        Assert.Equal(invalidJson, File.ReadAllText(path));

        File.WriteAllText(path, validJson);
        using var reopened = new SqliteLyricCache(_directory);
        Assert.True(reopened.TryGet(track, ManualContext, out _));
    }

    [Fact]
    public void ImportsVersionOneBindingsInOrderKeepingTheLastChoice()
    {
        Directory.CreateDirectory(_directory);
        var track = CreateTrack("song");
        var path = Path.Combine(_directory, JsonResolvedLyricCache.LegacyFileName);
        string[] choices = ["older", "latest"];
        var bindings = choices.Select(text => new
        {
            trackId = track.Id,
            title = track.Title,
            artist = track.Artist,
            duration = track.Duration,
            providerId = KnownLyricProviders.QQMusic.Value,
            candidateId = text,
            acquisition = LyricAcquisitionKind.Remote,
            diagnostics = new Dictionary<string, string>(),
            content = CreateLyrics(text, text).Content
        });
        File.WriteAllText(path, JsonSerializer.Serialize(new { bindings, version = 1 }));

        using var cache = new SqliteLyricCache(_directory);
        Assert.True(cache.TryGet(track, out var stored));
        Assert.Equal("latest", stored!.Content.Lines[0].Text);
        Assert.Equal(1L, Count("lyric_content"));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ClearBeforeFirstUsePreventsReimportOfOldSelections()
    {
        Directory.CreateDirectory(_directory);
        var track = CreateTrack("song");
        var path = Path.Combine(_directory, JsonResolvedLyricCache.DefaultFileName);
        using (var oldCache = new JsonResolvedLyricCache(path))
        {
            Assert.True(oldCache.Store(track, CreateLyrics("candidate", "line"), ManualContext));
        }
        var backup = File.ReadAllText(path);
        using (var cache = new SqliteLyricCache(_directory))
        {
            cache.Clear();
            Assert.False(File.Exists(path));
        }

        // An old copy returning later must not resurrect a cleared selection.
        File.WriteAllText(path, backup);
        using var reopened = new SqliteLyricCache(_directory);
        Assert.False(reopened.TryGet(track, ManualContext, out _));
    }

    [Fact]
    public void MemoryCacheEvictsLeastRecentlyUsedEntriesAndFallsBackToDisk()
    {
        using var cache = new SqliteLyricCache(_directory);
        var lyrics = CreateLyrics("candidate", "line");
        var tracks = Enumerable.Range(1, 33).Select(index => CreateTrack($"song {index}")).ToArray();
        foreach (var track in tracks.Take(32))
        {
            Assert.True(cache.Store(track, lyrics));
        }

        Assert.True(cache.TryGet(tracks[0], out var oldest));
        Assert.Equal(LyricAcquisitionKind.MemoryCache, oldest!.Acquisition);
        Assert.True(cache.Store(tracks[32], lyrics));

        Assert.True(cache.TryGet(tracks[0], out var recent));
        Assert.Equal(LyricAcquisitionKind.MemoryCache, recent!.Acquisition);
        Assert.True(cache.TryGet(tracks[1], out var evicted));
        Assert.Equal(LyricAcquisitionKind.DiskCache, evicted!.Acquisition);
    }

    [Fact]
    public void MemoryBudgetAlsoEvictsLargeRecordsBelowTheEntryLimit()
    {
        using var cache = new SqliteLyricCache(_directory);
        var largeText = new string('a', 600_000);
        var tracks = Enumerable.Range(0, 8).Select(index => CreateTrack($"song {index}")).ToArray();
        var lyrics = CreateLyrics("candidate", largeText);
        foreach (var track in tracks)
        {
            Assert.True(cache.Store(track, lyrics));
        }

        Assert.True(cache.TryGet(tracks[7], out var recent));
        Assert.Equal(LyricAcquisitionKind.MemoryCache, recent!.Acquisition);
        Assert.True(cache.TryGet(tracks[0], out var evicted));
        Assert.Equal(LyricAcquisitionKind.DiskCache, evicted!.Acquisition);
    }

    [Fact]
    public void RawLookupsLeaveResolvedEntriesInMemory()
    {
        using var cache = new SqliteLyricCache(_directory);
        var track = CreateTrack("cached song");
        Assert.True(cache.Store(track, CreateLyrics("candidate", "line")));

        for (var index = 0; index < 33; index++)
        {
            var raw = CreateRaw($"candidate {index}", "cached original");
            cache.Pipeline.StoreRaw(raw, DateTimeOffset.UtcNow);
            Assert.True(cache.Pipeline.TryGetRaw(raw.ProviderId, raw.CandidateId, out _, out var acquisition));
            Assert.Equal(LyricAcquisitionKind.DiskCache, acquisition);
        }

        Assert.True(cache.TryGet(track, out var remembered));
        Assert.Equal(LyricAcquisitionKind.MemoryCache, remembered!.Acquisition);
    }

    private long Count(string table)
    {
        using var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_directory, DatabaseFile),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table}";
        return (long)command.ExecuteScalar()!;
    }

    private static TrackInfo CreateTrack(string title) =>
        new(title, title, "Artist", "Album", "QQMusic", TimeSpan.FromMinutes(3));

    private static RawLyricPayload CreateRaw(string candidate, string text) =>
        new(KnownLyricProviders.QQMusic, candidate, LyricPayloadFormat.Lrc, text, null, false, false,
            new Dictionary<string, string>());

    private static ResolvedLyrics CreateLyrics(string candidate, string text) =>
        new(new ParsedLyrics(
                [new ParsedLyricLine(TimeSpan.Zero, null, text)],
                LyricTimingKind.LineTimed, LyricTimingProvenance.ProviderSupplied, LyricPayloadFormat.Lrc),
            KnownLyricProviders.QQMusic, candidate, LyricAcquisitionKind.Remote, new Dictionary<string, string>());

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
