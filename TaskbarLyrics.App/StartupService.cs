using Microsoft.Win32;

namespace TaskbarLyrics.App;

internal static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "TaskbarLyrics";

    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return MatchesExecutable(key?.GetValue(AppName) as string, Environment.ProcessPath);
    }

    public static void SetEnabled(bool enabled)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        if (!enabled)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is not null && MatchesExecutable(key.GetValue(AppName) as string, exePath))
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }

            return;
        }

        using var runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        runKey?.SetValue(AppName, FormatCommand(exePath));
    }

    internal static bool MatchesExecutable(string? command, string? exePath) =>
        !string.IsNullOrWhiteSpace(exePath) &&
        string.Equals(command, FormatCommand(exePath), StringComparison.OrdinalIgnoreCase);

    private static string FormatCommand(string exePath) => $"\"{exePath}\"";
}
