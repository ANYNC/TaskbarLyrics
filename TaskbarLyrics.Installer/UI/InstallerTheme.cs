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

    // Subtle warm-stone dark palette (avoids cold blue-zinc cast on neutral displays)
    public static InstallerTheme Dark { get; } = new()
    {
        IsDark = true,
        WindowBg = ColorF.FromRgba(0x15, 0x14, 0x13),
        WindowBorder = ColorF.FromRgba(0x2A, 0x27, 0x25),
        SubtleBg = ColorF.FromRgba(0x1A, 0x18, 0x17),
        HoverBg = ColorF.FromRgba(0xFF, 0xF7, 0xEE, 0.07f),
        Border = ColorF.FromRgba(0xFF, 0xF4, 0xE8, 0.075f),
        BorderStrong = ColorF.FromRgba(0xFF, 0xF4, 0xE8, 0.125f),
        Fg = ColorF.FromRgba(0xF5, 0xF2, 0xEE),
        Muted = ColorF.FromRgba(0xA6, 0x9F, 0x97),
        Faint = ColorF.FromRgba(0x76, 0x70, 0x6A),
        Primary = ColorF.FromRgba(0xF2, 0xED, 0xE7),
        PrimaryHover = ColorF.FromRgba(0xFA, 0xF7, 0xF2),
        PrimaryFg = ColorF.FromRgba(0x16, 0x14, 0x12),
        Secondary = ColorF.FromRgba(0x23, 0x20, 0x1E),
        SecondaryHover = ColorF.FromRgba(0x2D, 0x29, 0x26),
        InputBg = ColorF.FromRgba(0x11, 0x10, 0x0F),
        Success = ColorF.FromRgba(0x34, 0xD3, 0x99),
        Destructive = ColorF.FromRgba(0xFF, 0x69, 0x6B),
        DestructiveBg = ColorF.FromRgba(0xFF, 0x69, 0x6B, 0.14f),
        DestructiveBgHover = ColorF.FromRgba(0xFF, 0x69, 0x6B, 0.22f),
        Track = ColorF.FromRgba(0xFF, 0xF5, 0xEA, 0.095f),
        CloseHoverBg = ColorF.FromRgba(0xC4, 0x2B, 0x1C),
        CloseHoverFg = ColorF.FromRgba(0xFF, 0xFF, 0xFF)
    };

    // Subtle warm-stone light palette
    public static InstallerTheme Light { get; } = new()
    {
        IsDark = false,
        WindowBg = ColorF.FromRgba(0xFB, 0xF9, 0xF6),
        WindowBorder = ColorF.FromRgba(0xDD, 0xD7, 0xCF),
        SubtleBg = ColorF.FromRgba(0xF4, 0xF1, 0xEC),
        HoverBg = ColorF.FromRgba(0x1C, 0x19, 0x17, 0.055f),
        Border = ColorF.FromRgba(0x1C, 0x19, 0x17, 0.075f),
        BorderStrong = ColorF.FromRgba(0x1C, 0x19, 0x17, 0.13f),
        Fg = ColorF.FromRgba(0x1C, 0x19, 0x17),
        Muted = ColorF.FromRgba(0x6B, 0x65, 0x5E),
        Faint = ColorF.FromRgba(0x91, 0x8A, 0x82),
        Primary = ColorF.FromRgba(0x21, 0x1E, 0x1C),
        PrimaryHover = ColorF.FromRgba(0x14, 0x12, 0x10),
        PrimaryFg = ColorF.FromRgba(0xFA, 0xF8, 0xF5),
        Secondary = ColorF.FromRgba(0xEC, 0xE8, 0xE2),
        SecondaryHover = ColorF.FromRgba(0xE2, 0xDD, 0xD5),
        InputBg = ColorF.FromRgba(0xFF, 0xFE, 0xFC),
        Success = ColorF.FromRgba(0x05, 0x96, 0x69),
        Destructive = ColorF.FromRgba(0xDC, 0x26, 0x26),
        DestructiveBg = ColorF.FromRgba(0xDC, 0x26, 0x26, 0.11f),
        DestructiveBgHover = ColorF.FromRgba(0xDC, 0x26, 0x26, 0.18f),
        Track = ColorF.FromRgba(0x1C, 0x19, 0x17, 0.09f),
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
