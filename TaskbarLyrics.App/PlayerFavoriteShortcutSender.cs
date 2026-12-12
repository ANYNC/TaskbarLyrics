using System.Runtime.InteropServices;

namespace TaskbarLyrics.App;

internal static class PlayerFavoriteShortcutSender
{
    private const ushort Control = 0x11, Alt = 0x12, Shift = 0x10, LeftWindows = 0x5B, RightWindows = 0x5C;
    private const uint KeyEventFExtendedKey = 0x0001, KeyEventFKeyUp = 0x0002, MapVirtualKeyToScanCode = 0;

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
