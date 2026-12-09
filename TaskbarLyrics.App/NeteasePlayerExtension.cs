using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TaskbarLyrics.App;

internal static class NeteasePlayerExtension
{
    internal const string DefaultFavoriteShortcut = "Ctrl+Alt+L";
    private const ushort Control = 0x11, Alt = 0x12, Shift = 0x10, LeftWindows = 0x5B, RightWindows = 0x5C;
    private const uint KeyEventFExtendedKey = 0x0001, KeyEventFKeyUp = 0x0002, MapVirtualKeyToScanCode = 0;
    private const int ShowWindowNormal = 5, RestoreWindow = 9;

    internal static ushort[] FavoriteShortcutKeys(MediaHotkeyBinding binding)
    {
        var keys = new List<ushort>(4);
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierControl) != 0) keys.Add(Control);
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierAlt) != 0) keys.Add(Alt);
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierShift) != 0) keys.Add(Shift);
        keys.Add((ushort)binding.VirtualKey);
        return keys.ToArray();
    }

    internal static bool TrySendFavoriteShortcut(MediaHotkeyBinding binding)
    {
        if (IsKeyDown(Control) || IsKeyDown(Alt) || IsKeyDown(Shift) || IsKeyDown(LeftWindows) ||
            IsKeyDown(RightWindows) || IsKeyDown((ushort)binding.VirtualKey)) return false;

        var chord = FavoriteShortcutKeys(binding);
        Input[] keys = [.. chord.Select(key => Key(key)), .. chord.Reverse().Select(key => Key(key, released: true))];
        var size = Marshal.SizeOf<Input>();
        var sent = SendInput((uint)keys.Length, keys, size);
        if (sent == keys.Length) return true;
        if (sent != 0)
        {
            var held = Math.Min((int)sent, keys.Length - (int)sent);
            _ = SendInput((uint)held, keys[^held..], size);
        }
        return false;
    }

    private static bool IsKeyDown(ushort key) => GetAsyncKeyState(key) < 0;

    internal static bool IsExtendedKey(ushort key) => key is 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 or 0x2D or 0x2E;

    private static Input Key(ushort key, bool released = false) => new()
    {
        Type = 1,
        Data = new InputData
        {
            Keyboard = new KeyboardInput
            {
                VirtualKey = key,
                ScanCode = (ushort)MapVirtualKey(key, MapVirtualKeyToScanCode),
                Flags = (IsExtendedKey(key) ? KeyEventFExtendedKey : 0u) | (released ? KeyEventFKeyUp : 0u)
            }
        }
    };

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

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nuint ExtraInfo;
    }
}
