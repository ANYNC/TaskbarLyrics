using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarLyrics.App;

internal sealed class QqMusicPlayerWindow : IOpenPlayerCapability
{
    private const string MainWindowClass = "TXGuiFoundation";
    private const int ExtendedStyle = -20;
    private const int ToolWindow = 0x80, ClientEdge = 0x200;
    private const uint Owner = 4;
    private const int Show = 5, Restore = 9;

    public async Task<bool> OpenAsync(CancellationToken cancellationToken)
    {
        var target = await Task.Run(() => FindMainWindow(cancellationToken), cancellationToken);
        if (target is not { } window || !IsMainWindow(window.Handle, window.ProcessId)) return false;

        cancellationToken.ThrowIfCancellationRequested();
        _ = ShowWindowAsync(window.Handle, IsIconic(window.Handle) ? Restore : Show);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsMainWindow(window.Handle, window.ProcessId)) return false;
            if (!IsIconic(window.Handle) && IsWindowVisible(window.Handle) &&
                (GetForegroundWindow() == window.Handle || SetForegroundWindow(window.Handle))) return true;
            await Task.Delay(50, cancellationToken);
        }

        return false;
    }

    private static PlayerWindow? FindMainWindow(CancellationToken cancellationToken)
    {
        Process[] processes = [];
        try
        {
            processes = Process.GetProcessesByName("QQMusic");
            using var current = Process.GetCurrentProcess();
            var sessionId = current.SessionId;
            var playerIds = processes.Where(process => process.SessionId == sessionId).Select(process => process.Id).ToHashSet();
            if (playerIds.Count == 0) return null;

            PlayerWindow? match = null;
            _ = EnumWindows((handle, _) =>
            {
                if (cancellationToken.IsCancellationRequested) return false;
                if (GetWindowThreadProcessId(handle, out var pid) == 0 || !playerIds.Contains(pid) || !IsMainWindow(handle, pid)) return true;
                if (match is not null)
                {
                    match = null;
                    return false;
                }

                match = new(handle, pid);
                return true;
            }, 0);
            cancellationToken.ThrowIfCancellationRequested();
            return match;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return null;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static bool IsMainWindow(nint window, int processId)
    {
        if (GetWindowThreadProcessId(window, out var ownerPid) == 0 || ownerPid != processId || GetWindow(window, Owner) != 0)
            return false;

        var style = GetWindowLong(window, ExtendedStyle);
        if ((style & (ToolWindow | ClientEdge)) != ClientEdge) return false;

        var className = new char[64];
        var length = GetClassName(window, className, className.Length);
        return className.AsSpan(0, length).SequenceEqual(MainWindowClass);
    }

    private readonly record struct PlayerWindow(nint Handle, int ProcessId);

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool WindowCallback(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowCallback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, [Out] char[] className, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(nint window, int command);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
}
