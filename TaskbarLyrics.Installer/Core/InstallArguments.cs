namespace TaskbarLyrics.Installer.Core;

internal enum InstallerCommand
{
    Run,
    Pack,
    VerifySetup
}

internal sealed class InstallArguments
{
    public InstallerCommand Command { get; init; } = InstallerCommand.Run;
    public bool Silent { get; init; }
    public bool Uninstall { get; init; }
    public bool PurgeUserData { get; init; }
    public bool? CreateStartMenuShortcut { get; init; }
    public bool? CreateDesktopShortcut { get; init; }
    public bool? EnableAutoStart { get; init; }
    public bool NoLaunch { get; init; }
    public string? InstallDirectory { get; init; }
    public string? SourceDirectory { get; init; }
    public int? WaitProcessId { get; init; }
    public string? LanguageOverride { get; init; }
    public string? LogPath { get; init; }

    // Packaging / verification CLI arguments
    public string? PackZipPath { get; init; }
    public string? PackOutputPath { get; init; }
    public string? PackStubPath { get; init; }
    public string? VerifySetupPath { get; init; }
    public string? ExpectedVersion { get; init; }

    public static InstallArguments Parse(string[] args)
    {
        var command = InstallerCommand.Run;
        var silent = false;
        var uninstall = false;
        var purgeData = false;
        bool? startMenu = null;
        bool? desktop = null;
        bool? autoStart = null;
        var noLaunch = false;
        string? installDir = null;
        string? sourceDir = null;
        int? waitPid = null;
        string? language = null;
        string? logPath = null;
        string? packZip = null;
        string? packOutput = null;
        string? packStub = null;
        string? verifySetup = null;
        string? expectedVersion = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            if (arg.Equals("--pack", StringComparison.OrdinalIgnoreCase))
            {
                command = InstallerCommand.Pack;
                continue;
            }

            if (arg.Equals("--verify-setup", StringComparison.OrdinalIgnoreCase))
            {
                command = InstallerCommand.VerifySetup;
                verifySetup = ReadNextValue(args, ref i, "--verify-setup");
                continue;
            }

            if (arg.Equals("--zip", StringComparison.OrdinalIgnoreCase))
            {
                packZip = ReadNextValue(args, ref i, "--zip");
                continue;
            }

            if (arg.Equals("--output", StringComparison.OrdinalIgnoreCase))
            {
                packOutput = ReadNextValue(args, ref i, "--output");
                continue;
            }

            if (arg.Equals("--stub", StringComparison.OrdinalIgnoreCase))
            {
                packStub = ReadNextValue(args, ref i, "--stub");
                continue;
            }

            if (arg.Equals("--version", StringComparison.OrdinalIgnoreCase))
            {
                expectedVersion = ReadNextValue(args, ref i, "--version");
                continue;
            }

            if (arg.Equals("/S", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/VERYSILENT", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("--silent", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
                continue;
            }

            if (arg.Equals("--uninstall", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("/UNINSTALL", StringComparison.OrdinalIgnoreCase))
            {
                uninstall = true;
                continue;
            }

            if (arg.Equals("--purge-data", StringComparison.OrdinalIgnoreCase))
            {
                purgeData = true;
                continue;
            }

            if (arg.Equals("--no-start-menu", StringComparison.OrdinalIgnoreCase))
            {
                startMenu = false;
                continue;
            }

            if (arg.Equals("--start-menu", StringComparison.OrdinalIgnoreCase))
            {
                startMenu = true;
                continue;
            }

            if (arg.Equals("--desktop-shortcut", StringComparison.OrdinalIgnoreCase))
            {
                desktop = true;
                continue;
            }

            if (arg.Equals("--no-desktop-shortcut", StringComparison.OrdinalIgnoreCase))
            {
                desktop = false;
                continue;
            }

            if (arg.Equals("--auto-start", StringComparison.OrdinalIgnoreCase))
            {
                autoStart = true;
                continue;
            }

            if (arg.Equals("--no-auto-start", StringComparison.OrdinalIgnoreCase))
            {
                autoStart = false;
                continue;
            }

            if (arg.Equals("--no-launch", StringComparison.OrdinalIgnoreCase))
            {
                noLaunch = true;
                continue;
            }

            if (arg.Equals("--dir", StringComparison.OrdinalIgnoreCase))
            {
                installDir = TrimQuotes(ReadNextValue(args, ref i, "--dir"));
                continue;
            }

            if (arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
            {
                installDir = TrimQuotes(arg[6..]);
                continue;
            }

            if (arg.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
            {
                installDir = TrimQuotes(arg[5..]);
                continue;
            }

            if (arg.StartsWith("/D=", StringComparison.OrdinalIgnoreCase))
            {
                installDir = TrimQuotes(arg[3..]);
                continue;
            }

            if (arg.Equals("--source-dir", StringComparison.OrdinalIgnoreCase))
            {
                sourceDir = TrimQuotes(ReadNextValue(args, ref i, "--source-dir"));
                continue;
            }

            if (arg.Equals("--wait-pid", StringComparison.OrdinalIgnoreCase))
            {
                var raw = ReadNextValue(args, ref i, "--wait-pid");
                if (int.TryParse(raw, out var pid) && pid > 0)
                {
                    waitPid = pid;
                }

                continue;
            }

            if (arg.Equals("--lang", StringComparison.OrdinalIgnoreCase))
            {
                language = ReadNextValue(args, ref i, "--lang");
                continue;
            }

            if (arg.Equals("--log", StringComparison.OrdinalIgnoreCase))
            {
                logPath = TrimQuotes(ReadNextValue(args, ref i, "--log"));
                continue;
            }
        }

        return new InstallArguments
        {
            Command = command,
            Silent = silent,
            Uninstall = uninstall,
            PurgeUserData = purgeData,
            CreateStartMenuShortcut = startMenu,
            CreateDesktopShortcut = desktop,
            EnableAutoStart = autoStart,
            NoLaunch = noLaunch,
            InstallDirectory = string.IsNullOrWhiteSpace(installDir) ? null : installDir,
            SourceDirectory = string.IsNullOrWhiteSpace(sourceDir) ? null : sourceDir,
            WaitProcessId = waitPid,
            LanguageOverride = string.IsNullOrWhiteSpace(language) ? null : language,
            LogPath = string.IsNullOrWhiteSpace(logPath) ? null : logPath,
            PackZipPath = packZip,
            PackOutputPath = packOutput,
            PackStubPath = packStub,
            VerifySetupPath = verifySetup,
            ExpectedVersion = expectedVersion
        };
    }

    private static string ReadNextValue(string[] args, ref int index, string optionName)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value for option {optionName}.");
        }

        index++;
        return args[index];
    }

    private static string TrimQuotes(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Trim();
        }

        return trimmed;
    }
}
