using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace TaskbarLyrics.App;

internal static class AppIconProvider
{
    private const int SmCxSmIcon = 49;
    private const int SmCySmIcon = 50;

    private static string IconPath => Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon", "TaskbarLyrics.ico");

    public static Icon LoadTrayIcon()
    {
        var width = GetSystemMetrics(SmCxSmIcon);
        var height = GetSystemMetrics(SmCySmIcon);
        var smallSize = new System.Drawing.Size(width > 0 ? width : 16, height > 0 ? height : 16);
        return File.Exists(IconPath)
            ? new Icon(IconPath, smallSize)
            : SystemIcons.Application;
    }

    public static void ApplyWindowIcon(Window window)
    {
        if (!File.Exists(IconPath))
        {
            return;
        }

        using var stream = File.OpenRead(IconPath);
        window.Icon = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetSystemMetrics(int index);
}
