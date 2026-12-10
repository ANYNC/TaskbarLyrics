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
    // Lucide 24x24 geometries: app-window, heart, list-music, repeat, repeat-1, shuffle, and gap-cut *-off unsupported variants.
    private static readonly Geometry OpenAppIcon = ReadIcon("M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M10,4 V8 M2,8 H22 M6,4 V8");
    private static readonly Geometry OpenAppOffIcon = ReadIcon("M2,2 L22,22 M8,4 H20 A2,2 0 0 1 22,6 V17.2 M15.5,20 H4 A2,2 0 0 1 2,18 V6.5 M2,8 H4.2 M12,8 H22 M10,4 V6");
    private static readonly Geometry FavoriteHeartIcon = ReadIcon("M19,14 C20.49,12.54 22,10.79 22,8.5 A5.5,5.5 0 0 0 16.5,3 C14.74,3 13.5,3.5 12,5 C10.5,3.5 9.26,3 7.5,3 A5.5,5.5 0 0 0 2,8.5 C2,10.8 3.5,12.55 5,14 L12,21 Z");
    private static readonly Geometry FavoriteOffIcon = ReadIcon("M2,2 L22,22 M16.5,16.5 L12,21 L5,14 C3.5,12.55 2,10.8 2,8.5 A5.5,5.5 0 0 1 4.14,4.15 M8.76,3.1 C9.91,3.32 10.89,3.88 12,5 C13.5,3.5 14.74,3 16.5,3 A5.5,5.5 0 0 1 22,8.5 C22,10.62 20.7,12.28 19.33,13.67");
    private static readonly Geometry SequentialIcon = ReadIcon("M21,15 V6 M18.5,18 A2.5,2.5 0 1 0 18.5,13 A2.5,2.5 0 1 0 18.5,18 Z M12,12 H3 M16,6 H3 M12,18 H3");
    private static readonly Geometry RepeatIcon = ReadIcon("M17,2 L21,6 L17,10 M3,11 V10 A4,4 0 0 1 7,6 H21 M7,22 L3,18 L7,14 M21,13 V14 A4,4 0 0 1 17,18 H3");
    private static readonly Geometry RepeatTrackIcon = ReadIcon("M17,2 L21,6 L17,10 M3,11 V10 A4,4 0 0 1 7,6 H21 M7,22 L3,18 L7,14 M21,13 V14 A4,4 0 0 1 17,18 H3 M11,10 H12 V14");
    private static readonly Geometry ShuffleIcon = ReadIcon("M18,14 L22,18 L18,22 M18,2 L22,6 L18,10 M2,18 H3.973 A4,4 0 0 0 7.273,16.3 L12.727,7.7 A4,4 0 0 1 16.027,6 H22 M2,6 H3.972 A4,4 0 0 1 7.572,8.2 M22,18 H15.959 A4,4 0 0 1 12.659,16.2 L12.3,15.75");
    private static readonly Geometry PlaybackOrderOffIcon = ReadIcon("M2,2 L22,22 M17,2 L21,6 L17,10 M3,11 V10 A4,4 0 0 1 3.6,7.9 M10,6 H21 M7,22 L3,18 L7,14 M21,13 V14 A4,4 0 0 1 20.4,16.1 M14,18 H3");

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
        OpenPlayerButton.Visibility = state.ShowOpenApp || (state.IsVisible && !state.OpenAppSupported) ? Visibility.Visible : Visibility.Collapsed;
        PlaybackOrderButton.Visibility = state.ShowPlaybackOrder || (state.IsVisible && !state.PlaybackOrderSupported) ? Visibility.Visible : Visibility.Collapsed;
        FavoriteStatus.Visibility = state.ShowFavorite || (state.IsVisible && !state.FavoriteSupported) ? Visibility.Visible : Visibility.Collapsed;
        var visibility = state.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (PlayerExtensions.Visibility != visibility)
        {
            PlayerExtensions.Visibility = visibility;
            Width = Surface.Width + (state.IsVisible ? PlayerExtensions.Width + PlayerExtensions.Margin.Left : 0);
            if (CanInteract) UpdateOpenPlacement();
        }

        PaintOpenApp();
        PaintPlaybackOrder();
        PaintFavorite();
    }

    private void PaintOpenApp()
    {
        var state = _extensions.State;
        if (!state.OpenAppSupported)
        {
            OpenPlayerIcon.Data = OpenAppOffIcon;
            ApplyExtensionStroke(OpenPlayerIcon, unsupported: true);
            OpenPlayerButton.IsEnabled = false;
            AutomationProperties.SetName(OpenPlayerButton, $"{Text.T("UI_OpenApp")} · {Text.T("UI_CapabilityUnsupported")}");
            return;
        }

        OpenPlayerIcon.Data = OpenAppIcon;
        ApplyExtensionStroke(OpenPlayerIcon, unsupported: false);
        OpenPlayerButton.IsEnabled = state.CanOpenApp;
        AutomationProperties.SetName(OpenPlayerButton, Text.T("UI_OpenApp"));
    }

    private void PaintPlaybackOrder()
    {
        var state = _extensions.State;
        if (!state.PlaybackOrderSupported)
        {
            PlaybackOrderIcon.Data = PlaybackOrderOffIcon;
            ApplyExtensionStroke(PlaybackOrderIcon, unsupported: true);
            PlaybackOrderButton.Tag = null;
            PlaybackOrderButton.IsEnabled = false;
            AutomationProperties.SetName(PlaybackOrderButton, $"{Text.T("UI_PlayerPlaybackOrder")} · {Text.T("UI_CapabilityUnsupported")}");
            return;
        }

        ApplyExtensionStroke(PlaybackOrderIcon, unsupported: false);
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
        if (!state.FavoriteSupported)
        {
            FavoriteHeart.Data = FavoriteOffIcon;
            FavoriteHeart.Fill = null;
            ApplyExtensionStroke(FavoriteHeart, unsupported: true);
            FavoriteHeart.Opacity = 1;
            FavoriteStatus.Tag = null;
            FavoriteStatus.IsEnabled = false;
            AutomationProperties.SetName(FavoriteStatus, $"{Text.T("UI_PlayerFavorite")} · {Text.T("UI_CapabilityUnsupported")}");
            return;
        }

        FavoriteHeart.Data = FavoriteHeartIcon;
        FavoriteHeart.Stroke = null;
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

    private static void ApplyExtensionStroke(System.Windows.Shapes.Path icon, bool unsupported)
    {
        if (SystemParameters.HighContrast)
            icon.Stroke = unsupported ? SystemColors.GrayTextBrush : SystemColors.WindowTextBrush;
        else
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, unsupported ? "PanelSubtle" : "PanelForeground");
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
