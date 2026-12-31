using System.IO;
using System.Windows.Threading;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Fact]
    public async Task PlaybackQueueNeteaseWatchesRewritesReplacementsAndRecreation()
    {
        using var directory = new QueueDirectory();
        var path = Path.Combine(directory.FullName, "playingList");
        const string original = """{"list":[{"track":{"id":1,"name":"Song"}}]}""";
        File.WriteAllText(path, original);
        var stamp = File.GetLastWriteTimeUtc(path);
        var reader = PlaybackQueueReader.CreateNeteaseReader(path);
        using var changed = new SemaphoreSlim(0);
        using var subscription = reader.Watch(() => changed.Release(), () => { });
        var initial = reader.Read(default)!.Value;
        File.WriteAllText(Path.Combine(directory.FullName, "ignored"), "unrelated");
        Assert.False(await changed.WaitAsync(400));
        for (var i = 2; i <= 5; i++) File.WriteAllText(path, original.Replace("1", i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.True(await changed.WaitAsync(4000));
        Assert.Equal("5", reader.Read(default)!.Value.Songs[0].Id);
        Assert.False(await changed.WaitAsync(550));

        var temporary = path + ".tmp";
        File.WriteAllText(temporary, original);
        File.Move(temporary, path, overwrite: true);
        Assert.True(await changed.WaitAsync(4000));
        Assert.Equal(initial.Songs, reader.Read(default)!.Value.Songs);
        File.Delete(path);
        Assert.True(await changed.WaitAsync(4000));
        Assert.Null(reader.Read(default));
        File.WriteAllText(path, original);
        Assert.True(await changed.WaitAsync(4000));
        Assert.NotNull(reader.Read(default));
        subscription!.Dispose();
        File.WriteAllText(path, original);
        Assert.False(await changed.WaitAsync(650));
    }

    [Fact]
    public async Task PlaybackQueueQqObservesBothSqliteSidecarsAndLimitsContinuousWrites()
    {
        using var directory = new QueueDirectory();
        var path = Path.Combine(directory.FullName, "qmlist64.db");
        var reader = new QqMusicPlaylistIndex(path).CreateQueueReader();
        using var changed = new SemaphoreSlim(0);
        using var subscription = reader.Watch(() => changed.Release(), () => { });
        File.WriteAllBytes(path + "-journal", [1]);
        Assert.True(await changed.WaitAsync(4000));
        File.WriteAllBytes(path + "-wal", [1]);
        Assert.True(await changed.WaitAsync(4000));

        // Never leave a 500 ms quiet interval. The 2 s cap must still release a notification.
        var writes = 0;
        do
        {
            File.AppendAllText(path, "x");
            writes++;
        } while (!await changed.WaitAsync(100) && writes < 35);
        Assert.InRange(writes, 5, 34);
        Assert.False(await changed.WaitAsync(300));
    }

    [Fact]
    public void PlaybackQueueMonitorCoalescesPendingReadsDefersMenusAndRejectsLateNotifications()
    {
        RunSta(() =>
        {
            var reader = new WatchReader();
            var context = ExtensionContext(ExtensionTrack());
            using var controller = new PlaybackQueueController(reader, context);
            var dispatcher = Dispatcher.CurrentDispatcher;
            CompleteStartupPanel(dispatcher.InvokeAsync(() => controller.StartMonitoring(dispatcher)).Task);
            WaitForQueueCondition(() => reader.ReadCount == 1);
            reader.Signal!();
            reader.Signal();
            PumpMessages();
            Assert.Equal(1, reader.ReadCount);
            reader.Ready.SetResult();
            WaitForQueueCondition(() => reader.ReadCount == 2 && controller.Snapshot is not null);
            controller.SetMenuOpen(true);
            reader.Signal();
            reader.Signal();
            PumpMessages();
            Assert.Equal(2, reader.ReadCount);
            CompleteStartupPanel(dispatcher.InvokeAsync(() => controller.SetMenuOpen(false)).Task);
            WaitForQueueCondition(() => reader.ReadCount == 3);
            CompleteStartupPanel(dispatcher.InvokeAsync(() => controller.Update(context with { IsPlaying = true })).Task);
            WaitForQueueCondition(() => reader.ReadCount == 4);
            var late = reader.Signal;
            controller.Dispose();
            late();
            PumpMessages();
            Assert.Equal(1, reader.Released);
            Assert.Equal(4, reader.ReadCount);
        });
    }

    [Fact]
    public void PlaybackQueueMonitorFallsBackToPollingAndRebuildsFailedWatch()
    {
        RunSta(() =>
        {
            var reader = new WatchReader { FailFirstWatch = true };
            reader.Ready.SetResult();
            using var controller = new PlaybackQueueController(reader, ExtensionContext(ExtensionTrack()));
            var dispatcher = Dispatcher.CurrentDispatcher;
            CompleteStartupPanel(dispatcher.InvokeAsync(() => controller.StartMonitoring(dispatcher)).Task);
            WaitForQueueCondition(() => reader.ReadCount == 1);
            Assert.Null(reader.Signal);
            WaitForQueueCondition(() => reader.Signal is not null && reader.ReadCount == 2);
            var stale = reader.Signal!;
            reader.Fail!();
            WaitForQueueCondition(() => reader.Released == 1 && reader.ReadCount == 3);
            stale();
            PumpMessages();
            Assert.Equal(3, reader.ReadCount);
            WaitForQueueCondition(() => reader.Watches == 3 && reader.ReadCount == 4);
            controller.Dispose();
            Assert.Equal(2, reader.Released);
        });
    }

    private static void WaitForQueueCondition(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (!condition() && DateTime.UtcNow < deadline) PumpMessages(TimeSpan.FromMilliseconds(15));
        Assert.True(condition());
    }

    private sealed class QueueDirectory : IDisposable
    {
        internal string FullName { get; } = Directory.CreateTempSubdirectory("queue-watch-").FullName;
        public void Dispose() => Directory.Delete(FullName, recursive: true);
    }

    private sealed class WatchReader : IPlaybackQueueCapability
    {
        private int _reads;
        internal int ReadCount => Volatile.Read(ref _reads);
        internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool FailFirstWatch { get; init; }
        internal int Watches { get; private set; }
        internal int Released { get; private set; }
        internal Action? Signal { get; private set; }
        internal Action? Fail { get; private set; }

        public IDisposable Watch(Action changed, Action failed)
        {
            Watches++;
            if (FailFirstWatch && Watches == 1) throw new DirectoryNotFoundException();
            Signal = changed;
            Fail = failed;
            return new Registration(this);
        }

        public async Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token)
        {
            Interlocked.Increment(ref _reads);
            await Ready.Task.WaitAsync(token);
            return new QueueSnapshot(new PlaybackQueue("Netease", []), -1);
        }

        private sealed class Registration(WatchReader reader) : IDisposable
        {
            public void Dispose() => reader.Released++;
        }
    }
}
