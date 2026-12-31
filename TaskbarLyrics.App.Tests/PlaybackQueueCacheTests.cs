using System.IO;
using System.Runtime.CompilerServices;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed class PlaybackQueueCacheTests
{
    private static readonly PlayerExtensionContext Context = new(
        new TrackInfo("id", "Track", "Artist", "", "Netease", TimeSpan.Zero), "session", 1, null);

    private static PlaybackQueue Sample(string id = "1") =>
        new("Netease", [new QueueSong(1, id, "Track", "Artist", 150)]);

    [Fact]
    public void DisplayReadsReuseRowsButVerifyOnExpiryChangesAndCommands()
    {
        var clock = new QueueClock();
        var stamp = new PlaylistFileStamp(DateTime.UnixEpoch, DateTime.UnixEpoch, 50);
        var loads = 0;
        var id = "1";
        var reader = new PlaybackQueueCache(() => stamp, _ => { loads++; return Sample(id); }, clock);
        var original = reader.Read(default)!.Value;
        for (int i = 1; i <= 15; i++)
        {
            clock.Advance(4);
            Assert.Same(original.Songs, reader.Read(default)!.Value.Songs);
        }
        Assert.Equal(2, loads); // Initial load and the 60-second verification.
        id = "2";
        clock.Advance(60);
        Assert.Equal("2", reader.Read(default)!.Value.Songs[0].Id);
        stamp = stamp with { Length = 51 };
        id = "3";
        Assert.Equal("3", reader.Read(default)!.Value.Songs[0].Id);
        id = "4";
        Assert.Equal("4", reader.Read(default, force: true)!.Value.Songs[0].Id);
        Assert.Equal(5, loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActiveWatcherVerifiesEveryMinuteAndStopsOnClose(bool sqlite)
    {
        var path = Path.GetTempFileName();
        try
        {
            var clock = new QueueClock();
            int loads = 0, notifications = 0;
            var reader = new PlaybackQueueCache(() => PlaylistFileStamp.Read(path),
                _ => { loads++; return Sample(); }, clock, path: path, sqlite: sqlite);
            using var watch = reader.Watch(() =>
            {
                notifications++;
                reader.Read(default);
            }, () => Assert.Fail("Unexpected watch failure"));
            Assert.NotNull(watch);
            reader.Read(default);
            clock.Advance(30);
            Assert.Equal(sqlite ? 0 : 1, notifications);
            Assert.Equal(1, loads);
            clock.Advance(30);
            Assert.Equal(sqlite ? 1 : 2, notifications);
            Assert.Equal(2, loads);
            watch.Dispose();
            clock.Advance(60);
            Assert.Equal(2, loads);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void UnstableOrCancelledReadsCannotPopulateTheCache()
    {
        var stamp = new PlaylistFileStamp(DateTime.UnixEpoch, DateTime.UnixEpoch, 10);
        using var cancel = new CancellationTokenSource();
        int loads = 0;
        var reader = new PlaybackQueueCache(() => stamp, _ =>
        {
            loads++;
            if (loads == 1) stamp = stamp with { Length = 20 };
            if (loads == 2) cancel.Cancel();
            return Sample();
        });
        Assert.Null(reader.Read(default));
        Assert.Throws<OperationCanceledException>(() => reader.Read(cancel.Token));
        Assert.NotNull(reader.Read(default));
        Assert.Equal(3, loads);
    }

    [Fact]
    public void NeteaseReusesTheParsedListAndDropsItWhenTheFileDisappears()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"list":[{"track":{"id":1,"name":"Song"}}]}""");
            var reader = PlaybackQueueReader.CreateNeteaseReader(path);
            var first = reader.Read(default)!.Value;
            Assert.Same(first.Songs, reader.Read(default)!.Value.Songs);
            File.WriteAllText(path, """{"list":[{"track":{"id":2,"name":"New song"}}]}""");
            Assert.Equal("2", reader.Read(default)!.Value.Songs[0].Id);
            File.Delete(path);
            Assert.Null(reader.Read(default));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ProbeTracksQueueOrderPluginStateAndExpiryWithoutPollingTheBridgeOnEveryTick()
    {
        var manifest = Path.GetTempFileName();
        try
        {
            var clock = new QueueClock();
            var calls = 0;
            var probe = new NeteaseQueueProbe(manifest, (_, _) =>
            {
                calls++;
                return Task.FromResult(NeteaseQueueBridge.Reply.Ready);
            }, clock);
            var current = new QueueSnapshot(Sample(), 0);
            var first = await probe.ApplyAsync(current, default);
            Assert.True(first.CanRemove(current.Queue.Songs[0]));
            var next = await probe.ApplyAsync(current with { Current = -1 }, default);
            Assert.Same(first.Playable, next.Playable);
            Assert.Equal(1, calls);
            clock.Advance(30);
            await probe.ApplyAsync(current, default);
            var changed = new QueueSnapshot(Sample("2"), 0);
            await probe.ApplyAsync(changed, default);
            File.WriteAllText(manifest, "{}");
            await probe.ApplyAsync(changed, default);
            probe.Invalidate();
            await probe.ApplyAsync(changed, default);
            File.Delete(manifest);
            Assert.Null((await probe.ApplyAsync(changed, default)).Playable);
            Assert.Equal(5, calls);
        }
        finally { File.Delete(manifest); }
    }

    [Fact]
    public async Task UnchangedRefreshKeepsMenuIdentityAndAvoidsRebuildingRows()
    {
        using var controller = new PlaybackQueueController(new Reader(), Context);
        var renders = 0;
        controller.Changed += () => renders++;
        await controller.RefreshAsync();
        var snapshot = controller.Snapshot;
        Assert.NotNull(snapshot);
        await controller.RefreshAsync();
        Assert.Same(snapshot, controller.Snapshot);
        Assert.Equal(1, renders);
    }

    [Fact]
    public async Task LateReadCannotRestoreAClosedQueueOrNotifyItsWindow()
    {
        var reader = new DelayedReader();
        using var controller = new PlaybackQueueController(reader, Context);
        var renders = 0;
        controller.Changed += () => renders++;
        var pending = controller.RefreshAsync();
        var token = await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        controller.Dispose();
        Assert.True(token.IsCancellationRequested);
        reader.Result.SetResult(new QueueSnapshot(Sample(), 0));
        await pending;
        Assert.Null(controller.Snapshot);
        Assert.Null(controller.Capability);
        Assert.Equal(0, renders);
    }

    private sealed class DelayedReader : IPlaybackQueueCapability
    {
        internal TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<QueueSnapshot?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token)
        {
            Started.SetResult(token);
            return Result.Task;
        }
    }

    [Fact]
    public void ReopeningReusesOnlyTheReaderAndResetsTheIdleDeadline()
    {
        var clock = new QueueClock();
        using var controller = CreateController(clock);
        var first = controller.OpenQueue()!;
        var reader = first.Capability;
        controller.CloseQueue();
        Assert.Null(first.Capability);
        clock.Advance(59);
        var second = controller.OpenQueue()!;
        Assert.NotSame(first, second);
        Assert.Same(reader, second.Capability);
        controller.CloseQueue();
        clock.Advance(59);
        Assert.Same(reader, controller.OpenQueue()!.Capability);
        controller.CloseQueue();
        clock.Advance(60);
        Assert.NotSame(reader, controller.OpenQueue()!.Capability);
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("session")]
    [InlineData("disabled")]
    [InlineData("dispose")]
    public void DetachedSongArraysBecomeCollectible(string reason)
    {
        var clock = new QueueClock();
        using var controller = CreateController(clock);
        var songs = OpenAndClose(controller);
        GC.Collect();
        Assert.True(songs.IsAlive);
        switch (reason)
        {
            case "timeout": clock.Advance(60); break;
            case "session": controller.Update(Context with { SessionRevision = 2 }); break;
            case "disabled": controller.Configure(new AppSettings { ShowPlayerExtensions = false }); break;
            case "dispose": controller.Dispose(); break;
        }
        GC.Collect();
        Assert.False(songs.IsAlive);
        GC.KeepAlive(controller);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(PlayerExtensionController controller)
    {
        var reader = Assert.IsType<Reader>(controller.OpenQueue()!.Capability);
        var songs = new WeakReference(reader.Queue.Songs);
        controller.CloseQueue();
        return songs;
    }

    private static PlayerExtensionController CreateController(TimeProvider clock)
    {
        var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new Adapter()]), clock: clock);
        controller.Update(Context);
        controller.SetVisible(true);
        return controller;
    }

    private sealed class Adapter : IPlayerExtensionAdapter
    {
        public string SourceApp => "Netease";
        public string SettingsSourceId => "netease";
        public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp => null;
        public PlayerExtensionCapability<IPlaybackQueueCapability> PlaybackQueue { get; } = new(_ => new Reader());
        public PlayerExtensionCapability<IFavoriteCapability>? Favorite => null;
        public PlayerExtensionShortcut? FavoriteShortcut => null;
    }

    private sealed class Reader : IPlaybackQueueCapability
    {
        private readonly PlaybackQueueCache _cache = new(
            () => new PlaylistFileStamp(DateTime.UnixEpoch, DateTime.UnixEpoch, 50), _ => Sample());
        internal PlaybackQueue Queue => _cache.Read(default)!.Value;
        public Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token) =>
            Task.FromResult<QueueSnapshot?>(new(_cache.Read(token)!.Value, 0, Playable: new HashSet<int> { 1 }));
    }

    private sealed class QueueClock : TimeProvider
    {
        private readonly List<Deadline> _timers = [];
        private long _seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => _seconds;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Deadline(this, callback, state);
            timer.Change(dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        internal void Advance(int seconds)
        {
            _seconds += seconds;
            foreach (var timer in _timers) timer.FireIfDue(_seconds);
        }

        private sealed class Deadline(QueueClock clock, TimerCallback callback, object? state) : ITimer
        {
            private bool _disposed;
            private double _due;
            private double _period;

            internal void FireIfDue(long now)
            {
                if (_disposed || now < _due) return;
                _due += _period;
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed) return false;
                _due = dueTime == Timeout.InfiniteTimeSpan ? double.PositiveInfinity : clock._seconds + dueTime.TotalSeconds;
                _period = period == Timeout.InfiniteTimeSpan ? double.PositiveInfinity : period.TotalSeconds;
                return true;
            }

            public void Dispose() => _disposed = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
