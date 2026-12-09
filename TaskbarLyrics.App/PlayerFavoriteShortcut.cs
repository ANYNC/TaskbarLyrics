namespace TaskbarLyrics.App;

internal static class PlayerFavoriteShortcut
{
    internal static bool TryParse(string? value, out MediaHotkeyBinding binding)
    {
        binding = default;
        return value is { Length: > 0 and <= 64 } && value.All(char.IsAscii) &&
            MediaHotkeyBindingParser.TryParse(value.ToUpperInvariant(), out binding);
    }

    internal static string Format(MediaHotkeyBinding binding)
    {
        var parts = new List<string>(4);
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierControl) != 0) parts.Add("Ctrl");
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierAlt) != 0) parts.Add("Alt");
        if ((binding.Modifiers & MediaHotkeyBindingParser.ModifierShift) != 0) parts.Add("Shift");
        parts.Add(FormatVirtualKey(binding.VirtualKey));
        return string.Join('+', parts);
    }

    private static string FormatVirtualKey(int virtualKey) => virtualKey switch
    {
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x2D => "Insert",
        0x2E => "Delete",
        0x20 => "Space",
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)virtualKey).ToString(),
        >= 0x70 and <= 0x87 => $"F{virtualKey - 0x70 + 1}",
        _ => virtualKey.ToString(System.Globalization.CultureInfo.InvariantCulture)
    };
}
