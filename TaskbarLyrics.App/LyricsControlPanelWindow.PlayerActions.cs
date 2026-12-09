using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskbarLyrics.Core.Models;
using SystemColors = System.Windows.SystemColors;
using FavoriteState = TaskbarLyrics.App.FavoriteStatus;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

public partial class LyricsControlPanelWindow
{
    // Lucide 24x24 geometries: list-music, repeat, repeat-1, shuffle.
    private static readonly Geometry SequentialIcon = ReadIcon("M21,15 V6 M18.5,18 A2.5,2.5 0 1 0 18.5,13 A2.5,2.5 0 1 0 18.5,18 Z M12,12 H3 M16,6 H3 M12,18 H3");
    private static readonly Geometry RepeatIcon = ReadIcon("M17,2 L21,6 L17,10 M3,11 V10 A4,4 0 0 1 7,6 H21 M7,22 L3,18 L7,14 M21,13 V14 A4,4 0 0 1 17,18 H3");
    private static readonly Geometry RepeatTrackIcon = ReadIcon("M17,2 L21,6 L17,10 M3,11 V10 A4,4 0 0 1 7,6 H21 M7,22 L3,18 L7,14 M21,13 V14 A4,4 0 0 1 17,18 H3 M11,10 H12 V14");
    private static readonly Geometry ShuffleIcon = ReadIcon("M18,14 L22,18 L18,22 M18,2 L22,6 L18,10 M2,18 H3.973 A4,4 0 0 0 7.273,16.3 L12.727,7.7 A4,4 0 0 1 16.027,6 H22 M2,6 H3.972 A4,4 0 0 1 7.572,8.2 M22,18 H15.959 A4,4 0 0 1 12.659,16.2 L12.3,15.75");

    private DateTimeOffset _suppressSyntheticFocusUntil;
    private MediaHotkeyBinding? _suppressedSyntheticBinding;

    internal Action<string>? OpenPlayerSettings { private get; set; }

    private void OnOpenPlayerSettings(object sender, RoutedEventArgs e)
    {
        if (!CanInteract || !_extensions.State.IsVisible || _extensions.State.SettingsSourceId is not { } id ||
            OpenPlayerSettings is not { } open) return;
        HidePanel();
        open(id);
    }

    internal void UpdatePlayerExtensions(PlayerExtensionContext? context) => _extensions.Update(context);

    private void PaintPlayerExtensions()
    {
        var state = _extensions.State;
        OpenPlayerButton.Visibility = state.ShowOpenApp ? Visibility.Visible : Visibility.Collapsed;
        OpenPlayerButton.IsEnabled = state.CanOpenApp;
        PlaybackOrderButton.Visibility = state.ShowPlaybackOrder ? Visibility.Visible : Visibility.Collapsed;
        FavoriteStatus.Visibility = state.ShowFavorite ? Visibility.Visible : Visibility.Collapsed;
        var visibility = state.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (PlayerExtensions.Visibility != visibility)
        {
            PlayerExtensions.Visibility = visibility;
            Width = Surface.Width + (state.IsVisible ? PlayerExtensions.Width + PlayerExtensions.Margin.Left : 0);
            if (CanInteract) UpdateOpenPlacement();
        }

        PaintPlaybackOrder();
        PaintFavorite();
    }

    private void PaintPlaybackOrder()
    {
        var state = _extensions.State;
        PlaybackOrderIcon.Data = state.Order switch
        {
            PlaybackOrder.Sequential => SequentialIcon,
            PlaybackOrder.RepeatList => RepeatIcon,
            PlaybackOrder.RepeatTrack => RepeatTrackIcon,
            PlaybackOrder.Shuffle => ShuffleIcon,
            _ => RepeatIcon
        };
        var description = Text.T(state.Order switch
        {
            PlaybackOrder.Sequential => "UI_PlayerSequential",
            PlaybackOrder.RepeatList => "UI_PlayerRepeatList",
            PlaybackOrder.RepeatTrack => "UI_PlayerRepeatTrack",
            PlaybackOrder.Shuffle => "UI_PlayerShuffle",
            _ => "UI_PlayerPlaybackOrderUnknown"
        });
        var label = Text.T(state.OrderPending ? "UI_PlayerPlaybackOrderPending" : "UI_PlayerPlaybackOrder");
        PlaybackOrderButton.Tag = state.OrderPending ? "pending" : null;
        PlaybackOrderButton.IsEnabled = state.CanChangeOrder;
        var detail = state.OrderFailed ? Text.T("UI_PlayerPlaybackOrderFailed") :
            !state.CanChangeOrder && !state.OrderPending ? Text.T("UI_PlayerPlaybackOrderUnavailable") : description;
        AutomationProperties.SetName(PlaybackOrderButton, $"{label} · {detail}");
    }

