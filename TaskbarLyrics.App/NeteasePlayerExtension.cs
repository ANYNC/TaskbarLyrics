using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarLyrics.App;

internal static class NeteasePlayerExtension
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+L";
    private const int ShowWindowNormal = 5, RestoreWindow = 9;

    internal static int GetShowWindowCommand(bool isMinimized) => isMinimized ? RestoreWindow : ShowWindowNormal;

    internal static bool TryOpenWindow(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var processes = Process.GetProcessesByName("cloudmusic");
        try
        {
            using var currentProcess = Process.GetCurrentProcess();
            var session = currentProcess.SessionId;
            var playerIds = new HashSet<int>();
            foreach (var process in processes)
            {
                if (TryGetSessionId(process, out var processSession) && processSession == session)
                    playerIds.Add(process.Id);
            }
            if (playerIds.Count == 0) return false;

            var candidates = new List<IntPtr>();
            var className = new char[128];
            EnumWindows((window, _) =>
            {
                if (GetWindowThreadProcessId(window, out var pid) != 0 && playerIds.Contains(pid) &&
                    GetClassName(window, className, className.Length) is var length && length > 0 &&
                    className.AsSpan(0, length).SequenceEqual("OrpheusBrowserHost"))
                {
                    candidates.Add(window);
                }
                return true;
            }, IntPtr.Zero);

            if (candidates.Count != 1) return false;
            cancellationToken.ThrowIfCancellationRequested();
            var target = candidates[0];
            TaskbarNativeMethods.ShowWindow(target, GetShowWindowCommand(IsIconic(target)));
            return SetForegroundWindow(target);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return false;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static bool TryGetSessionId(Process process, out int sessionId)
    {
        try
        {
            sessionId = process.SessionId;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            sessionId = -1;
            return false;
        }
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowCallback(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, [Out] char[] name, int capacity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);
}
