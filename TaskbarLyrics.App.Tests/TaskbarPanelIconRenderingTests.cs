using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TaskbarLyrics.Core.Models;
using Xunit;

namespace TaskbarLyrics.App.Tests;

public sealed partial class FloatingPanelInputTests
{
    [Fact]
    public void TaskbarPlayerExtensionsShareOneToggleAndOnlyAppearForRegisteredPlayers()
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel();
            var actions = (FrameworkElement)panel.FindName("PlayerExtensions");
            var track = new TrackInfo("extensions", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3));
            panel.UpdateTrack(track, true, null, null, false, default);
            panel.UpdatePlayerExtensions(ExtensionContext(track));
            Assert.Equal(Visibility.Visible, actions.Visibility);

            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = false });
            panel.UpdateTrack(track, true, null, null, false, default);
            Assert.Equal(Visibility.Collapsed, actions.Visibility);
            var originalWidth = panel.Width;
            var root = (FrameworkElement)panel.FindName("VisualRoot");
            var main = (FrameworkElement)panel.FindName("Surface");
            var seek = (FrameworkElement)panel.FindName("SeekSlider");
            Layout();
            var originalSeekWidth = seek.ActualWidth;

            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdateTrack(track, true, null, null, false, default);
            Assert.Equal(Visibility.Visible, actions.Visibility);
            Layout();
            Assert.Equal(originalWidth, main.ActualWidth);
            Assert.Equal(originalSeekWidth, seek.ActualWidth);
            Assert.Equal(main.ActualHeight, actions.ActualHeight);
            Assert.Equal(8, actions.TranslatePoint(new System.Windows.Point(), root).X - main.ActualWidth);
            var firstAction = (Button)panel.FindName("OpenPlayerButton");
            var lastAction = (Button)panel.FindName("PlaybackOrderButton");
            var settingsButton = (Button)panel.FindName("OpenPlayerSettingsButton");
            var top = firstAction.TranslatePoint(new System.Windows.Point(), actions).Y;
            var bottom = lastAction.TranslatePoint(new System.Windows.Point(0, lastAction.ActualHeight), actions).Y;
            Assert.Equal(6, top);
            Assert.Equal(28, firstAction.ActualHeight);
            Assert.Equal(28, lastAction.ActualHeight);
            Assert.Equal(28, settingsButton.ActualHeight);
            var settingsTop = settingsButton.TranslatePoint(new System.Windows.Point(), actions).Y;
            Assert.True(settingsTop >= bottom);
            Assert.Equal(6, actions.ActualHeight - settingsTop - settingsButton.ActualHeight);

            panel.UpdatePlayerExtensions(ExtensionContext(track with { SourceApp = "Spotify" }));
            Assert.Equal(Visibility.Collapsed, actions.Visibility);
            Assert.Equal(originalWidth, panel.Width);

            void Layout()
            {
                var size = new System.Windows.Size(panel.Width, panel.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
            }
        });
    }

    [Fact]
    public void TaskbarNetEaseSettingsButtonClosesPanelAndOpensPlayerSettings()
    {
        RunSta(() =>
        {
            var openedCards = new List<string>();
            using var panel = CreateExtensionPanel();
            panel.OpenPlayerSettings = openedCards.Add;
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            panel.Show();
            var settingsButton = (Button)panel.FindName("OpenPlayerSettingsButton");
            settingsButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(["netease"], openedCards);
            Assert.True(panel.IsClosing || !panel.IsVisible);
            PumpMessages(TimeSpan.FromMilliseconds(260));
            Assert.False(panel.IsVisible);
        });
    }

    [Fact]
    public void PlayerExtensionButtonsReflectSessionStateAndShortcutOptIn()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            using var panel = CreateExtensionPanel(actions, out var controller);
            var track = new TrackInfo("extensions", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3));
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true, NeteaseFavoriteShortcutEnabled = false });
            panel.UpdateTrack(track, true, null, null, false, default);
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.RepeatList, true, true));
            var order = (Button)panel.FindName("PlaybackOrderButton");
            var orderIcon = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("PlaybackOrderIcon"));
            var favorite = (Button)panel.FindName("FavoriteStatus");
            var heart = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("FavoriteHeart"));
            var repeatListIcon = orderIcon.Data;
            Assert.NotNull(repeatListIcon);
            Assert.Null(order.ToolTip);
            Assert.Null(favorite.ToolTip);
            Assert.Null(((Button)panel.FindName("OpenPlayerButton")).ToolTip);
            Assert.Null(((Button)panel.FindName("OpenPlayerSettingsButton")).ToolTip);
            Assert.Contains(Text.T("UI_PlayerRepeatList"), AutomationProperties.GetName(order));
            Assert.True(order.IsEnabled);
            Assert.Null(order.ContextMenu);
            Assert.False(favorite.IsEnabled);
            Assert.Null(heart.Fill);
            Assert.NotNull(heart.Stroke);
            var unknownOpacity = heart.Opacity;
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            actions.Status = FavoriteStatus.Liked;
            controller.SetVisible(true);
            Assert.Equal(SystemParameters.HighContrast ? SystemColors.WindowTextColor : Color.FromRgb(225, 55, 90),
                Assert.IsType<SolidColorBrush>(heart.Fill).Color);
            Assert.Contains(Text.T("UI_PlayerFavoriteCached"), AutomationProperties.GetName(favorite));
            actions.Status = FavoriteStatus.NotLiked;
            controller.SetVisible(true);
            Assert.Null(heart.Fill);
            Assert.NotNull(heart.Stroke);
            Assert.Contains(Text.T("UI_PlayerFavoriteNotLiked"), AutomationProperties.GetName(favorite));
            if (!SystemParameters.HighContrast) Assert.True(heart.Opacity > unknownOpacity);
            actions.Status = FavoriteStatus.Unknown;
            controller.SetVisible(true);
            Assert.Null(heart.Fill);
            Assert.Contains(Text.T("UI_PlayerFavoriteUnknown"), AutomationProperties.GetName(favorite));

            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.Shuffle));
            Assert.True(favorite.IsEnabled);
            Assert.False(order.IsEnabled);
            Assert.NotSame(repeatListIcon, orderIcon.Data);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaskbarFavoriteClickPaintsImmediatelyAndRestoresStateAfterRejectedCommand(bool hasInitialState)
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            using var panel = CreateExtensionPanel(actions);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            if (hasInitialState) actions.Status = FavoriteStatus.NotLiked;
            panel.Show();
            var button = (Button)panel.FindName("FavoriteStatus");
            var heart = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("FavoriteHeart"));
            var confirmedBrush = heart.Fill;

            CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() =>
            {
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Null(button.ToolTip);
                Assert.Contains(Text.T("UI_PlayerFavoritePending"), AutomationProperties.GetName(button));
                Assert.False(button.IsEnabled);
                Assert.NotSame(confirmedBrush, heart.Fill);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Contains(Text.T("UI_PlayerFavoritePending"), AutomationProperties.GetName(button));
                Assert.NotSame(confirmedBrush, heart.Fill);
            }).Task);
            CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
            Assert.Contains(Text.T("UI_PlayerFavoriteFailed"), AutomationProperties.GetName(button));
            Assert.True(button.IsEnabled);
            Assert.Same(confirmedBrush, heart.Fill);
        });
    }

    [Theory]
    [InlineData(PlaybackOrder.Sequential, true, PlaybackOrder.RepeatList)]
    [InlineData(PlaybackOrder.RepeatList, true, PlaybackOrder.RepeatTrack)]
    [InlineData(PlaybackOrder.RepeatTrack, true, PlaybackOrder.Shuffle)]
    [InlineData(PlaybackOrder.RepeatTrack, false, PlaybackOrder.Sequential)]
    [InlineData(PlaybackOrder.Shuffle, true, PlaybackOrder.Sequential)]
    [InlineData(null, true, PlaybackOrder.Sequential)]
    public void TaskbarPlaybackOrderCyclesThroughSupportedModes(PlaybackOrder? current, bool canChangeShuffle, PlaybackOrder next)
    {
        Assert.Equal(next, PlayerExtensionController.GetNextPlaybackOrder(current, canChangeShuffle));
    }

    [Fact]
    public void TaskbarPlaybackOrderClickRestoresReportedIconWhenCommandIsRejected()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            using var panel = CreateExtensionPanel(actions);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.RepeatTrack, true, true));
            var button = (Button)panel.FindName("PlaybackOrderButton");
            var icon = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("PlaybackOrderIcon"));
            var reportedIcon = icon.Data;

            panel.Show();
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

            Assert.Null(button.ToolTip);
            Assert.Contains(Text.T("UI_PlayerPlaybackOrderFailed"), AutomationProperties.GetName(button));
            Assert.Same(reportedIcon, icon.Data);
        });
    }

    [Fact]
    public void TaskbarPlaybackOrderAndFavoriteCommandsDoNotBlockEachOtherAndLockPendingOrder()
    {
        RunSta(() =>
        {
            var orderRelease = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var favoriteCalls = 0;
            var actions = new StubExtensionActions(
                (_, _, _) => orderRelease.Task,
                (_, _, _, _) => { favoriteCalls++; return Task.FromResult(true); });
            using var panel = CreateExtensionPanel(actions);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.Sequential, true, true));
            var orderButton = (Button)panel.FindName("PlaybackOrderButton");
            var favoriteButton = (Button)panel.FindName("FavoriteStatus");
            panel.Show();

            orderButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(orderButton.IsEnabled);
            Assert.Equal("pending", orderButton.Tag);

            // Favorite shortcut stays interactive even while playback order change is still awaiting SMTC.
            CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() =>
                favoriteButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent))).Task);
            CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
            Assert.Equal(1, favoriteCalls);

            orderRelease.SetResult(true);
            CompleteStartupPanel(panel.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.RepeatList, true, true));
            Assert.True(orderButton.IsEnabled);
            Assert.Null(orderButton.Tag);
        });
    }

    [Fact]
    public void EmptyFavoriteShortcutExplainsWhyFavoriteButtonIsDisabled()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions((_, _, _) => Task.FromResult(true), (_, _, _, _) => Task.FromResult(true));
            using var panel = CreateExtensionPanel(actions);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true, NeteaseFavoriteShortcut = "" });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack(), PlaybackOrder.RepeatList, true, true));
            var favoriteButton = (Button)panel.FindName("FavoriteStatus");
            Assert.False(favoriteButton.IsEnabled);
            Assert.Null(favoriteButton.ToolTip);
            Assert.Contains(Text.T("UI_PlayerFavoriteBindingMissing"), AutomationProperties.GetName(favoriteButton));
        });
    }

    private static TrackInfo ExtensionTrack(string source = "Netease") =>
        new("extensions", "Song", "Artist", "", source, TimeSpan.FromMinutes(3));

    private static PlayerExtensionContext ExtensionContext(TrackInfo track, PlaybackOrder? order = null,
        bool canChangeOrder = false, bool canChangeShuffle = false) =>
        new(track, "test-session", 1, order, canChangeOrder, canChangeShuffle);

    private static LyricsControlPanelWindow CreateExtensionPanel(StubExtensionActions? actions = null) =>
        CreateExtensionPanel(actions ?? new StubExtensionActions(), out _);

    private static LyricsControlPanelWindow CreateExtensionPanel(StubExtensionActions actions, out PlayerExtensionController controller)
    {
        controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
        return new LyricsControlPanelWindow(_ => { }, _ => { }, controller);
    }

    private sealed class TestExtensionAdapter(
        StubExtensionActions actions,
        bool supportsFavorite = true,
        bool supportsOpenApp = true,
        bool supportsPlaybackOrder = true,
        string? sourceApp = null,
        string? settingsSourceId = null,
        PlayerExtensionShortcut? favoriteShortcut = null) : IPlayerExtensionAdapter
    {
        private readonly NeteasePlayerExtensionAdapter _settings = new();
        private bool IsFullDefault => supportsFavorite && supportsOpenApp && supportsPlaybackOrder && sourceApp is null;
        public string SourceApp => sourceApp ?? (supportsFavorite ? "Netease" : "Spotify");
        public string SettingsSourceId => settingsSourceId ?? (supportsFavorite ? "netease" : "spotify");
        public PlayerExtensionCapability<IOpenPlayerCapability>? OpenApp =>
            supportsOpenApp ? new(_ => actions, IsFullDefault ? _settings.OpenApp?.Setting : null) : null;
        public PlayerExtensionCapability<IPlaybackOrderCapability>? PlaybackOrder =>
            supportsPlaybackOrder ? new(_ => actions, IsFullDefault ? _settings.PlaybackOrder?.Setting : null) : null;
        public PlayerExtensionCapability<IFavoriteCapability>? Favorite =>
            supportsFavorite ? new(_ => actions, IsFullDefault ? _settings.Favorite?.Setting : null) : null;
        public PlayerExtensionShortcut? FavoriteShortcut => favoriteShortcut ?? (IsFullDefault ? _settings.FavoriteShortcut : null);
    }

    private sealed class StubExtensionActions(
        Func<PlayerExtensionContext, PlaybackOrder, CancellationToken, Task<bool>>? setOrder = null,
        Func<PlayerExtensionContext, FavoriteStatus, MediaHotkeyBinding?, CancellationToken, Task<bool>>? sendFavorite = null,
        Func<TrackInfo, CancellationToken, Task<FavoriteStatus>>? readFavorite = null,
        bool requiresKnownStatus = false,
        bool supportsFavoriteToggle = true)
        : IOpenPlayerCapability, IPlaybackOrderCapability, IFavoriteCapability
    {
        internal FavoriteStatus Status { get; set; }
        public bool SupportsToggle => supportsFavoriteToggle;
        public bool RequiresKnownStatus => requiresKnownStatus;
        public Task<bool> OpenAsync(CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<bool> SetPlaybackOrderAsync(PlayerExtensionContext context, PlaybackOrder order, CancellationToken cancellationToken) =>
            setOrder?.Invoke(context, order, cancellationToken) ?? Task.FromResult(false);
        public bool TryPeek(PlayerExtensionContext context, out FavoriteStatus status) { status = Status; return true; }
        public Task<FavoriteStatus> ReadAsync(PlayerExtensionContext context, CancellationToken cancellationToken) =>
            readFavorite is null || context.Track is not { } track
                ? Task.FromResult(Status)
                : readFavorite(track, cancellationToken);
        public Task<bool> ToggleAsync(PlayerExtensionContext context, FavoriteStatus expected, MediaHotkeyBinding? shortcut, CancellationToken cancellationToken) =>
            sendFavorite?.Invoke(context, expected, shortcut, cancellationToken) ?? Task.FromResult(false);
    }

    [Theory]
    [InlineData("QQMusic")]
    [InlineData("Kugou")]
    public async Task AddOnlyFavoriteOnlySendsAnAddCommand(string sourceApp)
    {
        var requests = new List<FavoriteStatus>();
        var actions = new StubExtensionActions(sendFavorite: (_, target, binding, _) =>
        {
            Assert.NotNull(binding);
            requests.Add(target);
            return Task.FromResult(true);
        }, requiresKnownStatus: true)
        { Status = FavoriteStatus.Liked };
        var profile = AppCompositionRoot.BuiltInPlayerExtensions.Find(sourceApp)!;
        var adapter = new TestExtensionAdapter(actions, sourceApp: sourceApp, settingsSourceId: profile.SettingsSourceId,
            favoriteShortcut: profile.FavoriteShortcut);
        using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([adapter]));
        var context = ExtensionContext(ExtensionTrack(sourceApp));
        controller.Update(context);
        controller.SetVisible(true);

        Assert.Equal(FavoriteStatus.Liked, controller.State.Favorite);
        Assert.False(controller.State.CanToggleFavorite);
        await controller.ToggleFavoriteAsync((_, _) => Task.CompletedTask);
        Assert.Empty(requests);
        Assert.False(controller.State.FavoritePending);

        actions.Status = FavoriteStatus.NotLiked;
        controller.Update(context with { NativeTrackId = 42 });
        Assert.True(controller.State.CanToggleFavorite);
        await controller.ToggleFavoriteAsync((_, _) => Task.CompletedTask);
        Assert.Equal([FavoriteStatus.Liked], requests);
        Assert.True(controller.State.FavoritePending);
        Assert.False(controller.State.CanToggleFavorite);
    }

    [Fact]
    public async Task FavoritePreviewResetsWhenTheNativeIdChangesDespiteTheSameMetadata()
    {
        var sent = new TaskCompletionSource<bool>();
        var actions = new StubExtensionActions(sendFavorite: (_, expected, _, _) =>
        {
            Assert.Equal(FavoriteStatus.Liked, expected);
            return sent.Task;
        }, requiresKnownStatus: true)
        { Status = FavoriteStatus.NotLiked };
        using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
        var context = ExtensionContext(ExtensionTrack(), null, false) with { NativeTrackId = 42 };
        controller.Update(context);
        controller.SetVisible(true);

        var command = controller.ToggleFavoriteAsync((_, _) => Task.CompletedTask);
        Assert.True(controller.State.FavoritePending);
        Assert.False(controller.State.CanToggleFavorite);
        Assert.Equal(FavoriteStatus.Liked, controller.State.Favorite);
        Assert.False(command.IsCompleted);

        actions.Status = FavoriteStatus.Unknown;
        controller.Update(context with { NativeTrackId = 43 });
        sent.SetResult(true);
        await command;
        Assert.False(controller.State.FavoritePending);
        Assert.False(controller.State.CanToggleFavorite);
        Assert.Equal(FavoriteStatus.Unknown, controller.State.Favorite);
    }

    [Fact]
    public void PlaybackOrderStaysPendingAcrossTracksButNotAcrossSessions()
    {
        RunSta(() =>
        {
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken pending = default;
            var actions = new StubExtensionActions((_, _, token) => { pending = token; return result.Task; });
            using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
            controller.Configure(new AppSettings { ShowPlayerExtensions = true });
            controller.SetVisible(true);
            var context = ExtensionContext(ExtensionTrack(), PlaybackOrder.Sequential, true);
            controller.Update(context);
            var command = controller.CycleOrderAsync();

            controller.Update(context with { Track = ExtensionTrack() with { SongId = "42" } });
            Assert.True(controller.State.OrderPending);
            Assert.False(pending.IsCancellationRequested);
            controller.Update(context with { SessionRevision = 2 });
            Assert.False(controller.State.OrderPending);
            Assert.True(pending.IsCancellationRequested);

            result.SetResult(false);
            CompleteStartupPanel(command);
            Assert.False(controller.State.OrderFailed);
            Assert.Equal(PlaybackOrder.Sequential, controller.State.Order);
        });
    }

    [Fact]
    public void LateFavoriteReadCannotOverwriteAnotherTrack()
    {
        RunSta(() =>
        {
            var delayed = new TaskCompletionSource<FavoriteStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationToken originalRead = default;
            var actions = new StubExtensionActions(readFavorite: (track, token) =>
            {
                if (track.SongId == "2") return Task.FromResult(FavoriteStatus.NotLiked);
                originalRead = token;
                return delayed.Task;
            });
            using var controller = new PlayerExtensionController(new PlayerExtensionRegistry([new TestExtensionAdapter(actions)]));
            controller.Configure(new AppSettings { ShowPlayerExtensions = true });
            controller.SetVisible(true);
            var context = ExtensionContext(ExtensionTrack() with { SongId = "1" });
            controller.Update(context);
            controller.Update(context with { Track = ExtensionTrack() with { SongId = "2" } });
            Assert.True(originalRead.IsCancellationRequested);
            Assert.Equal(FavoriteStatus.NotLiked, controller.State.Favorite);

            delayed.SetResult(FavoriteStatus.Liked);
            PumpMessages(TimeSpan.FromMilliseconds(100));
            Assert.Equal(FavoriteStatus.NotLiked, controller.State.Favorite);
        });
    }

    [Fact]
    public void RegisteredSecondPlayerReusesSideRailAndOpensItsOwnSettings()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            var registry = new PlayerExtensionRegistry([new TestExtensionAdapter(actions, supportsFavorite: false)]);
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { }, new PlayerExtensionController(registry));
            string? opened = null;
            panel.OpenPlayerSettings = id => opened = id;
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("Spotify"), PlaybackOrder.Sequential, true));
            panel.Show();
            Assert.Equal(Visibility.Visible, ((Button)panel.FindName("OpenPlayerButton")).Visibility);
            Assert.True(((Button)panel.FindName("PlaybackOrderButton")).IsEnabled);
            var favorite = (Button)panel.FindName("FavoriteStatus");
            var heart = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("FavoriteHeart"));
            Assert.Equal(Visibility.Visible, favorite.Visibility);
            Assert.False(favorite.IsEnabled);
            Assert.Null(heart.Fill);
            Assert.NotNull(heart.Stroke);
            Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(favorite));
            ((Button)panel.FindName("OpenPlayerSettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("spotify", opened);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SideRailShowsReadOnlyFavoriteAndUnsupportedOrderWithoutTooltips(bool floating)
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions(supportsFavoriteToggle: false) { Status = FavoriteStatus.Liked };
            var registry = new PlayerExtensionRegistry([
                new TestExtensionAdapter(actions, supportsOpenApp: false, supportsPlaybackOrder: false,
                    sourceApp: "QQMusic", settingsSourceId: "qqmusic"),
                new TestExtensionAdapter(new StubExtensionActions())
            ]);
            var context = ExtensionContext(ExtensionTrack("QQMusic"));
            string? openedSettings = null;
            if (!floating)
            {
                using var panel = new LyricsControlPanelWindow(_ => { }, _ => { }, new PlayerExtensionController(registry));
                panel.OpenPlayerSettings = id => openedSettings = id;
                panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
                panel.UpdatePlayerExtensions(context);
                panel.Show();
                AssertReadOnlyFavoriteAndUnsupportedOrder(panel);

                panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("Netease")));
                var neteaseFavorite = (Button)panel.FindName("FavoriteStatus");
                Assert.True(neteaseFavorite.IsEnabled);
                Assert.Null(neteaseFavorite.ToolTip);

                panel.UpdatePlayerExtensions(context);
                ((Button)panel.FindName("OpenPlayerSettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("qqmusic", openedSettings);
                return;
            }

            using var controller = new PlayerExtensionController(registry);
            controller.Configure(new AppSettings { UseFloatingWindow = true, EnableFloatingControlPanel = true, ShowFloatingPlayerExtensions = true });
            controller.Update(context);
            var owner = new Window { Width = 420, Height = 60, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            var rail = new FloatingPlayerExtensionsWindow(controller);
            rail.OpenPlayerSettings = id => openedSettings = id;
            try
            {
                owner.Show();
                rail.Prepare(owner, new Rect(700, 400, 46, 150));
                rail.SetPanelVisible(true, immediate: true);
                Assert.Equal(FavoriteStatus.Liked, controller.State.Favorite);
                AssertReadOnlyFavoriteAndUnsupportedOrder(rail);
                ((Button)rail.FindName("OpenPlayerSettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("qqmusic", openedSettings);
            }
            finally
            {
                rail.Close();
                owner.Close();
            }
        });
    }

    private static void AssertReadOnlyFavoriteAndUnsupportedOrder(FrameworkElement rail)
    {
        var favorite = (Button)rail.FindName("FavoriteStatus");
        var heart = (System.Windows.Shapes.Path)rail.FindName("FavoriteHeart");
        var open = (Button)rail.FindName("OpenPlayerButton");
        var openIcon = (System.Windows.Shapes.Path)rail.FindName("OpenPlayerIcon");
        Assert.Equal(Visibility.Visible, favorite.Visibility);
        Assert.False(favorite.IsEnabled);
        Assert.Same(PlayerExtensionPanelRenderer.FavoriteHeartIcon, heart.Data);
        Assert.NotNull(heart.Fill);
        Assert.Contains(Text.T("UI_PlayerFavoriteReadOnly"), AutomationProperties.GetName(favorite));
        Assert.Contains(Text.T("UI_PlayerFavoriteCached"), AutomationProperties.GetName(favorite));
        Assert.Null(favorite.ToolTip);
        var order = (Button)rail.FindName("PlaybackOrderButton");
        var orderIcon = (System.Windows.Shapes.Path)rail.FindName("PlaybackOrderIcon");
        Assert.Equal(Visibility.Visible, order.Visibility);
        Assert.False(order.IsEnabled);
        Assert.Same(PlayerExtensionPanelRenderer.PlaybackOrderOffIcon, orderIcon.Data);
        Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(order));
        Assert.Null(order.ToolTip);
        Assert.False(open.IsEnabled);
        Assert.Same(PlayerExtensionPanelRenderer.OpenAppOffIcon, openIcon.Data);
        Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(open));
    }

    [Fact]
    public void UnsupportedCapabilitiesRenderDedicatedDisabledIconsAndRestoreWhenSwitchingBack()
    {
        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            var registry = new PlayerExtensionRegistry([
                new TestExtensionAdapter(actions),
                new TestExtensionAdapter(actions, supportsFavorite: false, supportsOpenApp: false, supportsPlaybackOrder: true,
                    sourceApp: "OrderOnly", settingsSourceId: "orderonly"),
                new TestExtensionAdapter(actions, supportsFavorite: true, supportsOpenApp: true, supportsPlaybackOrder: false,
                    sourceApp: "NoOrder", settingsSourceId: "noorder")
            ]);
            var controller = new PlayerExtensionController(registry);
            using var panel = new LyricsControlPanelWindow(_ => { }, _ => { }, controller);
            panel.ConfigurePlayerExtensions(new AppSettings { ShowPlayerExtensions = true });
            controller.SetVisible(true);
            var openButton = (Button)panel.FindName("OpenPlayerButton");
            var openIcon = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("OpenPlayerIcon"));
            var favoriteButton = (Button)panel.FindName("FavoriteStatus");
            var heartIcon = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("FavoriteHeart"));
            var orderButton = (Button)panel.FindName("PlaybackOrderButton");
            var orderIcon = Assert.IsType<System.Windows.Shapes.Path>(panel.FindName("PlaybackOrderIcon"));

            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("Netease"), PlaybackOrder.RepeatList, true, true));
            var supportedOpenData = openIcon.Data;
            var supportedHeartData = heartIcon.Data;
            var supportedOrderData = orderIcon.Data;
            Assert.True(openButton.IsEnabled);
            Assert.True(favoriteButton.IsEnabled);
            Assert.True(orderButton.IsEnabled);

            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("OrderOnly"), PlaybackOrder.RepeatList, true, true));
            Assert.Equal(Visibility.Visible, openButton.Visibility);
            Assert.False(openButton.IsEnabled);
            Assert.NotSame(supportedOpenData, openIcon.Data);
            Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(openButton));
            Assert.Equal(Visibility.Visible, favoriteButton.Visibility);
            Assert.False(favoriteButton.IsEnabled);
            Assert.NotSame(supportedHeartData, heartIcon.Data);
            Assert.Null(heartIcon.Fill);
            Assert.NotNull(heartIcon.Stroke);
            Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(favoriteButton));
            Assert.True(orderButton.IsEnabled);

            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("NoOrder"), PlaybackOrder.RepeatList, true, true));
            Assert.True(openButton.IsEnabled);
            Assert.Same(supportedOpenData, openIcon.Data);
            Assert.True(favoriteButton.IsEnabled);
            Assert.Same(supportedHeartData, heartIcon.Data);
            Assert.Null(heartIcon.Fill);
            Assert.NotNull(heartIcon.Stroke);
            Assert.Equal(Visibility.Visible, orderButton.Visibility);
            Assert.False(orderButton.IsEnabled);
            Assert.NotSame(supportedOrderData, orderIcon.Data);
            Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(orderButton));

            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack("Netease"), PlaybackOrder.RepeatList, true, true));
            Assert.True(openButton.IsEnabled);
            Assert.True(favoriteButton.IsEnabled);
            Assert.True(orderButton.IsEnabled);
            Assert.Same(supportedOpenData, openIcon.Data);
            Assert.Same(supportedHeartData, heartIcon.Data);
            Assert.Same(supportedOrderData, orderIcon.Data);
        });
    }

    [Fact]
    public void FloatingExtensionSideRailPlacesOnRightFlipsAtScreenEdgeAndSupportsDisabledIcons()
    {
        var workArea = new Rect(0, 0, 1920, 1040);
        var centerCard = new Rect(700, 400, 420, 150);
        var rightRail = FloatingLyricsPanelPlacement.PlaceExtensionRail(centerCard, workArea, 1.0);
        Assert.False(rightRail.OnLeft);
        Assert.Equal(new Rect(1128, 400, 46, 150), rightRail.RailBounds);
        Assert.Equal(new Rect(1120, 400, 8, 150), rightRail.BridgeBounds);

        var rightEdgeCard = new Rect(1490, 400, 420, 150);
        var flippedRail = FloatingLyricsPanelPlacement.PlaceExtensionRail(rightEdgeCard, workArea, 1.0);
        Assert.True(flippedRail.OnLeft);
        Assert.Equal(new Rect(1436, 400, 46, 150), flippedRail.RailBounds);
        Assert.Equal(new Rect(1482, 400, 8, 150), flippedRail.BridgeBounds);

        var shortCard = new Rect(700, 400, 420, 110);
        var minHeightRail = FloatingLyricsPanelPlacement.PlaceExtensionRail(shortCard, workArea, 1.0);
        Assert.Equal(new Rect(1128, 400, 46, 146), minHeightRail.RailBounds);

        // With extensions enabled in floating mode, lyrics scale clamps so DesiredWindowHeight + 96 >= 146 without stretching the control panel.
        var clampedSettings = new AppSettings
        {
            UseFloatingWindow = true,
            EnableFloatingControlPanel = true,
            ShowPlayerExtensions = false,
            ShowFloatingPlayerExtensions = true,
            FloatingLyricsLayoutScalePercent = 25
        };
        var minScale = LyricsLayoutMetrics.GetMinimumFloatingScalePercent(clampedSettings, 1.0);
        Assert.True(minScale > 25);
        Assert.Equal(AppSettings.MinimumLyricsLayoutScalePercent, LyricsLayoutMetrics.GetMinimumFloatingScalePercent(new AppSettings
        {
            UseFloatingWindow = true,
            EnableFloatingControlPanel = true,
            ShowPlayerExtensions = true,
            ShowFloatingPlayerExtensions = false,
            FloatingLyricsLayoutScalePercent = 25
        }, 1.0));
        var clampedMetrics = LyricsLayoutMetrics.Create(clampedSettings, 1.0);
        Assert.Equal(minScale, clampedMetrics.ScalePercent);
        Assert.True(clampedMetrics.DesiredWindowHeight >= FloatingLyricsPanelPlacement.MinimumFloatingExtensionLyricsHeight);
        var clampedLyrics = new Rect(700, 400, 420, clampedMetrics.DesiredWindowHeight);
        var clampedPlacement = FloatingLyricsPanelPlacement.Place(clampedLyrics, workArea, 1.0, playbackControls: true);
        Assert.Equal(96, clampedPlacement.Bounds.Height);
        var clampedCard = Rect.Union(clampedLyrics, clampedPlacement.Bounds);
        Assert.True(clampedCard.Height >= FloatingLyricsPanelPlacement.ExtensionRailHeight);
        var clampedRail = FloatingLyricsPanelPlacement.PlaceExtensionRail(clampedCard, workArea, 1.0);
        Assert.Equal(clampedCard.Top, clampedRail.RailBounds.Top);
        Assert.Equal(clampedCard.Height, clampedRail.RailBounds.Height);

        Assert.Equal(96, FloatingLyricsPanelPlacement.GetHeight(420, playbackControls: true));
        Assert.Equal(128, FloatingLyricsPanelPlacement.GetHeight(219, playbackControls: true));
        Assert.Equal(56, FloatingLyricsPanelPlacement.GetHeight(420, playbackControls: false));

        RunSta(() =>
        {
            var actions = new StubExtensionActions();
            var registry = new PlayerExtensionRegistry([
                new TestExtensionAdapter(actions),
                new TestExtensionAdapter(actions, supportsFavorite: false, sourceApp: "Spotify", settingsSourceId: "spotify")
            ]);
            using var controller = new PlayerExtensionController(registry);
            controller.Configure(new AppSettings { UseFloatingWindow = true, EnableFloatingControlPanel = true, ShowPlayerExtensions = false, ShowFloatingPlayerExtensions = true });
            controller.Update(ExtensionContext(ExtensionTrack("Spotify"), PlaybackOrder.RepeatList, true, true));

            var owner = new Window { Width = 420, Height = 60, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            var rail = new FloatingPlayerExtensionsWindow(controller);
            string? openedSettings = null;
            var dismissed = 0;
            rail.OpenPlayerSettings = id => openedSettings = id;
            rail.Dismissed += (_, _) => dismissed++;
            try
            {
                owner.Show();
                rail.Prepare(owner, rightRail.RailBounds);
                rail.SetPanelVisible(true, immediate: true);

                var favorite = (Button)rail.FindName("FavoriteStatus");
                var heart = Assert.IsType<System.Windows.Shapes.Path>(rail.FindName("FavoriteHeart"));
                var openButton = (Button)rail.FindName("OpenPlayerButton");
                var orderButton = (Button)rail.FindName("PlaybackOrderButton");

                Assert.Equal(Visibility.Visible, openButton.Visibility);
                Assert.True(openButton.IsEnabled);
                Assert.Equal(Visibility.Visible, orderButton.Visibility);
                Assert.True(orderButton.IsEnabled);
                Assert.Equal(Visibility.Visible, favorite.Visibility);
                Assert.False(favorite.IsEnabled);
                rail.UpdateLayout();
                var openSurface = Assert.IsType<Border>(openButton.Template.FindName("ButtonSurface", openButton));
                var favoriteSurface = Assert.IsType<Border>(favorite.Template.FindName("ButtonSurface", favorite));
                Assert.Equal(SystemParameters.HighContrast ? 1.0 : 0.82, openSurface.Opacity, 3);
                Assert.Equal(0.4, favoriteSurface.Opacity, 3);
                Assert.Null(heart.Fill);
                Assert.NotNull(heart.Stroke);
                Assert.Contains(Text.T("UI_CapabilityUnsupported"), AutomationProperties.GetName(favorite));

                ((Button)rail.FindName("OpenPlayerSettingsButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("spotify", openedSettings);
                Assert.Equal(1, dismissed);

                controller.Configure(new AppSettings { UseFloatingWindow = true, EnableFloatingControlPanel = false, ShowFloatingPlayerExtensions = true });
                Assert.False(controller.State.IsVisible);
            }
            finally
            {
                rail.Close();
                owner.Close();
            }
        });
    }

    [Fact]
    public void NetEaseActionsCanBeHiddenIndependentlyAndAllOffCollapsesTheRail()
    {
        RunSta(() =>
        {
            using var panel = CreateExtensionPanel();
            var settings = new AppSettings { ShowPlayerExtensions = true, NeteaseOpenPlayerEnabled = false, NeteasePlaybackOrderEnabled = false };
            panel.ConfigurePlayerExtensions(settings);
            panel.UpdatePlayerExtensions(ExtensionContext(ExtensionTrack()));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)panel.FindName("PlayerExtensions")).Visibility);
            Assert.Equal(Visibility.Visible, ((Button)panel.FindName("FavoriteStatus")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((Button)panel.FindName("OpenPlayerButton")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((Button)panel.FindName("PlaybackOrderButton")).Visibility);

            settings.NeteaseFavoriteShortcutEnabled = false;
            panel.ConfigurePlayerExtensions(settings);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)panel.FindName("PlayerExtensions")).Visibility);

            settings.NeteaseOpenPlayerEnabled = true;
            panel.ConfigurePlayerExtensions(settings);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)panel.FindName("PlayerExtensions")).Visibility);
            Assert.Equal(Visibility.Visible, ((Button)panel.FindName("OpenPlayerButton")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((Button)panel.FindName("FavoriteStatus")).Visibility);
        });
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task TaskbarSourceIconAndPlayerNameShareRenderedVerticalCenter(double scale)
    {
        await BundledWpfFontService.WarmUpAsync();
        RunSta(() =>
        {
            var panel = new LyricsControlPanelWindow(_ => { }, _ => { });
            try
            {
                panel.UpdateTrack(new TrackInfo("alignment", "Run Off", "Liyon", "", "Netease", TimeSpan.FromMinutes(3)),
                    false, null, null, false, PlayerSourceBadgeResolver.Resolve("Netease", new AppSettings()));
                ((TextBlock)panel.FindName("SourceText")).Foreground = new SolidColorBrush(Color.FromRgb(169, 173, 181));
                ((UIElement)panel.FindName("VisualRoot")).Opacity = 1;
                panel.Show();
                panel.UpdateLayout();
                var row = (Grid)panel.FindName("SourceRow");
                var mark = (Border)panel.FindName("SourceMark");
                var name = (TextBlock)panel.FindName("SourceText");
                var rowPosition = row.TranslatePoint(new System.Windows.Point(), panel);
                var markPosition = mark.TranslatePoint(new System.Windows.Point(), panel);
                var namePosition = name.TranslatePoint(new System.Windows.Point(), panel);
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth * scale), (int)Math.Ceiling(panel.ActualHeight * scale),
                    96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render((Visual)panel.Content);
                var pixels = ReadIconPixels(bitmap);
                var top = (int)Math.Floor(rowPosition.Y * scale);
                var bottom = (int)Math.Ceiling((rowPosition.Y + row.ActualHeight) * scale);
                var iconCenter = SourceInkVerticalCenter(bitmap, pixels, (int)(markPosition.X * scale),
                    (int)((markPosition.X + mark.ActualWidth) * scale), top, bottom);
                var nameCenter = SourceInkVerticalCenter(bitmap, pixels, (int)(namePosition.X * scale),
                    (int)((namePosition.X + name.ActualWidth) * scale), top, bottom);
                Assert.True(Math.Abs(iconCenter - nameCenter) <= 0.5,
                    $"Icon center {iconCenter} and text center {nameCenter} differ at {scale * 100}% DPI.");
                Assert.Equal(12, mark.ActualWidth);
                Assert.Equal(12, mark.ActualHeight);
                Assert.True(name.DesiredSize.Height <= name.ActualHeight);
            }
            finally { panel.Close(); }
        });
    }

    private static double SourceInkVerticalCenter(BitmapSource bitmap, byte[] pixels, int left, int right, int top, int bottom)
    {
        var first = bitmap.PixelHeight;
        var last = -1;
        for (var y = top; y < Math.Min(bottom, bitmap.PixelHeight); y++)
        {
            for (var x = left; x < Math.Min(right, bitmap.PixelWidth); x++)
            {
                var index = (y * bitmap.PixelWidth + x) * 4;
                if (pixels[index] <= 110 && pixels[index + 1] <= 110 && pixels[index + 2] <= 110) continue;
                first = Math.Min(first, y);
                last = Math.Max(last, y);
            }
        }
        Assert.True(last >= first, "Expected visible icon or player-name pixels.");
        return (first + last) / 2.0;
    }

    [Theory]
    [InlineData(12)]
    [InlineData(15)]
    [InlineData(18)]
    [InlineData(24)]
    public void TaskbarPanelSmallIconKeepsFilteredDetailsAtDifferentDpi(int physicalPixels)
    {
        RunSta(() =>
        {
            var panel = new LyricsControlPanelWindow(_ => { }, _ => { });
            try
            {
                var badge = PlayerSourceBadgeResolver.Resolve("Netease", new AppSettings());
                panel.UpdateTrack(new TrackInfo("icon", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3)),
                    false, null, null, false, badge);
                var sourceIcon = (Image)panel.FindName("SourceIcon");
                var source = Assert.IsAssignableFrom<BitmapSource>(sourceIcon.Source);

                // Compare actual output against area-filtered full-resolution artwork. The old
                // linear downscale skips narrow logo features and produces sharply aliased edges.
                var reference = RenderPanelIcon(source, BitmapScalingMode.HighQuality, physicalPixels);
                var aliased = RenderPanelIcon(source, BitmapScalingMode.LowQuality, physicalPixels);
                var actual = RenderPanelIcon(sourceIcon, physicalPixels);
                Assert.True(IconPixelDifference(actual, reference) < IconPixelDifference(aliased, reference) / 2,
                    $"Small icon lost filtered logo details at {physicalPixels}px.");
                Assert.Equal(12, sourceIcon.ActualWidth);
                Assert.Equal(12, sourceIcon.ActualHeight);
                Assert.True(sourceIcon.SnapsToDevicePixels);
                Assert.Contains(ReadIconPixels(actual).Where((_, index) => index % 4 == 3), alpha => alpha is > 0 and < 255);
            }
            finally { panel.Close(); }
        });
    }

    private static RenderTargetBitmap RenderPanelIcon(ImageSource source, BitmapScalingMode mode, int physicalPixels)
    {
        var icon = new Image { Source = source, Width = 12, Height = 12, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(icon, mode);
        return RenderPanelIcon(icon, physicalPixels);
    }

    private static RenderTargetBitmap RenderPanelIcon(Image icon, int physicalPixels)
    {
        icon.Measure(new Size(12, 12));
        icon.Arrange(new Rect(0, 0, 12, 12));
        var result = new RenderTargetBitmap(physicalPixels, physicalPixels,
            96 * physicalPixels / 12.0, 96 * physicalPixels / 12.0, PixelFormats.Pbgra32);
        result.Render(icon);
        return result;
    }

    private static byte[] ReadIconPixels(BitmapSource image)
    {
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }

    [Fact]
    public void TaskbarPanelCoverHidesPlaceholderBackdropWhenArtworkLoads()
    {
        RunSta(() =>
        {
            var panel = new LyricsControlPanelWindow(_ => { }, _ => { });
            try
            {
                var backdrop = Assert.IsType<Border>(panel.FindName("CoverFallbackBackdrop"));
                var fallback = Assert.IsType<TextBlock>(panel.FindName("CoverFallback"));
                var surface = Assert.IsType<Border>(panel.FindName("CoverSurface"));
                Assert.Same(backdrop.Parent, surface.Parent);
                Assert.Equal(Visibility.Visible, backdrop.Visibility);
                Assert.Equal(Visibility.Visible, fallback.Visibility);

                // Minimal 1x1 white PNG data URI.
                const string coverUri = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PchI7wAAAABJRU5ErkJggg==";
                panel.UpdateTrack(new TrackInfo("cover", "Song", "Artist", "", "Netease", TimeSpan.FromMinutes(3)),
                    false, coverUri, null, false, PlayerSourceBadgeResolver.Resolve("Netease", new AppSettings()));

                Assert.Equal(Visibility.Collapsed, backdrop.Visibility);
                Assert.Equal(Visibility.Collapsed, fallback.Visibility);
                Assert.NotNull(((ImageBrush)surface.Background).ImageSource);
            }
            finally { panel.Close(); }
        });
    }

    [Fact]
    public void FavoriteHeartBouncesOnlyWhenUserClickTurnsItLiked()
    {
        RunSta(() =>
        {
            var host = new Window
            {
                Width = 80,
                Height = 80,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                Left = -4000,
                Top = -4000
            };
            var button = new Button();
            var heart = new System.Windows.Shapes.Path();
            button.Content = heart;
            host.Content = button;
            try
            {
                host.Show();
                PlayerExtensionViewState MakeState(FavoriteStatus favorite, bool pending) => new(
                    "netease", true, true, true, true, true, true, true, true, !pending, false,
                    null, false, false, favorite, pending, null);

                // Initial cached Liked state (non-pending) must not bounce.
                PlayerExtensionPanelRenderer.PaintFavorite(MakeState(FavoriteStatus.Liked, pending: false), host, button, heart);
                Assert.False(heart.RenderTransform is ScaleTransform { HasAnimatedProperties: true });

                // Switching to NotLiked resets state without animating.
                PlayerExtensionPanelRenderer.PaintFavorite(MakeState(FavoriteStatus.NotLiked, pending: false), host, button, heart);
                Assert.False(heart.RenderTransform is ScaleTransform { HasAnimatedProperties: true });

                // User-initiated click transitions NotLiked -> Liked (pending=true), triggering centered (12, 12) bounce.
                PlayerExtensionPanelRenderer.PaintFavorite(MakeState(FavoriteStatus.Liked, pending: true), host, button, heart);
                if (SystemParameters.ClientAreaAnimation)
                {
                    var scale = Assert.IsType<ScaleTransform>(heart.RenderTransform);
                    Assert.Equal(12, scale.CenterX);
                    Assert.Equal(12, scale.CenterY);
                    Assert.True(scale.HasAnimatedProperties);
                }

                // Unliking cancels any active bounce animation and restores scale to 1.
                PlayerExtensionPanelRenderer.PaintFavorite(MakeState(FavoriteStatus.NotLiked, pending: true), host, button, heart);
                if (heart.RenderTransform is ScaleTransform resetScale)
                {
                    Assert.False(resetScale.HasAnimatedProperties);
                    Assert.Equal(1, resetScale.ScaleX);
                    Assert.Equal(1, resetScale.ScaleY);
                }
            }
            finally { host.Close(); }
        });
    }

    private static double IconPixelDifference(BitmapSource actual, BitmapSource reference)
    {
        var pixels = ReadIconPixels(actual);
        var expected = ReadIconPixels(reference);
        long difference = 0;
        for (var index = 0; index < pixels.Length; index++) difference += Math.Abs(pixels[index] - expected[index]);
        return (double)difference / pixels.Length;
    }
}