    private void PaintFavorite()
    {
        var state = _extensions.State;
        var liked = state.Favorite == FavoriteState.Liked;
        FavoriteStatus.Tag = state.FavoritePending ? "pending" : null;
        FavoriteStatus.IsEnabled = state.CanToggleFavorite;
        FavoriteHeart.Fill = SystemParameters.HighContrast
            ? (liked ? SystemColors.WindowTextBrush : SystemColors.GrayTextBrush)
            : liked ? FavoriteLikedBrush : (System.Windows.Media.Brush)FindResource("PanelSubtle");
        FavoriteHeart.Opacity = state.Favorite == FavoriteState.Unknown && !SystemParameters.HighContrast ? 0.65 : 1;
        var description = Text.T(state.Favorite switch
        {
            FavoriteState.Liked => "UI_PlayerFavoriteCached",
            FavoriteState.NotLiked => "UI_PlayerFavoriteNotLiked",
            _ => "UI_PlayerFavoriteUnknown"
        });
        var label = $"{Text.T("UI_PlayerFavorite")} · {description}";
        var feedback = state.FavoriteFeedbackKey ?? (state.FavoritePending ? "UI_PlayerFavoritePending" :
            state.MissingFavoriteShortcut ? "UI_PlayerFavoriteBindingMissing" : null);
        AutomationProperties.SetName(FavoriteStatus, feedback is null ? label : $"{label} · {Text.T(feedback)}");
    }

    private void OnOpenPlayer(object sender, RoutedEventArgs e)
    {
        if (!CanInteract || !OpenPlayerButton.IsEnabled) return;
        AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenApp"));
        TaskObserver.Observe(OpenPlayerAsync(), "open player");
    }

    private async Task OpenPlayerAsync()
    {
        var opened = await _extensions.OpenAppAsync();
        if (!CanInteract) return;
        if (opened == true) HidePanel();
        else if (opened == false) AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenPlayerUnavailable"));
    }

    private void OnPlaybackOrderClick(object sender, RoutedEventArgs e)
    {
        if (CanInteract && PlaybackOrderButton.IsEnabled)
            TaskObserver.Observe(_extensions.CycleOrderAsync(), "playback mode command");
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (!CanInteract || !FavoriteStatus.IsEnabled) return;
        var pointer = !ShowKeyboardFocus;
        TaskObserver.Observe(_extensions.ToggleFavoriteAsync(async (binding, cancellationToken) =>
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            cancellationToken.ThrowIfCancellationRequested();
            if (pointer && binding is { } shortcut)
            {
                _suppressedSyntheticBinding = shortcut;
                _suppressSyntheticFocusUntil = _timeProvider.GetUtcNow().AddMilliseconds(250);
            }
        }), "favorite command");
    }

    private bool IsSuppressedSyntheticFavoriteKey(Key key)
    {
        if (ShowKeyboardFocus || _suppressedSyntheticBinding is not { } binding) return false;
        if (_timeProvider.GetUtcNow() > _suppressSyntheticFocusUntil)
        {
            _suppressedSyntheticBinding = null;
            return false;
        }
        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == binding.VirtualKey) return true;
        return key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.System;
    }

    private static Geometry ReadIcon(string path)
    {
        var icon = Geometry.Parse(path);
        icon.Freeze();
        return icon;
    }
}
