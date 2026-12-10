using System.Windows;

namespace TaskbarLyrics.App;

internal readonly record struct FloatingExtensionRailPlacement(Rect RailBounds, Rect BridgeBounds, bool OnLeft);

internal readonly record struct FloatingLyricsPanelPlacement(Rect Bounds, bool Above)
{
    internal const double WideControlPanelHeight = 96;
    internal const double NarrowControlPanelHeight = 128;
    internal const double CompactControlPanelHeight = 56;
    internal const double ExtensionRailWidth = 40;
    internal const double ExtensionRailHeight = 124;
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

    internal static FloatingExtensionRailPlacement PlaceExtensionRail(Rect cardBounds, Rect workArea, double pixelsPerDip)
    {
        var width = ExtensionRailWidth * pixelsPerDip;
        var height = Math.Max(ExtensionRailHeight * pixelsPerDip, cardBounds.Height);
        var gap = ExtensionRailGap * pixelsPerDip;
        var rightX = cardBounds.Right + gap;
        var leftX = cardBounds.Left - gap - width;
        var onLeft = rightX + width > workArea.Right && leftX >= workArea.Left;
        var railX = onLeft
            ? leftX
            : Math.Clamp(rightX, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
        var railY = Math.Clamp(
            cardBounds.Top,
            workArea.Top,
            Math.Max(workArea.Top, workArea.Bottom - height));
        var railBounds = new Rect(railX, railY, width, height);
        var bridgeBounds = onLeft
            ? new Rect(railBounds.Right, railY, Math.Max(0, cardBounds.Left - railBounds.Right), height)
            : new Rect(cardBounds.Right, railY, Math.Max(0, railBounds.Left - cardBounds.Right), height);
        return new(railBounds, bridgeBounds, onLeft);
    }
}
