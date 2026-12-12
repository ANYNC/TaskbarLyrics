using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarLyrics.App;

internal static class KugouPlayerWindow
{
    private const string PlayerCaption = "酷狗音乐";
    private const string CaptionSuffix = " - " + PlayerCaption;
    private static readonly string[] ProcessNames = ["KuGou", "KuGouMusic"];

    internal static Process[] GetProcesses() => ProcessNames.SelectMany(Process.GetProcessesByName).ToArray();

    internal static bool IsInSession(Process process, int sessionId)
    {
        try { return process.SessionId == sessionId; }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return false; }
    }

    internal static nint Find(IReadOnlySet<int> processIds, Func<string, bool> matchesCaption)
    {
        if (processIds.Count == 0) return 0;
        nint found = 0;
        _ = EnumWindows((window, _) =>
        {
            if (GetWindowThreadProcessId(window, out var pid) == 0 || !processIds.Contains(pid) ||
                !matchesCaption(ReadCaption(window, pid))) return true;
            if (found == 0)
            {
                found = window;
                return true;
            }

            found = 0;
            return false;
        }, 0);
        return found;
    }

    internal static string ReadCaption(nint window, int processId)
    {
        // The desktop lyrics and owned popups can also carry the music title.
        if (GetWindowThreadProcessId(window, out var pid) == 0 || pid != processId ||
            (GetWindowLong(window, -20) & 0x80) != 0 || GetWindow(window, 4) != 0) return string.Empty;

        var caption = new char[1024];
        var length = GetWindowText(window, caption, caption.Length);
        return new string(caption, 0, length).Trim();
    }

    internal static bool MatchesTrack(string caption, string title, string artist)
    {
        const string separator = " - ";
        if (title.Length == 0 || !caption.EndsWith(CaptionSuffix, StringComparison.Ordinal)) return false;
        var track = caption[..^CaptionSuffix.Length].Trim();
        if (artist.Length == 0) return string.Equals(track, title, StringComparison.OrdinalIgnoreCase);

        var trackTitleSuffix = separator + title;
        if (!track.EndsWith(trackTitleSuffix, StringComparison.OrdinalIgnoreCase)) return false;
        var windowArtists = SplitArtists(track[..^trackTitleSuffix.Length]);
        var sessionArtists = SplitArtists(artist);
        return windowArtists.Length > 0 && sessionArtists.Length > 0 &&
               (windowArtists.SequenceEqual(sessionArtists, StringComparer.OrdinalIgnoreCase) ||
                (sessionArtists.Length == 1 && string.Equals(windowArtists[0], sessionArtists[0], StringComparison.OrdinalIgnoreCase)));
    }

    private static string[] SplitArtists(string value) =>
        value.Split([',', '、'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    internal static bool TryOpen(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var current = Process.GetCurrentProcess();
        var sessionId = current.SessionId;
        var processes = GetProcesses();
        try
        {
            var processIds = processes.Where(p => IsInSession(p, sessionId)).Select(p => p.Id).ToHashSet();
            var target = Find(processIds, caption => caption == PlayerCaption || caption.EndsWith(CaptionSuffix, StringComparison.Ordinal));
            if (target == 0 || GetWindowThreadProcessId(target, out var pid) == 0 || !processIds.Contains(pid)) return false;

            cancellationToken.ThrowIfCancellationRequested();
            _ = ShowWindowAsync(target, IsIconic(target) ? 9 : 5);
            return SetForegroundWindow(target);
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowCallback(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowCallback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, [Out] char[] caption, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
