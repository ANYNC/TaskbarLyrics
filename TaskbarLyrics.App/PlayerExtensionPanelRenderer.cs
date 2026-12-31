using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using Button = System.Windows.Controls.Button;
using Path = System.Windows.Shapes.Path;
using FavoriteState = TaskbarLyrics.App.FavoriteStatus;
using SystemColors = System.Windows.SystemColors;

namespace TaskbarLyrics.App;

internal static class PlayerExtensionPanelRenderer
{
    private static readonly DependencyProperty LastFavoriteStateProperty = DependencyProperty.RegisterAttached(
        "LastFavoriteState", typeof(FavoriteState), typeof(PlayerExtensionPanelRenderer), new PropertyMetadata(FavoriteState.Unknown));

    private static readonly CubicEase PopOutEase = CreateFrozenEase(EasingMode.EaseOut);
    private static readonly CubicEase SettleEase = CreateFrozenEase(EasingMode.EaseInOut);
    private static readonly DoubleAnimationUsingKeyFrames FavoriteBounceAnimation = CreateFavoriteBounceAnimation();

    internal static readonly SolidColorBrush FavoriteLikedBrush = CreateFrozenBrush(Color.FromRgb(225, 55, 90));

    // Lucide 24x24 geometries: app-window, heart, list-music, and gap-cut *-off unsupported variants.
    internal static readonly Geometry OpenAppIcon = ReadIcon("M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M10,4 V8 M2,8 H22 M6,4 V8");
    internal static readonly Geometry OpenAppOffIcon = ReadIcon("M2,2 L22,22 M8,4 H20 A2,2 0 0 1 22,6 V17.2 M15.5,20 H4 A2,2 0 0 1 2,18 V6.5 M2,8 H4.2 M12,8 H22 M10,4 V6");
    internal static readonly Geometry FavoriteHeartIcon = ReadIcon("M19,14 C20.49,12.54 22,10.79 22,8.5 A5.5,5.5 0 0 0 16.5,3 C14.74,3 13.5,3.5 12,5 C10.5,3.5 9.26,3 7.5,3 A5.5,5.5 0 0 0 2,8.5 C2,10.8 3.5,12.55 5,14 L12,21 Z");
    internal static readonly Geometry FavoriteOffIcon = ReadIcon("M2,2 L22,22 M16.5,16.5 L12,21 L5,14 C3.5,12.55 2,10.8 2,8.5 A5.5,5.5 0 0 1 4.14,4.15 M8.76,3.1 C9.91,3.32 10.89,3.88 12,5 C13.5,3.5 14.74,3 16.5,3 A5.5,5.5 0 0 1 22,8.5 C22,10.62 20.7,12.28 19.33,13.67");
    internal static readonly Geometry ListMusicIcon = ReadIcon("M21,15 V6 M18.5,18 A2.5,2.5 0 1 0 18.5,13 A2.5,2.5 0 1 0 18.5,18 Z M12,12 H3 M16,6 H3 M12,18 H3");
    internal static readonly Geometry QueueOffIcon = ReadIcon("M2,2 L22,22 M10,6 H16 M3,6 H4 M3,12 H10 M3,18 H12 M21,14 V6");

