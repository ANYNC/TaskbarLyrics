using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    private static void WaitForVisibleQueue(PlaybackQueueWindow queue)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (!queue.IsVisible && DateTime.UtcNow < deadline) PumpMessages(TimeSpan.FromMilliseconds(10));
        Assert.True(queue.IsVisible);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("failure")]
    [InlineData("timeout")]
    public void PlaybackQueueMaterialHandlesFailureTimeoutAndEarlyDismissal(string mode)
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel(new StubExtensionActions(), out var controller);
            controller.Update(ExtensionContext(ExtensionTrack()));
            panel.Show();
            var material = new DelayedStartupMaterial();
            if (mode == "failure") material.Ready.SetException(new InvalidOperationException());
            PlaybackQueueWindow.Toggle(panel, controller, () => material, new Rect(200, 450, 408, 146), true, 1, 0, 0);
            var queue = Assert.Single(panel.OwnedWindows.OfType<PlaybackQueueWindow>());
            PumpMessages(TimeSpan.FromMilliseconds(25));
            Assert.Equal(1, material.PreparationCount);
            if (mode == "cancel")
            {
                Assert.False(queue.IsVisible);
                controller.CloseQueue();
                material.Ready.SetResult();
                PumpMessages();
                Assert.Empty(panel.OwnedWindows.OfType<PlaybackQueueWindow>());
                Assert.False(queue.IsVisible);
            }
            else
            {
                WaitForVisibleQueue(queue);
                Assert.True(controller.State.QueueOpen);
                controller.CloseQueue();
            }
            Assert.True(material.Disposed);
            Assert.False(material.Visible);
            Assert.False(controller.State.QueueOpen);
        });
    }

    [Fact]
    public void PlaybackQueueFloatingCardCanTakeFocusBeforeTheGroupIsDismissed()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
            controller.Update(ExtensionContext(ExtensionTrack()));
            var panel = new FloatingLyricsControlWindow(_ => { }, _ => { });
            var rail = new FloatingPlayerExtensionsWindow(controller)
            {
                PlaybackPanel = panel, GroupBounds = new Rect(200, 450, 408, 146),
                CreateQueueMaterial = () => new FloatingMaterialFallbackWindow()
            };
            var outside = new Window { Width = 30, Height = 30, ShowInTaskbar = false };
            try
            {
                panel.Show();
                panel.SetPanelVisible(true, immediate: true);
                rail.Show();
                rail.SetPanelVisible(true, immediate: true);
                ((Button)rail.FindName("PlaybackQueueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var queue = Assert.Single(rail.OwnedWindows.OfType<PlaybackQueueWindow>());
                WaitForVisibleQueue(queue);
                queue.Activate();
                Assert.True(queue.IsActive);
                panel.Activate();
                PumpMessages();
                Assert.True(panel.IsActive);
                Assert.True(queue.IsVisible);
                outside.Show();
                outside.Activate();
                PumpMessages();
                Assert.False(queue.IsVisible);
                Assert.False(controller.State.QueueOpen);
            }
            finally { outside.Close(); rail.Close(); panel.Close(); }
        });
    }

    [Fact]
    public void PlaybackQueueClickTriggeredTaskbarPanelDismissesWithItsQueue()
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel(new StubExtensionActions(), out var controller);
            controller.Update(ExtensionContext(ExtensionTrack()));
            var outside = new Window { Width = 30, Height = 30, ShowInTaskbar = false };
            try
            {
                CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() => panel.ShowNearAsync(new Rect(200, 400, 34, 34),
                    DisplayMonitorService.GetDisplays().First(d => d.IsPrimary), CoverPosition.Left, activate: true)).Task.Unwrap());
                ((Button)panel.FindName("PlaybackQueueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var queue = Assert.Single(panel.OwnedWindows.OfType<PlaybackQueueWindow>());
                WaitForVisibleQueue(queue);
                queue.Activate();
                PumpMessages();
                Assert.True(queue.IsActive);
                Assert.True(panel.IsVisible);
                outside.Show();
                outside.Activate();
                // WPF completes the fade on a render tick, which can be delayed under load.
                WaitForQueueCondition(() => !queue.IsVisible && (panel.IsClosing || !panel.IsVisible));
                WaitForQueueCondition(() => !panel.IsVisible);
            }
            finally { outside.Close(); }
        });
    }

    [Fact]
    public void PlaybackQueueEnterExplainsLimitWithoutSendingAndLocatesTheFortyFifthTrack()
    {
        RunSta(() =>
        {
            var songs = Enumerable.Range(1, 100).Select(i => new QueueSong(i, $"{i}", $"Track {i}", "Band", 160)).ToArray();
            var snapshot = new QueueSnapshot(new PlaybackQueue("Netease", songs), 44, Limit: QueuePlayLimit.BridgeOffline);
            var reader = new QueueStub(snapshot);
            using var controller = new PlaybackQueueController(reader, ExtensionContext(ExtensionTrack()));
            var window = new PlaybackQueueWindow(controller);
            try
            {
                window.Show();
                CompleteStartupPanel(window.Dispatcher.InvokeAsync(controller.RefreshAsync).Task.Unwrap());
                PumpMessages();
                var list = window.Songs;
                var scroller = Assert.IsType<ScrollViewer>(list.Template.FindName("RowsScroll", list));
                var targetTop = 44d * PlaybackQueueWindow.RowHeight;
                Assert.InRange(targetTop, scroller.VerticalOffset, scroller.VerticalOffset + scroller.ViewportHeight - PlaybackQueueWindow.RowHeight);
                list.SelectedIndex = 45;
                window.Activate();
                list.Focus();
                list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window),
                    Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Assert.True(window.ShowKeyboardFocus);
                Assert.Equal(Visibility.Visible, window.Feedback.Visibility);
                Assert.Equal(Text.T("UI_QueueBridgeOffline"), window.Message.Text);
                Assert.Empty(reader.Calls);
                list.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent });
                Assert.False(window.ShowKeyboardFocus);
            }
            finally { window.Close(); }
        });
    }

    [Theory]
    [InlineData("Zh-CN")]
    [InlineData("Zh-Hant")]
    [InlineData("EN")]
    public void PlaybackQueueExplainsEachLimitInTheSelectedLanguage(string language)
    {
        var current = new QueueSong(1, "1", "Track", "Artist", 120);
        var next = current with { Number = 2, Id = "2" };
        var snapshot = new QueueSnapshot(new PlaybackQueue("QQMusic", [current, next]), 0);
        var keys = new[]
        {
            snapshot.PlayHint(current),
            (snapshot with { Current = -1 }).PlayHint(next),
            (snapshot with { Limit = QueuePlayLimit.Shuffle }).PlayHint(next),
            (snapshot with { Limit = QueuePlayLimit.AdjacentOnly }).PlayHint(next),
            (snapshot with { Limit = QueuePlayLimit.Ambiguous }).PlayHint(next),
            (snapshot with { Limit = QueuePlayLimit.BridgeOffline }).PlayHint(next)
        };
        Assert.Equal(keys.Length, keys.Distinct().Count());
        foreach (var key in keys) Assert.NotEqual(key, Text.Translate(key, language));
    }

    [Fact]
    public async Task PlaybackQueueFeedbackSurvivesTransientReadFailureWithoutAllowingOldActions()
    {
        var song = new QueueSong(1, "1", "Track", "Artist", 120);
        var snapshot = new QueueSnapshot(new PlaybackQueue("Netease", [song]), 0, true, Removable: new HashSet<int> { 1 });
        var reader = new TransientReader(snapshot);
        using var controller = new PlaybackQueueController(reader, ExtensionContext(ExtensionTrack()));
        var feedback = new List<string?>();
        controller.FeedbackChanged += feedback.Add;
        await controller.RefreshAsync();
        var command = controller.ExecuteAsync(snapshot, song, true);
        await reader.Checking.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.True(controller.Busy);
        await controller.ExecuteAsync(snapshot, song, true);
        reader.Complete.SetResult(null);
        await command;
        Assert.False(controller.Busy);
        Assert.Equal(["UI_QueueRemoving", "UI_QueueRemoved"], feedback);
        Assert.NotNull(controller.Snapshot);
        Assert.False(controller.Snapshot.CanPlay(song));
        Assert.False(controller.Snapshot.CanRemove(song));
        Assert.Equal("UI_QueueLoading", controller.Snapshot.PlayHint(song));
        await controller.RefreshAsync();
        Assert.Null(controller.Snapshot);
        Assert.Equal("UI_QueueMissing", controller.Status);
        Assert.Equal("UI_QueueRemoved", feedback.Last());
    }

    private sealed class TransientReader(QueueSnapshot initial) : IPlaybackQueueCapability
    {
        private int _reads;
        internal TaskCompletionSource Checking { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<QueueSnapshot?> Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<QueueSnapshot?> ReadAsync(PlayerExtensionContext context, CancellationToken token)
        {
            if (++_reads == 1) return Task.FromResult<QueueSnapshot?>(initial);
            Checking.TrySetResult();
            return Complete.Task;
        }

        public Task<QueueActionResult> RemoveAsync(PlayerExtensionContext context, QueueSnapshot snapshot, QueueSong song,
            CancellationToken token) => Task.FromResult(QueueActionResult.Removed);
    }
}
