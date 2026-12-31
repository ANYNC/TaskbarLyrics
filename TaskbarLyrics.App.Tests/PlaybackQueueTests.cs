using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Fact]
    public void PlaybackQueueSilentControlOnlyUsesOneNativeStep()
    {
        QueueSong[] songs = [new(1,"1","清晨","歌手",100),new(2,"2","星空","歌手",180),
            new(3,"3","暖阳","歌手",180),new(4,"4","阳光","歌手",180)];
        var queue = new PlaybackQueue("QQMusic", songs);
        var track = new TrackInfo("", "星空", "歌手", "", "QQMusic", TimeSpan.FromSeconds(180));
        Assert.Equal(1, QueuePlayback.AdjacentStep(queue, songs[2], track, false));
        Assert.Equal(-1, QueuePlayback.AdjacentStep(queue, songs[0], track, false));
        Assert.Equal(0, QueuePlayback.AdjacentStep(queue, songs[3], track, false));
        Assert.Equal(0, QueuePlayback.AdjacentStep(queue, songs[1], track, false));
        Assert.Equal(0, QueuePlayback.AdjacentStep(queue, songs[2], null, false));
        Assert.Equal(0, QueuePlayback.AdjacentStep(queue, songs[2], track with { SourceApp = "Netease" }, false));
        Assert.Equal(0, QueuePlayback.AdjacentStep(new("QQMusic", [songs[1], songs[3]]), songs[3], track, false));
        var end = track with { Title = "阳光" };
        Assert.Equal(0, QueuePlayback.AdjacentStep(queue, songs[0], end, false));
        Assert.Equal(1, QueuePlayback.AdjacentStep(queue, songs[0], end, true));
    }

    [Fact]
    public void PlaybackQueueRequiresTheCorrectSourceAndIdentity()
    {
        QueueSong[] songs = [new(1,"7","清晨","歌手",100), new(2,"8","星空","歌手",180),
            new(3,"9","暖阳","歌手",180), new(4,"10","阳光","歌手",180)];
        Assert.True(NeteaseQueueBridge.ContainsOnlyOnce(new("Netease", songs), songs[2]));
        Assert.False(NeteaseQueueBridge.ContainsOnlyOnce(new("Netease", [.. songs, .. songs]), songs[2]));
        Assert.False(NeteaseQueueBridge.ContainsOnlyOnce(new("Netease", songs), songs[2] with { Id = "bad" }));
        var queue = new PlaybackQueue("Netease", songs);
        var track = new TrackInfo("", "清晨", "歌手", "", "Netease", TimeSpan.FromSeconds(100), "7");
        Assert.True(QueuePlayback.IsTarget(queue, songs[0], track));
        Assert.False(QueuePlayback.IsTarget(queue, songs[0], track with { SongId = "9" }));
        Assert.False(QueuePlayback.IsTarget(queue, songs[0], track with { SourceApp = "QQMusic" }));
        var duplicate = new PlaybackQueue("QQMusic", [songs[0], songs[0] with { Id = "99", Number = 2 }]);
        var qq = track with { SourceApp = "QQMusic", SongId = null };
        Assert.Equal(-1, duplicate.Find(qq));
    }

    [Fact]
    public async Task PlaybackQueueRemoveRequiresAnUnambiguousNativeQueue()
    {
        var first = new QueueSong(1, "01", "Title A", "Band", 181);
        var valid = first with { Id = "11" };
        Assert.False(QueueRemoval.CanRemove(new("Netease", [first]), first));
        Assert.False(QueueRemoval.CanRemove(new("Netease", [valid, valid with { Number = 2 }]), valid));
        Assert.False(QueueRemoval.CanRemove(new("QQMusic", [valid]), valid));
        Assert.True(QueueRemoval.CanRemove(new("Netease", [valid, valid with { Number = 2, Id = "12" }]), valid));
        var unsupported = await QueueRemoval.ExecuteAsync(new("QQMusic", [valid]), valid,
            CancellationToken.None);
        Assert.Equal(QueueActionResult.Unsupported, unsupported.Result);
    }

    [Fact]
    public async Task PlaybackQueueProbeRegisteredActionWithoutChangingTheQueue()
    {
        if (Environment.GetEnvironmentVariable("TBL_TEST_BETTERNCM_CHECK") != "1") return;
        var queue = PlaybackQueueReader.ReadNetease(CancellationToken.None)!.Value;
        var sample = queue.Songs.First(row => QueueRemoval.CanRemove(queue, row));
        var result = await NeteaseQueueBridge.ExchangeAsync(NeteaseQueueBridge.DirectoryPath, queue,
            sample, NeteaseQueueBridge.Command.CheckRemove, CancellationToken.None);
        Assert.Equal(NeteaseQueueBridge.Reply.Ready, result);
        Assert.True(queue.Songs.SequenceEqual(PlaybackQueueReader.ReadNetease(CancellationToken.None)!.Value.Songs));
    }
    [Theory]
    [InlineData("Netease")]
    [InlineData("QQMusic")]
    public void PlaybackQueueOnlyAcceptsTheSingleRequestedEdit(string player)
    {
        QueueSong a = new(1, "1", "Title A", "Band", 181), b = new(2, "2", "Title B", "Band", 210),
            c = new(3, "3", "Title C", "Band", 195);
        var saved = new PlaybackQueue(player, [a, b, c]);
        Assert.False(QueueRemoval.RemovedOnly(saved, b, saved));
        Assert.False(QueueRemoval.RemovedOnly(saved, b, new PlaybackQueue(player, [a, b])));
        Assert.False(QueueRemoval.RemovedOnly(saved, b, new PlaybackQueue(player, [c, a])));
        Assert.False(QueueRemoval.RemovedOnly(saved, b, new PlaybackQueue(player, [])));
        Assert.False(QueueRemoval.RemovedOnly(saved, b, new PlaybackQueue("Other", [a, c])));
        Assert.True(QueueRemoval.RemovedOnly(saved, b, new PlaybackQueue(player, [a, c with { Number = 2 }])));
    }
    [Fact]
    public void PlaybackQueueNetEasePreservesDisplayOrderNotShuffle()
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes("""
            {"list":[
              {"displayOrder":2,"track":{"id":2,"name":"La Mer","artists":[{"name":"B"}],"duration":190000}},
              {"displayOrder":1,"track":{"id":1,"name":"La Mer","artists":[{"name":"B"}],"duration":190000}},
              {"displayOrder":0,"track":{"id":3,"name":"C","artists":[{"name":"D"},{"name":"","alias":["E"]}],"duration":191100}}
            ]}
            """));
        var queue = PlaybackQueueReader.FromNetEase(input, CancellationToken.None)!.Value;
        Assert.Equal(["3", "1", "2"], queue.Songs.Select(s => s.Id));
        Assert.Equal("D / E", queue.Songs[0].Artist);
        Assert.Equal("3:11", queue.Songs[0].Time);
        var track = new TrackInfo("a", "La Mer", "B", "", "Netease", TimeSpan.FromSeconds(190));
        Assert.Equal(-1, queue.Find(track));
        Assert.Equal(2, queue.Find(track with { SongId = "2" }));
        Assert.Equal(-1, queue.Find(track with { SongId = "2", SourceApp = "QQMusic" }));
    }

    [Fact]
    public void PlaybackQueueQQOnlyReadsTheActualQueueAndPreservesRepeats()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE Cat (Cat_nCatID INTEGER, Cat_nType INTEGER, Cat_strCatName TEXT, Cat_textSongs TEXT);
            CREATE TABLE SongInfo (dwSigID INTEGER, nWebID INTEGER, wcsTitle TEXT, wcsAuthor TEXT, nDuration INTEGER);
            INSERT INTO Cat VALUES(1,0,'我喜欢','7'),(973,0,'最近播放','5,7'),(985,0,'播放队列','7,5,7');
            INSERT INTO SongInfo VALUES(5,111,'Moon','Alex',221),(7,222,'River','A/B',210);
            """;
        cmd.ExecuteNonQuery();
        var queue = PlaybackQueueReader.FromQq(db, CancellationToken.None)!.Value;
        Assert.Equal(["River", "Moon", "River"], queue.Songs.Select(s => s.Title));
        Assert.Equal([1, 2, 3], queue.Songs.Select(s => s.Number));
        Assert.Equal(1, queue.Find(new TrackInfo("", "Moon", "Alex", "", "QQMusic", TimeSpan.Zero)));
        cmd.CommandText = "DELETE FROM Cat WHERE Cat_nCatID=985";
        cmd.ExecuteNonQuery();
        Assert.Null(PlaybackQueueReader.FromQq(db, CancellationToken.None));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void PlaybackQueueAlignsWithRailAndFlipsAtWorkAreaEdges(double scale)
    {
        var work = new Rect(-2560, -300, 2560, 1400);
        var card = new Rect(-1800, 500, 408 * scale, 124 * scale);
        var result = PlaybackQueueWindow.Place(card, work, scale);
        Assert.Equal(card.Right + 8 * scale, result.Left);
        Assert.Equal(card.Bottom, result.Bottom);
        card.X = -card.Width;
        var left = PlaybackQueueWindow.Place(card, work, scale);
        Assert.Equal(card.Left - 8 * scale, left.Right);
        Assert.True(work.Contains(left));
        Assert.True(work.Contains(PlaybackQueueWindow.Place(new Rect(-2500, -295, 408, 124), work, scale)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlaybackQueueOpensAsOwnedWindowAndClosesWithTheRail(bool floating)
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
            controller.Update(ExtensionContext(ExtensionTrack()));
            Window host = floating
                ? new FloatingPlayerExtensionsWindow(controller)
                {
                    CreateQueueMaterial = () => new FloatingMaterialFallbackWindow(),
                    GroupBounds = new Rect(200, 450, 408, 146)
                }
                : new LyricsControlPanelWindow(_ => { }, _ => { }, controller);
            try
            {
                host.Show();
                if (host is FloatingPlayerExtensionsWindow rail) rail.SetPanelVisible(true, immediate: true);
                var size = host.RenderSize;
                var button = Assert.IsType<Button>(host.FindName("PlaybackQueueButton"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var queue = Assert.Single(host.OwnedWindows.OfType<PlaybackQueueWindow>());
                WaitForVisibleQueue(queue);
                Assert.True(controller.State.QueueOpen);
                Assert.Equal("accent", button.Tag);
                Assert.Equal(size, host.RenderSize);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(controller.State.QueueOpen);
                Assert.False(queue.IsVisible);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(controller.State.QueueOpen);
                controller.Update(null);
                Assert.Empty(host.OwnedWindows.OfType<PlaybackQueueWindow>());
            }
            finally { host.Close(); }
        });
    }

    private sealed class QueueStub(QueueSnapshot snapshot) : IPlaybackQueueCapability
    {
        internal TaskCompletionSource<PlayResult> Sent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<QueueSong> Calls { get; } = [];
        public Task<PlayResult> PlayAsync(PlayerExtensionContext context, QueueSnapshot expected, QueueSong song,
            CancellationToken token)
        {
            Calls.Add(song);
            Started.SetResult(token);
            return Sent.Task;
        }

        public Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token) =>
            Task.FromResult<QueueSnapshot?>(snapshot);
    }

    [Fact]
    public async Task PlaybackQueueRejectsUnsupportedAndStaleCommandsAndCancelsPendingPlay()
    {
        var first = new QueueSong(1, "1", "Title", "Artist", 210);
        var second = new QueueSong(2, "2", "Target", "Artist", 213);
        var snapshot = new QueueSnapshot(new("Netease", [first, second]), 0, Playable: new HashSet<int> { 2 });
        var stub = new QueueStub(snapshot);
        using var controller = new PlaybackQueueController(stub, ExtensionContext(ExtensionTrack()));
        await controller.RefreshAsync();
        await controller.ExecuteAsync(snapshot, first, false);
        await controller.ExecuteAsync(snapshot with { Current = -1 }, second, false);
        Assert.Empty(stub.Calls);
        var pending = controller.ExecuteAsync(snapshot, second, false);
        var token = await stub.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await controller.ExecuteAsync(snapshot, second, false);
        Assert.Equal(second, Assert.Single(stub.Calls));
        controller.Dispose();
        Assert.True(token.IsCancellationRequested);
        stub.Sent.SetResult(PlayResult.Confirmed);
        await pending;
        Assert.Null(controller.Snapshot);
    }

    [Fact]
    public void PlaybackQueueClosesOnSessionReplacementOrSwitchOff()
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel(new StubExtensionActions(), out var controller);
            var context = ExtensionContext(ExtensionTrack());
            controller.Update(context);
            controller.SetVisible(true);
            Assert.Null(controller.Queue);
            var queue = controller.OpenQueue();
            Assert.NotNull(queue);
            var closed = false;
            queue.Closed += () => closed = true;
            controller.Update(context with { SessionRevision = 2 });
            Assert.True(closed);
            Assert.False(controller.State.QueueOpen);
            Assert.NotNull(controller.OpenQueue());
            controller.Configure(new AppSettings { ShowPlayerExtensions = false });
            Assert.Null(controller.Queue);
            Assert.Null(controller.OpenQueue());
        });
    }

    [Fact]
    public void PlaybackQueueCompactRowsSearchAndMenusFollowCapabilities()
    {
        RunSta(() =>
        {
            var songs = Enumerable.Range(1, 24).Select(i => new QueueSong(i, i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                i switch { 11 => "暮色车站", 12 => "晚风经过的街道", 13 => "河岸来信", 14 => "雨后的蓝色", 15 => "下一站，山谷",
                    16 => "在夏天结束之前再去看一次海", 17 => "海边日记", _ => new string('长', 75) },
                i switch { 11 => "林屿", 12 => "夏夏", 13 => "林屿 / 白帆", 14 => "江林", 15 => "远行乐队",
                    16 => "夏夏 / 陈蓝", _ => "星野" }, 180 + i)).ToArray();
            var snapshot = new QueueSnapshot(new PlaybackQueue("Netease", songs), 11, true,
                new HashSet<int> { 11, 13 }, new HashSet<int> { 11 });
            using var controller = new PlaybackQueueController(new QueueStub(snapshot), ExtensionContext(ExtensionTrack()));
            var window = new PlaybackQueueWindow(controller);
            try
            {
                window.Surface.Background = (System.Windows.Media.Brush)window.Resources["MenuSurface"];
                window.ShowActivated = false;
                window.Show();
                window.Measure(new System.Windows.Size(360, 224));
                window.Arrange(new Rect(0, 0, 360, 224));
                CompleteStartupPanel(window.Dispatcher.InvokeAsync(controller.RefreshAsync).Task.Unwrap());
                window.UpdateLayout();
                Assert.Equal(24, window.Songs.Items.Count);
                var current = Assert.IsType<QueueRow>(window.Songs.SelectedItem);
                Assert.True(current.Current);
                Assert.Equal(12, current.Song.Number);
                Assert.Equal([true, true, false], window.BuildMenu(snapshot, current).Items.Cast<MenuItem>().Select(i => i.IsEnabled));
                Assert.Equal([false, true, false], window.BuildMenu(snapshot, (QueueRow)window.Songs.Items[1]).Items.Cast<MenuItem>().Select(i => i.IsEnabled));
                Assert.Equal([true, true, true], window.BuildMenu(snapshot, (QueueRow)window.Songs.Items[10]).Items.Cast<MenuItem>().Select(i => i.IsEnabled));
                Assert.Equal(360, window.ActualWidth);
                var scroller = Assert.IsType<ScrollViewer>(window.Songs.Template.FindName("RowsScroll", window.Songs));
                Assert.Equal(5 * PlaybackQueueWindow.RowHeight, scroller.ViewportHeight);
                var presenter = Assert.IsType<ScrollContentPresenter>(scroller.Template.FindName("PART_ScrollContentPresenter", scroller));
                var scrollBar = Assert.IsType<System.Windows.Controls.Primitives.ScrollBar>(scroller.Template.FindName("PART_VerticalScrollBar", scroller));
                Assert.Equal(8d, scrollBar.ActualWidth);
                var presenterRight = presenter.TransformToAncestor(window.Surface).Transform(new System.Windows.Point(presenter.ActualWidth, 0)).X;
                var scrollBarLeft = scrollBar.TransformToAncestor(window.Surface).Transform(new System.Windows.Point(0, 0)).X;
                Assert.True(presenterRight <= scrollBarLeft, $"Row presenter right ({presenterRight}) overlaps scrollbar left ({scrollBarLeft}).");
                if (Environment.GetEnvironmentVariable("TBL_QUEUE_PREVIEW") is { Length: > 0 } output)
                {
                    scrollBar.BeginAnimation(UIElement.OpacityProperty, null);
                    scrollBar.Opacity = 1;
                    window.UpdateLayout();
                    var bitmap = new RenderTargetBitmap(540, 336, 144, 144, PixelFormats.Pbgra32);
                    bitmap.Render(window.Surface);
                    scrollBar.ClearValue(UIElement.OpacityProperty);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(output);
                    encoder.Save(stream);
                }
                window.Search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.Filter.Text = "来信 白帆";
                Assert.Equal(13, Assert.Single(window.Songs.Items.Cast<QueueRow>()).Song.Number);
                window.Filter.Text = "#16";
                Assert.Equal(16, Assert.Single(window.Songs.Items.Cast<QueueRow>()).Song.Number);
                window.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(24, window.Songs.Items.Count);
            }
            finally { window.Close(); }
            Assert.Null(window.Songs.ItemsSource);
        });
    }

    [Fact]
    public void QueueScrollThumbHeightKeepsMinimumWithoutClippingLongLists()
    {
        var converter = new QueueScrollThumbHeightConverter();
        var longThumb = Assert.IsType<double>(converter.Convert([234d, 7d, 517d], typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        var shortThumb = Assert.IsType<double>(converter.Convert([234d, 7d, 17d], typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        var invalidThumb = Assert.IsType<double>(converter.Convert([0d, 0d, 0d], typeof(double), null!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(28d, longThumb);
        Assert.True(shortThumb > 28d && shortThumb < 234d);
        Assert.Equal(28d, invalidThumb);
    }

    [Fact]
    public void PlaybackQueueScrollSuppressesRowHoverUntilPointerMoves()
    {
        RunSta(() =>
        {
            var songs = Enumerable.Range(1, 24).Select(i => new QueueSong(i, i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Track {i}", $"Artist {i}", 180 + i)).ToArray();
            var snapshot = new QueueSnapshot(new PlaybackQueue("Netease", songs), 11, true, new HashSet<int> { 11, 13 });
            using var controller = new PlaybackQueueController(new QueueStub(snapshot), ExtensionContext(ExtensionTrack()));
            var window = new PlaybackQueueWindow(controller);
            try
            {
                window.ShowActivated = false;
                window.Show();
                window.Measure(new System.Windows.Size(360, 224));
                window.Arrange(new Rect(0, 0, 360, 224));
                CompleteStartupPanel(window.Dispatcher.InvokeAsync(controller.RefreshAsync).Task.Unwrap());
                window.UpdateLayout();
                Assert.False(window.SuppressRowHover);

                var scroller = Assert.IsType<ScrollViewer>(window.Songs.Template.FindName("RowsScroll", window.Songs));
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 2);
                window.UpdateLayout();
                Assert.True(window.SuppressRowHover);

                var origin = new System.Windows.Point(100, 100);
                window.BeginScrollHoverSuppression(origin, 1000);
                // Zero-delta and sub-threshold moves stay suppressed after the grace window.
                window.HandlePointerMove(origin, 1200);
                window.HandlePointerMove(new System.Windows.Point(101.5, 100), 1200);
                Assert.True(window.SuppressRowHover);

                // Small drift during active scroll grace window stays suppressed.
                window.HandlePointerMove(new System.Windows.Point(104, 100), 1050);
                Assert.True(window.SuppressRowHover);

                // Deliberate move during active scroll clears suppression.
                window.HandlePointerMove(new System.Windows.Point(112, 100), 1050);
                Assert.False(window.SuppressRowHover);

                // Normal move (>= 2 DIP) after grace window clears suppression.
                window.BeginScrollHoverSuppression(origin, 2000);
                window.HandlePointerMove(new System.Windows.Point(102, 100), 2200);
                Assert.False(window.SuppressRowHover);

                // Clicking inside the song list clears suppression immediately.
                window.BeginScrollHoverSuppression(origin, 3000);
                window.Songs.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent });
                Assert.False(window.SuppressRowHover);

                // Dragging the scrollbar thumb keeps hover suppressed even across large moves until drag ends and pointer moves.
                var scrollBar = Assert.IsType<System.Windows.Controls.Primitives.ScrollBar>(scroller.Template.FindName("PART_VerticalScrollBar", scroller));
                var track = Assert.IsType<System.Windows.Controls.Primitives.Track>(scrollBar.Template.FindName("PART_Track", scrollBar));
                var thumb = Assert.IsType<System.Windows.Controls.Primitives.Thumb>(track.Thumb);
                thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0));
                Assert.True(window.SuppressRowHover);
                window.HandlePointerMove(new System.Windows.Point(350, 220), 4000);
                Assert.True(window.SuppressRowHover);
                thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, 40, false));
                Assert.True(window.SuppressRowHover);
                var afterOrigin = Mouse.GetPosition(window);
                window.HandlePointerMove(new System.Windows.Point(afterOrigin.X + 20, afterOrigin.Y), Environment.TickCount64 + 500);
                Assert.False(window.SuppressRowHover);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void PlaybackQueuePlacementSupportsResizedHeightAndPanelMinimum(double scale)
    {
        var work = new Rect(0, 0, 1920 * scale, 1040 * scale);
        var taskbarCard = new Rect(500 * scale, 880 * scale, 408 * scale, 124 * scale);
        var floatingCard = new Rect(500 * scale, 858 * scale, 462 * scale, 146 * scale);

        // Growing upward preserves the bottom anchor with the adjacent panel.
        var taller = PlaybackQueueWindow.Place(taskbarCard, work, scale, 420);
        Assert.Equal(Math.Round(420 * scale), taller.Height);
        Assert.Equal(taskbarCard.Bottom, taller.Bottom);

        // Shrinking below the panel minimum clamps to the panel's own height and aligns top/bottom.
        var taskbarMin = PlaybackQueueWindow.Place(taskbarCard, work, scale, 80);
        Assert.Equal(taskbarCard.Height, taskbarMin.Height);
        Assert.Equal(taskbarCard.Top, taskbarMin.Top);
        Assert.Equal(taskbarCard.Bottom, taskbarMin.Bottom);

        var floatingMin = PlaybackQueueWindow.Place(floatingCard, work, scale, 80);
        Assert.Equal(floatingCard.Height, floatingMin.Height);
        Assert.Equal(floatingCard.Top, floatingMin.Top);
        Assert.Equal(floatingCard.Bottom, floatingMin.Bottom);

        // Default placement shows exactly 5 songs (224 DIP height).
        Assert.Equal(Math.Round(PlaybackQueueWindow.DefaultHeightDip * scale), PlaybackQueueWindow.Place(taskbarCard, work, scale).Height);

        // Upward drag caps at available headroom above the anchored bottom; downward drag caps at MinHeightPx.
        var startHeight = Math.Round(PlaybackQueueWindow.DefaultHeightDip * scale);
        var maxUp = PlaybackQueueWindow.ComputeResizedHeightPx(
            startHeight, 700 * scale, -500 * scale, taskbarCard, work, scale, bottomAnchored: true, taskbarCard.Bottom);
        Assert.Equal(taskbarCard.Bottom - work.Top, maxUp);
        var maxDown = PlaybackQueueWindow.ComputeResizedHeightPx(
            startHeight, 700 * scale, 1200 * scale, floatingCard, work, scale, bottomAnchored: true, floatingCard.Bottom);
        Assert.Equal(floatingCard.Height, maxDown);
    }

    [Fact]
    public void PlaybackQueuePixelScrollAndSmoothWheelAreStepless()
    {
        RunSta(() =>
        {
            var songs = Enumerable.Range(1, 30).Select(i => new QueueSong(i, i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                $"Track {i}", $"Artist {i}", 180 + i)).ToArray();
            var snapshot = new QueueSnapshot(new PlaybackQueue("Netease", songs), 0, true, new HashSet<int> { 1, 2 });
            using var controller = new PlaybackQueueController(new QueueStub(snapshot), ExtensionContext(ExtensionTrack()));
            var window = new PlaybackQueueWindow(controller);
            try
            {
                PlaybackQueueWindow.ResetSessionHeight();
                window.ShowActivated = false;
                window.Show();
                window.Measure(new System.Windows.Size(360, 224));
                window.Arrange(new Rect(0, 0, 360, 224));
                CompleteStartupPanel(window.Dispatcher.InvokeAsync(controller.RefreshAsync).Task.Unwrap());
                window.UpdateLayout();

                Assert.True(VirtualizingPanel.GetIsVirtualizing(window.Songs));
                Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(window.Songs));

                var scroller = Assert.IsType<ScrollViewer>(window.Songs.Template.FindName("RowsScroll", window.Songs));
                scroller.ScrollToVerticalOffset(17.5);
                window.UpdateLayout();
                // VirtualizingStackPanel rounds sub-pixel offsets to device pixels (18 instead of 0/34 row snaps).
                Assert.InRange(scroller.VerticalOffset, 16.5, 18.5);

                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                {
                    RoutedEvent = UIElement.PreviewMouseWheelEvent
                };
                window.Songs.RaiseEvent(wheel);
                Assert.True(wheel.Handled);
                Assert.True(window.SuppressRowHover);

                var start = scroller.VerticalOffset;
                var target = Math.Min(scroller.ScrollableHeight, start + 76d);
                Assert.True(window.StepSmoothScroll(0.016));
                window.UpdateLayout();
                Assert.InRange(scroller.VerticalOffset, start + 1d, target - 1d);

                var steps = 0;
                while (window.StepSmoothScroll(0.016) && steps++ < 60)
                {
                    window.UpdateLayout();
                }
                window.UpdateLayout();
                Assert.InRange(scroller.VerticalOffset, target - 1d, target + 1d);
            }
            finally
            {
                window.Close();
                PlaybackQueueWindow.ResetSessionHeight();
            }
        });
    }
}
