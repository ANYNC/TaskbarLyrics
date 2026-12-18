using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskbarLyrics.Installer.UI;

[StructLayout(LayoutKind.Sequential)]
internal struct ColorF
{
    public float R;
    public float G;
    public float B;
    public float A;

    public ColorF(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    public static ColorF FromRgba(byte r, byte g, byte b, float a = 1f) =>
        new(r / 255f, g / 255f, b / 255f, a);

    public ColorF WithAlpha(float alpha) => new(R, G, B, A * alpha);

    public static ColorF Lerp(ColorF from, ColorF to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new ColorF(
            from.R + (to.R - from.R) * t,
            from.G + (to.G - from.G) * t,
            from.B + (to.B - from.B) * t,
            from.A + (to.A - from.A) * t);
    }

    public uint ToColorRef()
    {
        var r = (uint)Math.Clamp((int)MathF.Round(R * 255f), 0, 255);
        var g = (uint)Math.Clamp((int)MathF.Round(G * 255f), 0, 255);
        var b = (uint)Math.Clamp((int)MathF.Round(B * 255f), 0, 255);
        return r | (g << 8) | (b << 16);
    }
}

internal sealed class InstallerTheme
{
    public required bool IsDark { get; init; }
    public required ColorF WindowBg { get; init; }
    public required ColorF WindowBorder { get; init; }
    public required ColorF SubtleBg { get; init; }
    public required ColorF HoverBg { get; init; }
    public required ColorF Border { get; init; }
    public required ColorF BorderStrong { get; init; }
    public required ColorF Fg { get; init; }
    public required ColorF Muted { get; init; }
    public required ColorF Faint { get; init; }
    public required ColorF Primary { get; init; }
    public required ColorF PrimaryHover { get; init; }
    public required ColorF PrimaryFg { get; init; }
    public required ColorF Secondary { get; init; }
    public required ColorF SecondaryHover { get; init; }
    public required ColorF InputBg { get; init; }
    public required ColorF Success { get; init; }
    public required ColorF Destructive { get; init; }
    public required ColorF DestructiveBg { get; init; }
    public required ColorF DestructiveBgHover { get; init; }
    public required ColorF Track { get; init; }
    public required ColorF CloseHoverBg { get; init; }
    public required ColorF CloseHoverFg { get; init; }

    // Neutral gray dark palette aligned with settings-ui (--background #111111 / --sidebar #181818 / --foreground #F2F2F2)
    public static InstallerTheme Dark { get; } = new()
    {
        IsDark = true,
        WindowBg = ColorF.FromRgba(0x11, 0x11, 0x11),
        WindowBorder = ColorF.FromRgba(0x29, 0x29, 0x29),
        SubtleBg = ColorF.FromRgba(0x18, 0x18, 0x18),
        HoverBg = ColorF.FromRgba(0xF6, 0xF6, 0xF6, 0.075f),
        Border = ColorF.FromRgba(0xF6, 0xF6, 0xF6, 0.095f),
        BorderStrong = ColorF.FromRgba(0xF6, 0xF6, 0xF6, 0.15f),
        Fg = ColorF.FromRgba(0xF2, 0xF2, 0xF2),
        Muted = ColorF.FromRgba(0xA9, 0xA9, 0xA9),
        Faint = ColorF.FromRgba(0x91, 0x91, 0x91),
        Primary = ColorF.FromRgba(0xE5, 0xE5, 0xE5),
        PrimaryHover = ColorF.FromRgba(0xF2, 0xF2, 0xF2),
        PrimaryFg = ColorF.FromRgba(0x18, 0x18, 0x18),
        Secondary = ColorF.FromRgba(0x29, 0x29, 0x29),
        SecondaryHover = ColorF.FromRgba(0x34, 0x34, 0x34),
        InputBg = ColorF.FromRgba(0x14, 0x14, 0x14),
        Success = ColorF.FromRgba(0x1D, 0xD3, 0x84),
        Destructive = ColorF.FromRgba(0xFF, 0x64, 0x67),
        DestructiveBg = ColorF.FromRgba(0xFF, 0x64, 0x67, 0.14f),
        DestructiveBgHover = ColorF.FromRgba(0xFF, 0x64, 0x67, 0.22f),
        Track = ColorF.FromRgba(0xF6, 0xF6, 0xF6, 0.10f),
        CloseHoverBg = ColorF.FromRgba(0xC4, 0x2B, 0x1C),
        CloseHoverFg = ColorF.FromRgba(0xFF, 0xFF, 0xFF)
    };

    // Neutral gray light palette aligned with settings-ui (--background #F5F5F5 / --sidebar #EFEFEF / --foreground #171717)
    public static InstallerTheme Light { get; } = new()
    {
        IsDark = false,
        WindowBg = ColorF.FromRgba(0xF5, 0xF5, 0xF5),
        WindowBorder = ColorF.FromRgba(0xDC, 0xDC, 0xDC),
        SubtleBg = ColorF.FromRgba(0xEF, 0xEF, 0xEF),
        HoverBg = ColorF.FromRgba(0x1A, 0x1A, 0x1A, 0.06f),
        Border = ColorF.FromRgba(0x1A, 0x1A, 0x1A, 0.095f),
        BorderStrong = ColorF.FromRgba(0x1A, 0x1A, 0x1A, 0.15f),
        Fg = ColorF.FromRgba(0x17, 0x17, 0x17),
        Muted = ColorF.FromRgba(0x59, 0x59, 0x59),
        Faint = ColorF.FromRgba(0x69, 0x69, 0x69),
        Primary = ColorF.FromRgba(0x20, 0x20, 0x20),
        PrimaryHover = ColorF.FromRgba(0x14, 0x14, 0x14),
        PrimaryFg = ColorF.FromRgba(0xFF, 0xFF, 0xFF),
        Secondary = ColorF.FromRgba(0xE8, 0xE8, 0xE8),
        SecondaryHover = ColorF.FromRgba(0xE0, 0xE0, 0xE0),
        InputBg = ColorF.FromRgba(0xFF, 0xFF, 0xFF),
        Success = ColorF.FromRgba(0x00, 0x77, 0x3D),
        Destructive = ColorF.FromRgba(0xE7, 0x00, 0x0B),
        DestructiveBg = ColorF.FromRgba(0xE7, 0x00, 0x0B, 0.10f),
        DestructiveBgHover = ColorF.FromRgba(0xE7, 0x00, 0x0B, 0.16f),
        Track = ColorF.FromRgba(0x1A, 0x1A, 0x1A, 0.10f),
        CloseHoverBg = ColorF.FromRgba(0xC4, 0x2B, 0x1C),
        CloseHoverFg = ColorF.FromRgba(0xFF, 0xFF, 0xFF)
    };

    public static InstallerTheme DetectSystemTheme() =>
        IsSystemLightTheme() ? Light : Dark;

    public static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i != 0;
        }
        catch
        {
            return false;
        }
    }
}
