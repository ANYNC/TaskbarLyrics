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
    public void PlaybackQueueFollowsTheExistingExtensionSwitchAndPlayer()
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel();
            // Keep the list folded. This test exercises layout, never the local player.
            panel.SetExpanded(false);
            panel.StartQueue(900);
            Assert.Equal(Visibility.Collapsed, panel.QueueCard.Visibility);
            Assert.Equal(124, panel.Height);
            var track = ExtensionTrack("Netease");
            panel.UpdateTrack(track, true, null, null, false, default);
            panel.UpdatePlayerExtensions(ExtensionContext(track));
            Assert.Equal(Visibility.Visible, panel.QueueCard.Visibility);
            Assert.Equal(172, panel.Height);
            Assert.Equal(panel.Width, panel.QueueCard.Width);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = false });
            Assert.Equal(Visibility.Collapsed, panel.QueueCard.Visibility);
            Assert.Equal(360, panel.Width);
            Assert.Equal(124, panel.Height);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            Assert.Equal(Visibility.Visible, panel.QueueCard.Visibility);
            panel.UpdateTrack(track with { SourceApp = "Spotify" }, true, null, null, false, default);
            Assert.Equal(Visibility.Collapsed, panel.QueueCard.Visibility);
            Assert.Equal(124, panel.Height);
        });
    }

    [Theory]
    [InlineData("Netease")]
    [InlineData("QQMusic")]
    public void PlaybackQueueDoubleClickSearchKeyboardAndContextMenuUseTheOriginalRow(string source)
    {
        RunSta(() =>
        {
            // Match a real WPF input event, including async continuation on its dispatcher.
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var calls = new System.Collections.Concurrent.ConcurrentQueue<(string Source, int Number, bool Current)>();
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { });
            panel.SendQueuePlay = (q, song, current, _, _) =>
            {
                calls.Enqueue((q.Source, song.Number, current));
                return Task.FromResult(PlayResult.Confirmed);
            };
            QueueSong[] songs = [new(1,"1","清晨","甲",202),new(2,"2","白帆","夏遥",210),
                new(3,"3","林间月光","夏遥",202),new(4,"4","夏天","乙",199)];
            var track = ExtensionTrack(source) with { Title = songs[0].Title, Artist = "甲", SongId = "1" };
            var queue = new PlaybackQueue(source, songs);
            panel.UpdateTrack(track, true, null, null, false, PlayerSourceBadgeResolver.Resolve(source, new AppSettings()));
            panel.PresentQueue(queue, track);
            Assert.Equal(source == "QQMusic" ? Visibility.Visible : Visibility.Collapsed, panel.QueuePlayStatus.Visibility);
            panel.PressQueueRow(songs[1], 1);
            Assert.Equal(1, panel.QueueList.SelectedIndex);
            Assert.Equal(1, panel.QueueList.Tag);
            panel.PressQueueRow(songs[2], 2);
            Assert.Empty(calls);
            panel.PressQueueRow(songs[2], 1);
            panel.PressQueueRow(songs[2], 2);
            WaitForCall(1);
            Assert.Equal(1, panel.QueueList.Tag);
            panel.QueueFilter.Text = "夏遥 月光";
            Assert.Single(panel.QueueList.Items);
            Assert.Equal(songs[2], panel.QueueList.SelectedItem);
            panel.QueueFilter.Text = "夏遥";
            Assert.True(panel.NavigateQueue(Key.Down));
            Assert.True(panel.NavigateQueue(Key.Enter, true));
            Assert.Single(calls);
            Assert.True(panel.NavigateQueue(Key.Enter));
            WaitForCall(2);
            panel.QueueFilter.Text = "#4";
            Assert.Equal(songs[3], panel.QueueList.SelectedItem);
            Assert.True(panel.NavigateQueue(Key.Enter));
            WaitForCall(3);
            var menu = panel.BuildQueueMenu(songs[0], queue);
            ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            WaitForCall(4);
            Assert.Equal([(source, 3, false), (source, 3, false), (source, 4, false), (source, 1, true)], calls.ToArray());
            panel.QueueFilter.Text = "no-match";
            Assert.False(panel.NavigateQueue(Key.Enter));
            Assert.Equal(source == "QQMusic" ? Visibility.Visible : Visibility.Collapsed, panel.QueuePlayStatus.Visibility);
            void WaitForCall(int count)
            {
                for (var i = 0; i < 45 && (calls.Count < count || panel.QueuePlayStatus.Text == Text.T("UI_QueueSwitching")); i++)
                    PumpMessages(TimeSpan.FromMilliseconds(15));
                Assert.Equal(count, calls.Count);
                Assert.NotEqual(Text.T("UI_QueueSwitching"), panel.QueuePlayStatus.Text);
            }
        });
    }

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
        Assert.True(QueuePlayback.Contains(queue, "Netease", songs[2]));
        Assert.False(QueuePlayback.Contains(queue, "QQMusic", songs[2]));
        Assert.False(QueuePlayback.Contains(queue, "Netease", songs[2] with { Id = "11" }));
        Assert.True(QueuePlayback.Matches(queue, songs[0], track));
        Assert.False(QueuePlayback.Matches(queue, songs[0], track with { SongId = "9" }));
        Assert.False(QueuePlayback.Matches(queue, songs[0], track with { SourceApp = "QQMusic" }));
        var duplicate = new PlaybackQueue("QQMusic", [songs[0], songs[0] with { Id = "99", Number = 2 }]);
        var qq = track with { SourceApp = "QQMusic", SongId = null };
        Assert.Equal(-1, duplicate.Find(qq));
        Assert.Equal(1, duplicate.Find(qq, duplicate.Songs[1]));
        Assert.False(QueuePlayback.Matches(duplicate, duplicate.Songs[1], qq));
        Assert.True(QueuePlayback.Matches(duplicate, duplicate.Songs[1], qq, true));
        Assert.False(QueuePlayback.Matches(duplicate, duplicate.Songs[1], qq with { Artist = "另一位" }, true));
    }

    [Theory]
    [InlineData("Netease")]
    [InlineData("QQMusic")]
    public void PlaybackQueueLongTitlesNeverMoveTheCardsOrClipControls(string source)
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions { Status = FavoriteStatus.Liked };
            var adapter = new TestExtensionAdapter(actions, sourceApp: source,
                settingsSourceId: AppCompositionRoot.BuiltInPlayerExtensions.Find(source)!.SettingsSourceId);
            var controller = new PlayerExtensionController(new PlayerExtensionRegistry([adapter]));
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { }, controller);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            var songs = Enumerable.Range(1, 924).Select(n => new QueueSong(n,
                n.ToString(System.Globalization.CultureInfo.InvariantCulture),
                n == 17 ? "Bright Morning by the Sea" : "标题 " + n,
                n == 17 ? "Test Artist" : "歌手", 210)).ToArray();
            songs[13] = songs[13] with { Title = new string('长', 94), Artist = new string('人', 75) };
            songs[17] = songs[17] with { Title = "山谷里的清晨", Artist = "示例歌手" };
            songs[19] = songs[19] with { Title = new string('W', 307), Artist = new string('A', 80) };
            songs[521] = songs[521] with { Title = new string('曲', 85), Artist = new string('艺', 90) };
            if (Environment.GetEnvironmentVariable("TBL_TEST_LOCAL_QUEUE") == "1")
            {
                var actual = new PlaybackQueueReader().Read(source, CancellationToken.None);
                Assert.NotNull(actual);
                songs = actual.Value.Songs;
                Assert.True(songs.Length > 530);
            }
            var queue = new PlaybackQueue(source, songs);
            panel.VisualRoot.Opacity = 1;
            panel.QueueCard.Visibility = Visibility.Visible;
            panel.SetExpanded(true);
            var nativeWindow = Environment.GetEnvironmentVariable("TBL_TEST_NATIVE_LAYOUT") == "1";
            if (nativeWindow)
            {
                // Exercise layout rounding at the desktop's true DPI, without taking focus.
                panel.ShowActivated = false;
                panel.Opacity = 0;
                panel.Show();
                PumpMessages(TimeSpan.FromMilliseconds(80));
            }
            controller.SetVisible(true);
            foreach (var index in new[] { 16, 17, 521, songs.Length - 1, 13, 0 })
            {
                var active = songs[index];
                var track = ExtensionTrack(source) with { Title = active.Title, Artist = active.Artist, SongId = active.Id };
                panel.UpdateTrack(track, true, null, null, false, PlayerSourceBadgeResolver.Resolve(source, new AppSettings()));
                panel.UpdatePlayerExtensions(ExtensionContext(track, PlaybackOrder.RepeatList, true, true));
                panel.PresentQueue(queue, track);
                Layout();
                var scroll = (ScrollViewer)panel.QueueList.Template.FindName("RowsScroll", panel.QueueList);
                var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
                CheckFrame();
                scroll.ScrollToVerticalOffset(Math.Max(0, index - 4));
                Layout();
                CheckFrame();
                Assert.Equal((double)Math.Max(0, index - 4), scroll.VerticalOffset, 3);
                Assert.Equal(5, scroll.ViewportHeight, 3);
                scroll.ScrollToVerticalOffset(Math.Min(index + 2, songs.Length - 5));
                Layout();
                CheckFrame();
                Assert.Equal((double)Math.Min(index + 2, songs.Length - 5), scroll.VerticalOffset, 3);

                void Layout()
                {
                    var size = new System.Windows.Size(panel.Width, panel.Height);
                    if (!nativeWindow)
                    {
                        panel.VisualRoot.Measure(size);
                        panel.VisualRoot.Arrange(new Rect(size));
                    }
                    panel.VisualRoot.UpdateLayout();
                    PumpMessages(TimeSpan.FromMilliseconds(20));
                    panel.VisualRoot.UpdateLayout();
                }
                void CheckFrame()
                {
                    var root = panel.VisualRoot;
                    Rect Bounds(FrameworkElement e) => new(e.TranslatePoint(default, root), e.RenderSize);
                    var queueBounds = Bounds(panel.QueueCard);
                    var player = Bounds(panel.Surface);
                    var tools = Bounds(panel.PlayerExtensions);
                    var state = $"track={index + 1} queue={queueBounds} player={player} tools={tools} bar={Bounds(bar)}";
                    Assert.True(Math.Abs(queueBounds.Width - 408) < .05 && Math.Abs(player.X) < .05 &&
                        Math.Abs(tools.X - 368) < .05 && Math.Abs(tools.Right - 408) < .05, state);
                    Assert.Equal(Visibility.Visible, bar.Visibility);
                    Assert.True(queueBounds.Contains(Bounds(bar)) && bar.ActualWidth is >= 9 and <= 11, state);
                    var rail = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
                    Assert.True(rail.Thumb.ActualHeight >= 20 && rail.Thumb.ActualWidth >= 8, state);
                    Assert.True(Bounds(panel.QueueHeadings).Bottom <= Bounds(panel.QueueList).Top + 0.1, state);
                    foreach (var label in new[] { panel.QueueNumberHeading, panel.QueueSongHeading, panel.QueueArtistHeading, panel.QueueTimeHeading })
                        Assert.True(queueBounds.Contains(Bounds(label)) && label.ActualHeight > 10 && !string.IsNullOrEmpty(label.Text), state);
                    foreach (var button in new[] {panel.OpenPlayerButton, panel.FavoriteStatus, panel.PlaybackOrderButton,
                        panel.OpenPlayerSettingsButton})
                        Assert.True(tools.Contains(Bounds(button)) && button.ActualWidth >= 28, state);
                    foreach (var button in new[] { panel.SearchQueue, panel.LocateQueue, panel.ExpandQueue })
                        Assert.True(queueBounds.Contains(Bounds(button)), state);
                    Assert.True(Bounds(panel.QueueList).Bottom <= queueBounds.Bottom - 6, state);
                    Assert.True(Bounds(panel.SeekSlider).Right < player.Right, state);
                }
            }
        });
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
            new PlaybackQueueReader(), CancellationToken.None);
        Assert.Equal(QueueActionResult.Unsupported, unsupported.Result);
    }

    [Fact]
    public async Task PlaybackQueueProbeRegisteredActionWithoutChangingTheQueue()
    {
        if (Environment.GetEnvironmentVariable("TBL_TEST_BETTERNCM_CHECK") != "1") return;
        var reader = new PlaybackQueueReader();
        var queue = reader.Read("Netease", CancellationToken.None)!.Value;
        var sample = queue.Songs.First(row => QueueRemoval.CanRemove(queue, row));
        var result = await NeteaseQueueBridge.ExchangeAsync(NeteaseQueueBridge.DirectoryPath, queue,
            sample, NeteaseQueueBridge.Command.CheckRemove, CancellationToken.None);
        Assert.Equal(NeteaseQueueBridge.Reply.Ready, result);
        Assert.True(queue.Songs.SequenceEqual(reader.Read("Netease", CancellationToken.None)!.Value.Songs));
    }

    [Theory]
    [InlineData("Netease")]
    [InlineData("QQMusic")]
    public void PlaybackQueueRemoveUsesTheOriginalFilteredRowAndNeverOpensAPlayer(string source)
    {
        RunSta(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { });
            QueueSong[] songs = [new(1,"1","Song","A",200),new(2,"2","Other","B",230),
                new(3,"3","Song","C",190),new(4,"4","Song","D",187)];
            var initial = new PlaybackQueue(source, songs);
            var updated = new PlaybackQueue(source, [songs[0], songs[1], songs[3] with { Number = 3 }]);
            var track = ExtensionTrack(source) with { SongId = "1", Title = "Song", Artist = "A" };
            panel.UpdateTrack(track, true, null, null, false, PlayerSourceBadgeResolver.Resolve(source, new AppSettings()));
            panel.PresentQueue(initial, track);
            panel.SearchQueue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.QueueFilter.Text = "Song";
            panel.PressQueueRow(songs[2], 1);
            Assert.Equal(1, panel.QueueList.SelectedIndex);
            var menu = panel.BuildQueueMenu(songs[2], initial);
            var remove = (MenuItem)menu.Items[3];
            var calls = new System.Collections.Concurrent.ConcurrentQueue<QueueSong>();
            panel.RemoveQueueItem = (queue, row, _, _) =>
            {
                calls.Enqueue(row);
                return Task.FromResult<(QueueActionResult, PlaybackQueue?)>((QueueActionResult.Removed, updated));
            };
            remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            remove.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(source == "Netease", remove.IsEnabled);
            if (source == "QQMusic")
            {
                Assert.Empty(calls);
                Assert.Equal(3, panel.QueueList.Items.Count);
                Assert.Equal(Visibility.Collapsed, panel.QueueEditStatus.Visibility);
                return;
            }
            for (var i = 0; i < 60 && panel.QueueList.Items.Count == 3; i++) PumpMessages(TimeSpan.FromMilliseconds(15));
            Assert.Equal(songs[2], Assert.Single(calls));
            Assert.Equal("Song", panel.QueueFilter.Text);
            Assert.Equal(Visibility.Visible, panel.SearchBox.Visibility);
            Assert.Equal(2, panel.QueueList.Items.Count);
            Assert.Equal("2 / 3", panel.QueueCount.Text);
            Assert.Equal(updated.Songs[2], panel.QueueList.SelectedItem);
            Assert.Equal(1, panel.QueueList.Tag);
            Assert.Equal(Text.T("UI_QueueRemoved"), panel.QueueEditStatus.Text);
        });
    }

    [Theory]
    [InlineData("Netease")]
    [InlineData("QQMusic")]
    public void PlaybackQueueOnlyAcceptsTheSingleRequestedEdit(string player)
    {
        QueueSong a = new(1, "1", "Title A", "Band", 181), b = new(2, "2", "Title B", "Band", 210),
            c = new(3, "3", "Title C", "Band", 195);
        var saved = new PlaybackQueue(player, [a, b, c]);
        var duplicate = new PlaybackQueue(player, [a, b, b with { Number = 3, Id = "4" }]);
        Assert.True(NativePlaybackQueue.CanTarget(saved, b, saved));
        Assert.False(NativePlaybackQueue.CanTarget(duplicate, b, duplicate));
        Assert.False(NativePlaybackQueue.CanTarget(saved, b, new PlaybackQueue(player, [a, c, b])));
        Assert.False(NativePlaybackQueue.CanTarget(saved, b, null));
        Assert.True(NativePlaybackQueue.MatchesRow("Title B Tag: VIP Band 03:30", b));
        Assert.False(NativePlaybackQueue.MatchesRow("Title BB Tag: VIP Band 03:30", b));
        Assert.False(NativePlaybackQueue.MatchesRow("Title B Tag: VIP Band2 03:30", b));
        Assert.False(NativePlaybackQueue.MatchesRow("Title B Band 04:30", b));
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
    [InlineData("Netease", 1.0)]
    [InlineData("Netease", 1.5)]
    [InlineData("QQMusic", 1.25)]
    [InlineData("QQMusic", 2.0)]
    public void PlaybackQueueLayoutSearchAndCollapse(string source, double scale)
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions { Status = FavoriteStatus.Liked };
            var adapter = new TestExtensionAdapter(actions, sourceApp: source,
                settingsSourceId: AppCompositionRoot.BuiltInPlayerExtensions.Find(source)!.SettingsSourceId);
            var controller = new PlayerExtensionController(new PlayerExtensionRegistry([adapter]));
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { }, controller);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            var songs = Enumerable.Range(1, 924).Select(n =>
                new QueueSong(n, n.ToString(System.Globalization.CultureInfo.InvariantCulture), "曲目 " + n, "歌手", 215)).ToArray();
            songs[10] = new(11, "11", "暮色车站", "林屿", 206);
            songs[11] = new(12, "12", "晚风经过的街道", "夏遥", 248);
            songs[12] = new(13, "13", "海岸线以北", "林屿 / 白帆", 223);
            songs[13] = new(14, "14", "雨后的蓝色", "江林", 238);
            songs[14] = new(15, "15", "下一站，山谷", "远行乐队", 190);
            var track = ExtensionTrack(source) with { Title = songs[11].Title, Artist = songs[11].Artist, SongId = "12" };
            panel.UpdateTrack(track, true, null, null, false, PlayerSourceBadgeResolver.Resolve(source, new AppSettings()));
            panel.UpdatePlayerExtensions(ExtensionContext(track, PlaybackOrder.RepeatList, true, true));
            controller.SetVisible(true);
            panel.SeekSlider.IsEnabled = true;
            panel.SeekSlider.Value = 375;
            panel.ElapsedText.Text = "1:33";
            panel.DurationText.Text = "4:08";
            panel.VisualRoot.Opacity = 1;
            var background = new SolidColorBrush(NativeWindowTheme.IsLight ? Color.FromRgb(246, 246, 246) : Color.FromRgb(43, 43, 43));
            panel.Surface.Background = panel.QueueCard.Background = panel.PlayerExtensions.Background = background;
            panel.QueueCard.Visibility = Visibility.Visible;
            panel.SetExpanded(true);
            panel.PresentQueue(new PlaybackQueue(source, songs), track);
            void Arrange()
            {
                var size = new System.Windows.Size(panel.Width, panel.Height);
                panel.VisualRoot.InvalidateMeasure();
                panel.VisualRoot.Measure(size);
                panel.VisualRoot.Arrange(new Rect(size));
                panel.VisualRoot.UpdateLayout();
            }
            Arrange();
            PumpMessages(TimeSpan.FromMilliseconds(40));
            Arrange();
            Assert.Equal(924, panel.QueueList.Items.Count);
            Assert.Equal(11, panel.QueueList.SelectedIndex);
            var menu = panel.BuildQueueMenu(songs[12], new PlaybackQueue(source, songs));
            Assert.Equal(4, menu.Items.Count);
            Assert.Equal(Text.T("UI_Play"), ((MenuItem)menu.Items[0]).Header);
            menu.ApplyTemplate();
            menu.Measure(new System.Windows.Size(320, 200));
            menu.Arrange(new Rect(menu.DesiredSize));
            Assert.True(menu.ActualHeight >= 105);
            Assert.Equal(Text.T(source == "Netease" ? "UI_QueueRemove" : "UI_QueueRemoveDisabled"), ((MenuItem)menu.Items[3]).Header);
            Assert.Equal(Text.T(source == "Netease" ? "UI_QueueRemoveHint" : "UI_QueueRemoveUnsupported"), ((MenuItem)menu.Items[3]).ToolTip);
            Assert.Equal(source == "Netease", ((MenuItem)menu.Items[3]).IsEnabled);
            Assert.Equal(11, panel.QueueList.SelectedIndex);
            var scroll = (ScrollViewer)panel.QueueList.Template.FindName("RowsScroll", panel.QueueList);
            Assert.InRange(scroll.VerticalOffset, 9.9, 10.1);
            Assert.NotNull(panel.QueueList.ItemContainerGenerator.ContainerFromIndex(11));
            Assert.Null(panel.QueueList.ItemContainerGenerator.ContainerFromIndex(500));
            var origin = new System.Windows.Point(10, 20);
            var bottom = panel.GetPlaybackBounds(origin, scale, panel.Height * scale);
            var row = panel.GetExtensionBounds(origin, scale, panel.Height * scale);
            var top = panel.GetQueueBounds(origin, scale);
            Assert.Equal(bottom.Top, row.Top, 4);
            Assert.Equal(top.Bottom + 8 * scale, bottom.Top, 4);
            Assert.Equal(top.Right, row.Right, 4);
            var bitmap = new RenderTargetBitmap((int)(panel.Width * scale), (int)(panel.Height * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(panel.VisualRoot);
            var pixels = ReadIconPixels(bitmap);
            var gapStart = (int)Math.Ceiling((panel.QueueCard.Height + 1) * scale);
            var gapEnd = (int)Math.Floor((panel.QueueCard.Height + 7) * scale);
            for (var y = gapStart; y < gapEnd; y++)
                for (var x = 0; x < bitmap.PixelWidth; x++)
                    Assert.Equal(0, pixels[(y * bitmap.PixelWidth + x) * 4 + 3]);
            if (Environment.GetEnvironmentVariable("TASKBARLYRICS_PANEL_PREVIEW_DIR") is { Length: > 0 } folder)
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create(Path.Combine(folder, $"Queue-{source}-{scale * 100:0}.png"));
                png.Save(output);
            }
            panel.SearchQueue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.QueueFilter.Text = "林屿";
            Assert.Equal(2, panel.QueueList.Items.Count);
            panel.QueueFilter.Text = "晚风";
            Assert.Equal(0, panel.QueueList.SelectedIndex);
            panel.QueueFilter.Text = "missing";
            Assert.Empty(panel.QueueList.Items);
            panel.LocateQueue.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(11, panel.QueueList.SelectedIndex);
            Assert.Equal(Visibility.Collapsed, panel.SearchBox.Visibility);
            panel.SetExpanded(false);
            Arrange();
            Assert.Equal(Visibility.Collapsed, panel.QueueBody.Visibility);
            Assert.Equal(172, panel.Height);
            Assert.Equal(panel.Height - 124, panel.Surface.TranslatePoint(default, panel.VisualRoot).Y, 4);
        });
    }
}
