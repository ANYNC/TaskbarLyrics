using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using TaskbarLyrics.Core.Utilities;

namespace TaskbarLyrics.App;

public partial class LyricsControlPanelWindow
{
    private DateTimeOffset _suppressSyntheticFocusUntil;
    private MediaHotkeyBinding? _suppressedSyntheticBinding;

    internal Action<string>? OpenPlayerSettings { private get; set; }

    private void OnOpenPlayerSettings(object sender, RoutedEventArgs e)
    {
        if (!CanInteract || !_extensions.State.IsVisible || _extensions.State.SettingsSourceId is not { } id ||
            OpenPlayerSettings is not { } open) return;
        HidePanel(immediate: true);
        open(id);
    }

    internal void UpdatePlayerExtensions(PlayerExtensionContext? context) => _extensions.Update(context);

    private void PaintPlayerExtensions()
    {
        var state = _extensions.State;
        PlayerExtensionPanelRenderer.ApplyVisibility(state, OpenPlayerButton, PlaybackQueueButton, FavoriteStatus);
        var visibility = state.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (PlayerExtensions.Visibility != visibility)
        {
            PlayerExtensions.Visibility = visibility;
            Width = Surface.Width + (state.IsVisible ? PlayerExtensions.Width + PlayerExtensions.Margin.Left : 0);
            if (CanInteract) UpdateOpenPlacement();
        }

        PaintOpenApp();
        PaintPlaybackQueue();
        PaintFavorite();
    }

    private void PaintOpenApp() =>
        PlayerExtensionPanelRenderer.PaintOpenApp(_extensions.State, OpenPlayerButton, OpenPlayerIcon);

    private void PaintPlaybackQueue() =>
        PlayerExtensionPanelRenderer.PaintPlaybackQueue(_extensions.State, PlaybackQueueButton, PlaybackQueueIcon);

    private void PaintFavorite() =>
        PlayerExtensionPanelRenderer.PaintFavorite(_extensions.State, this, FavoriteStatus, FavoriteHeart);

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

    private void OnPlaybackQueueClick(object sender, RoutedEventArgs e)
    {
        if (CanInteract && PlaybackQueueButton.IsEnabled)
            PlaybackQueueWindow.Toggle(this, _extensions, CreateMaterial, NativeWindowInteraction.GetScreenBounds(this),
                NativeWindowTheme.IsLight, _materialBrightness, _materialTintOpacity, _materialBlurAmount,
                onGroupDeactivated: DismissOnGroupDeactivation);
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
}