    internal static void ApplyVisibility(PlayerExtensionViewState state, Button openButton, Button queueButton, Button favoriteButton)
    {
        openButton.Visibility = state.ShowOpenApp || (state.IsVisible && !state.OpenAppSupported) ? Visibility.Visible : Visibility.Collapsed;
        queueButton.Visibility = state.ShowPlaybackQueue || (state.IsVisible && !state.PlaybackQueueSupported) ? Visibility.Visible : Visibility.Collapsed;
        favoriteButton.Visibility = state.ShowFavorite || (state.IsVisible && !state.FavoriteSupported) ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static void PaintOpenApp(PlayerExtensionViewState state, Button button, Path icon)
    {
        if (!state.OpenAppSupported)
        {
            icon.Data = OpenAppOffIcon;
            ApplyStroke(icon, unsupported: true);
            button.IsEnabled = false;
            AutomationProperties.SetName(button, $"{Text.T("UI_OpenApp")} · {Text.T("UI_CapabilityUnsupported")}");
            return;
        }

        icon.Data = OpenAppIcon;
        ApplyStroke(icon, unsupported: false);
        button.IsEnabled = state.CanOpenApp;
        AutomationProperties.SetName(button, Text.T("UI_OpenApp"));
    }

    internal static void PaintPlaybackQueue(PlayerExtensionViewState state, Button button, Path icon, bool? light = null)
    {
        icon.Data = state.PlaybackQueueSupported ? ListMusicIcon : QueueOffIcon;
        ApplyStroke(icon, unsupported: !state.PlaybackQueueSupported);
        button.IsEnabled = state.CanOpenQueue;
        button.Tag = state.QueueOpen ? "accent" : null;
        if (state.QueueOpen)
        {
            if (SystemParameters.HighContrast)
            {
                button.Background = SystemColors.HighlightBrush;
                icon.Stroke = SystemColors.HighlightTextBrush;
            }
            else
            {
                button.Background = (light ?? NativeWindowTheme.IsLight) ? LightQueueOpenBackground : DarkQueueOpenBackground;
            }
        }
        else
        {
            button.ClearValue(System.Windows.Controls.Control.BackgroundProperty);
        }
        var label = Text.T("UI_QueueTitle");
        AutomationProperties.SetName(button, state.PlaybackQueueSupported ? label :
            $"{label} · {Text.T("UI_CapabilityUnsupported")}");
    }

    private static readonly SolidColorBrush LightQueueOpenBackground = CreateFrozenBrush(Color.FromArgb(22, 0, 0, 0));
    private static readonly SolidColorBrush DarkQueueOpenBackground = CreateFrozenBrush(Color.FromArgb(34, 255, 255, 255));

    internal static void PaintFavorite(PlayerExtensionViewState state, FrameworkElement host, Button button, Path heart)
    {
        if (!state.FavoriteSupported)
        {
            heart.Data = FavoriteOffIcon;
            heart.Fill = null;
            ApplyStroke(heart, unsupported: true);
            heart.Opacity = 1;
            ResetFavoriteBounce(heart);
            heart.SetValue(LastFavoriteStateProperty, FavoriteState.Unknown);
            button.Tag = null;
            button.IsEnabled = false;
            AutomationProperties.SetName(button, $"{Text.T("UI_PlayerFavorite")} · {Text.T("UI_CapabilityUnsupported")}");
            return;
        }

        var previousFavorite = (FavoriteState)heart.GetValue(LastFavoriteStateProperty);
        heart.SetValue(LastFavoriteStateProperty, state.Favorite);
        heart.Data = FavoriteHeartIcon;
        var liked = state.Favorite == FavoriteState.Liked;
        var likedTag = state.IsFavoriteReadOnly ? "read-only" : "accent";
        button.Tag = state.FavoritePending ? "pending" : liked ? likedTag : null;
        button.IsEnabled = state.CanToggleFavorite;
        if (liked)
        {
            var likedBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : FavoriteLikedBrush;
            heart.Fill = likedBrush;
            heart.Stroke = likedBrush;
            if (previousFavorite != FavoriteState.Liked && state.FavoritePending)
                TriggerFavoriteBounce(heart, host);
        }
        else
        {
            heart.Fill = null;
            ApplyStroke(heart, unsupported: state.Favorite == FavoriteState.Unknown);
            ResetFavoriteBounce(heart);
        }
        heart.Opacity = state.Favorite == FavoriteState.Unknown && !SystemParameters.HighContrast ? 0.65 : 1;
        var description = Text.T(state.Favorite switch
        {
            FavoriteState.Liked => "UI_PlayerFavoriteCached",
            FavoriteState.NotLiked => "UI_PlayerFavoriteNotLiked",
            _ => "UI_PlayerFavoriteUnknown"
        });
        var label = $"{Text.T(state.IsFavoriteReadOnly ? "UI_PlayerFavoriteReadOnly" : "UI_PlayerFavorite")} · {description}";
        var feedback = state.FavoriteFeedbackKey ?? (state.FavoritePending ? "UI_PlayerFavoritePending" :
            state.MissingFavoriteShortcut ? "UI_PlayerFavoriteBindingMissing" : null);
        AutomationProperties.SetName(button, feedback is null ? label : $"{label} · {Text.T(feedback)}");
    }

    private static void ApplyStroke(Path icon, bool unsupported)
    {
        if (SystemParameters.HighContrast)
            icon.Stroke = unsupported ? SystemColors.GrayTextBrush : SystemColors.WindowTextBrush;
        else
            icon.SetResourceReference(Shape.StrokeProperty, unsupported ? "PanelSubtle" : "PanelForeground");
    }

    private static void TriggerFavoriteBounce(Path heart, FrameworkElement host)
    {
        if (!host.IsVisible || !SystemParameters.ClientAreaAnimation) return;
        var scale = EnsureHeartScaleTransform(heart);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, FavoriteBounceAnimation, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, FavoriteBounceAnimation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void ResetFavoriteBounce(Path heart)
    {
        if (heart.RenderTransform is not ScaleTransform scale) return;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        scale.ScaleX = 1;
        scale.ScaleY = 1;
    }

    private static ScaleTransform EnsureHeartScaleTransform(Path heart)
    {
        if (heart.RenderTransform is ScaleTransform existing && !existing.IsFrozen) return existing;
        // FavoriteHeart sits inside a 24x24 Canvas; scale around the heart center (12, 12).
        var scale = new ScaleTransform(1, 1, 12, 12);
        heart.RenderTransform = scale;
        return scale;
    }

    private static DoubleAnimationUsingKeyFrames CreateFavoriteBounceAnimation()
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.86, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1.18, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(95)), PopOutEase));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), SettleEase));
        animation.Freeze();
        return animation;
    }

    private static CubicEase CreateFrozenEase(EasingMode mode)
    {
        var ease = new CubicEase { EasingMode = mode };
        ease.Freeze();
        return ease;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Geometry ReadIcon(string path)
    {
        var icon = Geometry.Parse(path);
        icon.Freeze();
        return icon;
    }
}
