using System.Windows;

namespace TaskbarLyrics.App;

internal readonly record struct FloatingLyricsPanelPlacement(Rect Bounds, bool Above)
{
    internal static double GetHeight(double widthInDips, bool playbackControls = true, bool playerExtensions = false)
    {
        if (!playbackControls) return 56;
        var narrow = widthInDips < 220;
        if (!playerExtensions) return narrow ? 128 : 96;
        return narrow ? 158 : 106;
    }

    internal static FloatingLyricsPanelPlacement Follow(Rect lyrics, bool above, double pixelsPerDip,
        bool playbackControls = true, bool playerExtensions = false)
    {
        var height = GetHeight(lyrics.Width / pixelsPerDip, playbackControls, playerExtensions) * pixelsPerDip;
        return new(new Rect(lyrics.Left, above ? lyrics.Top - height : lyrics.Bottom, lyrics.Width, height), above);
    }

    internal static FloatingLyricsPanelPlacement Place(Rect lyrics, Rect workArea, double pixelsPerDip,
        bool playbackControls = true, bool playerExtensions = false)
    {
        var height = GetHeight(lyrics.Width / pixelsPerDip, playbackControls, playerExtensions) * pixelsPerDip;
        var below = Math.Max(0, workArea.Bottom - lyrics.Bottom);
        var above = Math.Max(0, lyrics.Top - workArea.Top);
        var opensAbove = below < height && above > below;
        height = Math.Min(height, opensAbove ? above : below);
        return new(new Rect(lyrics.Left, opensAbove ? lyrics.Top - height : lyrics.Bottom,
            lyrics.Width, height), opensAbove);
    }
}
