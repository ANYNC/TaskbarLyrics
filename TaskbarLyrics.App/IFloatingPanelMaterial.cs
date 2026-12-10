using System.Windows;

namespace TaskbarLyrics.App;

internal interface IFloatingPanelMaterial : IDisposable
{
    IntPtr Handle { get; }
    IntPtr BottomHandle => Handle;
    void Position(Rect cardBounds, double scale, IntPtr lyricsHandle);
    bool EnsureBelow(IntPtr lyricsHandle);
    void Configure(bool light, double brightness, double tintOpacity, double blurAmount);
    Task PrepareAsync(CancellationToken cancellationToken);
    void SetVisible(bool visible, bool immediate = false);
}
