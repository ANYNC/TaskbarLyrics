using System.Windows;

namespace TaskbarLyrics.App;

internal readonly record struct FloatingExtensionRailPlacement(Rect RailBounds, Rect BridgeBounds, bool OnLeft);

internal readonly record struct FloatingLyricsPanelPlacement(Rect Bounds, bool Above)
{
    internal const double WideControlPanelHeight = 96;
    internal const double NarrowControlPanelHeight = 128;
    internal const double CompactControlPanelHeight = 56;
    internal const double ExtensionRailWidth = 46;
    internal const double ExtensionRailHeight = 146;
    internal const double ExtensionRailGap = 8;
    internal const double MinimumFloatingExtensionLyricsHeight = ExtensionRailHeight - WideControlPanelHeight;

    internal static double GetHeight(double widthInDips, bool playbackControls = true) =>
        !playbackControls ? CompactControlPanelHeight : widthInDips < 220 ? NarrowControlPanelHeight : WideControlPanelHeight;

    internal static FloatingLyricsPanelPlacement Follow(Rect lyrics, bool above, double pixelsPerDip, bool playbackControls = true)
    {
        var height = GetHeight(lyrics.Width / pixelsPerDip, playbackControls) * pixelsPerDip;
        return new(new Rect(lyrics.Left, above ? lyrics.Top - height : lyrics.Bottom, lyrics.Width, height), above);
    }

    internal static FloatingLyricsPanelPlacement Place(Rect lyrics, Rect workArea, double pixelsPerDip, bool playbackControls = true)
    {
        var height = GetHeight(lyrics.Width / pixelsPerDip, playbackControls) * pixelsPerDip;
        var below = Math.Max(0, workArea.Bottom - lyrics.Bottom);
        var above = Math.Max(0, lyrics.Top - workArea.Top);
        var opensAbove = below < height && above > below;
        height = Math.Min(height, opensAbove ? above : below);
        return new(new Rect(lyrics.Left, opensAbove ? lyrics.Top - height : lyrics.Bottom,
            lyrics.Width, height), opensAbove);
    }

    internal static FloatingExtensionRailPlacement PlaceExtensionRail(Rect cardBounds, Rect screenBounds, double pixelsPerDip)
    {
        var (width, height) = GetExtensionRailSize(cardBounds, pixelsPerDip);
        var gap = ExtensionRailGap * pixelsPerDip;
        var rightX = cardBounds.Right + gap;
        var leftX = cardBounds.Left - gap - width;
        var onLeft = rightX + width > screenBounds.Right && leftX >= screenBounds.Left;
        var railX = onLeft
            ? leftX
            : Math.Clamp(rightX, screenBounds.Left, Math.Max(screenBounds.Left, screenBounds.Right - width));
        var railY = Math.Clamp(
            cardBounds.Top,
            screenBounds.Top,
            Math.Max(screenBounds.Top, screenBounds.Bottom - height));
        return CreateExtensionRailPlacement(cardBounds, new Rect(railX, railY, width, height), onLeft);
    }

    internal static FloatingExtensionRailPlacement FollowExtensionRail(Rect cardBounds, Rect previousCardBounds,
        FloatingExtensionRailPlacement previousRail, double previousScale, double pixelsPerDip)
    {
        var onLeft = previousRail.OnLeft;
        var previousEdge = onLeft ? previousCardBounds.Left : previousCardBounds.Right;
        var currentEdge = onLeft ? cardBounds.Left : cardBounds.Right;
        var scaleRatio = pixelsPerDip / previousScale;
        var railX = currentEdge + (previousRail.RailBounds.Left - previousEdge) * scaleRatio;
        var railY = cardBounds.Top + (previousRail.RailBounds.Top - previousCardBounds.Top) * scaleRatio;
        var (width, height) = GetExtensionRailSize(cardBounds, pixelsPerDip);
        return CreateExtensionRailPlacement(cardBounds, new Rect(railX, railY, width, height), onLeft);
    }

    private static (double Width, double Height) GetExtensionRailSize(Rect cardBounds, double pixelsPerDip) =>
        (ExtensionRailWidth * pixelsPerDip, Math.Max(ExtensionRailHeight * pixelsPerDip, cardBounds.Height));

    private static FloatingExtensionRailPlacement CreateExtensionRailPlacement(Rect cardBounds, Rect railBounds, bool onLeft)
    {
        var bridgeBounds = onLeft
            ? new Rect(railBounds.Right, railBounds.Top, Math.Max(0, cardBounds.Left - railBounds.Right), railBounds.Height)
            : new Rect(cardBounds.Right, railBounds.Top, Math.Max(0, railBounds.Left - cardBounds.Right), railBounds.Height);
        return new(railBounds, bridgeBounds, onLeft);
    }
}
