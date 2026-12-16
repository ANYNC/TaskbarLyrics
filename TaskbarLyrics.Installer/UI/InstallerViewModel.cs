using System.Globalization;
using TaskbarLyrics.Installer.Core;

namespace TaskbarLyrics.Installer.UI;

internal enum InstallerPage
{
    Ready,
    RunningConflict,
    Progress,
    Done,
    Error
}

internal sealed class InstallerViewModel
{
    private readonly Func<string, long?> _getAvailableDiskBytes;
    private readonly Func<string, bool> _canWriteDirectory;

    public InstallerViewModel(
        InstallerStrings strings,
        InstallOperationMode mode,
        string targetVersion,
        string? installedVersion,
        long requiredBytes,
        string initialDirectory,
        bool startMenuShortcut = true,
        bool desktopShortcut = true,
        bool autoStart = false,
        bool purgeUserData = false,
        Func<string, long?>? getAvailableDiskBytes = null,
        Func<string, bool>? canWriteDirectory = null)
    {
        Strings = strings;
        Mode = mode;
        TargetVersion = targetVersion;
        InstalledVersion = installedVersion;
        RequiredBytes = requiredBytes;
        _installDirectory = initialDirectory;
        StartMenuShortcut = startMenuShortcut;
        DesktopShortcut = desktopShortcut;
        AutoStart = autoStart;
        PurgeUserData = purgeUserData;
        _getAvailableDiskBytes = getAvailableDiskBytes ?? InstallEnvironment.GetAvailableDiskBytes;
        _canWriteDirectory = canWriteDirectory ?? InstallEnvironment.CanWriteDirectory;

        ValidateDirectory();
    }

    public InstallerStrings Strings { get; }
    public InstallOperationMode Mode { get; }
    public string TargetVersion { get; }
    public string? InstalledVersion { get; }
    public long RequiredBytes { get; }

    public InstallerPage Page { get; private set; } = InstallerPage.Ready;
    public bool OptionsOpen { get; private set; }
    public bool StartMenuShortcut { get; set; }
    public bool DesktopShortcut { get; set; }
    public bool AutoStart { get; set; }
    public bool PurgeUserData { get; set; }

    public int ProgressPercent { get; private set; }
    public InstallProgressPhase ProgressPhase { get; private set; } = InstallProgressPhase.CheckingEnvironment;
    public bool CanCancelProgress { get; private set; } = true;
    public bool WebView2Installed { get; private set; } = true;
    public string? ErrorMessage { get; private set; }
    public string? DirectoryError { get; private set; }
    public long? AvailableDiskBytes { get; private set; }

    private string _installDirectory;
    public string InstallDirectory => _installDirectory;

    public bool IsUninstall => Mode == InstallOperationMode.Uninstall;
    public bool IsUpgradeOrReinstall => Mode is InstallOperationMode.Upgrade or InstallOperationMode.Reinstall;
    public bool CanToggleOptions => Mode == InstallOperationMode.Install && Page == InstallerPage.Ready;
    public bool CanCloseWindow => Page != InstallerPage.Progress || CanCancelProgress;

    public bool CanStartPrimaryAction =>
        Page == InstallerPage.Ready &&
        (Mode != InstallOperationMode.Install || string.IsNullOrEmpty(DirectoryError));

    public string HeaderTitle =>
        IsUninstall && Page is InstallerPage.Ready or InstallerPage.Progress
            ? Strings.UninstallHeading
            : Strings.AppName;

    public string HeaderSubtitle
    {
        get
        {
            if (IsUninstall)
            {
                return TargetVersion;
            }

            if (Page == InstallerPage.Ready)
            {
                if (Mode == InstallOperationMode.Upgrade && !string.IsNullOrEmpty(InstalledVersion))
                {
                    return $"{InstalledVersion} → {TargetVersion}";
                }

                if (Mode == InstallOperationMode.Reinstall)
                {
                    return string.Format(CultureInfo.InvariantCulture, Strings.SubtitleReinstallFormat, TargetVersion);
                }
            }

            return string.Format(CultureInfo.InvariantCulture, Strings.SubtitleInstallFormat, TargetVersion);
        }
    }

    public string PrimaryReadyButtonText => Mode switch
    {
        InstallOperationMode.Upgrade => Strings.UpdateButton,
        InstallOperationMode.Reinstall => Strings.ReinstallButton,
        InstallOperationMode.Uninstall => PurgeUserData ? Strings.UninstallAndPurgeButton : Strings.UninstallButton,
        _ => Strings.InstallButton
    };

    public string SpaceRequiredText =>
        string.Format(CultureInfo.InvariantCulture, Strings.SpaceRequiredFormat, InstallEnvironment.FormatBytes(Math.Max(RequiredBytes, 1024 * 1024)));

    public string AvailableSpaceText =>
        AvailableDiskBytes.HasValue
            ? string.Format(CultureInfo.InvariantCulture, Strings.AvailableSpaceFormat, InstallEnvironment.FormatBytes(AvailableDiskBytes.Value))
            : string.Empty;

    public string ProgressTitle => Mode switch
    {
        InstallOperationMode.Upgrade => Strings.ProgressUpdatingTitle,
        InstallOperationMode.Reinstall => Strings.ProgressReinstallingTitle,
        InstallOperationMode.Uninstall => Strings.ProgressUninstallingTitle,
        _ => Strings.ProgressInstallingTitle
    };

    public string ProgressPhaseText => ProgressPhase switch
    {
        InstallProgressPhase.CheckingEnvironment => Strings.PhaseCheckingEnvironment,
        InstallProgressPhase.CopyingFiles => Strings.PhaseCopyingFiles,
        InstallProgressPhase.UpdatingFiles => Strings.PhaseUpdatingFiles,
        InstallProgressPhase.ApplyingOptions => Strings.PhaseApplyingOptions,
        InstallProgressPhase.RefreshingIntegration => Strings.PhaseRefreshingIntegration,
        InstallProgressPhase.Finishing => IsUpgradeOrReinstall
            ? Strings.PhaseFinishingUpdate
            : Strings.PhaseFinishingInstall,
        InstallProgressPhase.CheckingAppState => Strings.PhaseCheckingAppState,
        InstallProgressPhase.PreparingUninstall => Strings.PhasePreparingUninstall,
        InstallProgressPhase.RemovingFiles => Strings.PhaseRemovingFiles,
        InstallProgressPhase.PurgingUserData => Strings.PhasePurgingUserData,
        InstallProgressPhase.PreservingUserData => Strings.PhasePreservingUserData,
        _ => Strings.PhaseCheckingEnvironment
    };

    public string ProgressCancelText
    {
        get
        {
            if (!CanCancelProgress)
            {
                return Strings.AlmostDoneLabel;
            }

            return Mode switch
            {
                InstallOperationMode.Upgrade or InstallOperationMode.Reinstall => Strings.CancelUpdateButton,
                InstallOperationMode.Uninstall => Strings.CancelUninstallButton,
                _ => Strings.CancelInstallButton
            };
        }
    }

    public string DoneHeading => Mode switch
    {
        InstallOperationMode.Upgrade => string.Format(CultureInfo.InvariantCulture, Strings.DoneUpdateHeadingFormat, TargetVersion),
        InstallOperationMode.Reinstall => string.Format(CultureInfo.InvariantCulture, Strings.DoneReinstallHeadingFormat, TargetVersion),
        InstallOperationMode.Uninstall => Strings.DoneUninstallHeading,
        _ => Strings.DoneInstallHeading
    };

    public string? DoneDetail
    {
        get
        {
            if (IsUninstall)
            {
                return PurgeUserData ? Strings.DoneUninstallPurgedDetail : Strings.DoneUninstallKeptDetail;
            }

            if (!WebView2Installed)
            {
                return Strings.WebView2MissingHint;
            }

            return null;
        }
    }

    public string DonePrimaryButtonText =>
        IsUninstall
            ? Strings.DoneButton
            : WebView2Installed
                ? Strings.LaunchButton
                : Strings.DownloadWebView2Button;

    public bool ToggleOptions()
    {
        if (!CanToggleOptions)
        {
            OptionsOpen = false;
            return false;
        }

        OptionsOpen = !OptionsOpen;
        return OptionsOpen;
    }

    public void CollapseOptions() => OptionsOpen = false;

    public void SetInstallDirectory(string value, bool fromFolderDialog = false)
    {
        if (Mode != InstallOperationMode.Install)
        {
            return;
        }

        _installDirectory = fromFolderDialog
            ? InstallEnvironment.NormalizeSelectedFolder(value)
            : value;
        ValidateDirectory();
    }

    public bool ValidateDirectory()
    {
        if (Mode != InstallOperationMode.Install)
        {
            DirectoryError = null;
            AvailableDiskBytes = _getAvailableDiskBytes(_installDirectory);
            return true;
        }

        var result = InstallEnvironment.ValidateInstallDirectory(
            _installDirectory,
            RequiredBytes,
            _getAvailableDiskBytes,
            _canWriteDirectory);
        AvailableDiskBytes = result.AvailableBytes;
        DirectoryError = result.Code switch
        {
            DirectoryValidationCode.Valid => null,
            DirectoryValidationCode.InsufficientSpace =>
                string.Format(CultureInfo.InvariantCulture, Strings.InsufficientSpaceErrorFormat, InstallEnvironment.FormatBytes(RequiredBytes)),
            DirectoryValidationCode.NotWritable => Strings.DirectoryNotWritableError,
            _ => Strings.InvalidDirectoryError
        };
        return result.Code == DirectoryValidationCode.Valid;
    }

    public void BeginProgress()
    {
        OptionsOpen = false;
        ErrorMessage = null;
        ProgressPercent = 0;
        CanCancelProgress = true;
        ProgressPhase = IsUninstall
            ? InstallProgressPhase.CheckingAppState
            : InstallProgressPhase.CheckingEnvironment;
        Page = InstallerPage.Progress;
    }

    public void ApplyProgress(InstallProgress progress)
    {
        if (Page != InstallerPage.Progress)
        {
            return;
        }

        ProgressPhase = progress.Phase;
        ProgressPercent = Math.Clamp(progress.Percent, 0, 100);
        CanCancelProgress = progress.CanCancel;
    }

    public void ApplyOutcome(InstallResult result, bool allowRunningConflictPrompt)
    {
        switch (result.Code)
        {
            case InstallOutcomeCode.Success:
                ProgressPercent = 100;
                CanCancelProgress = false;
                WebView2Installed = result.WebView2Installed;
                Page = InstallerPage.Done;
                break;

            case InstallOutcomeCode.LockBusy when allowRunningConflictPrompt:
                Page = InstallerPage.RunningConflict;
                break;

            case InstallOutcomeCode.LockBusy:
                ErrorMessage = Strings.LockStillBusyError;
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.Cancelled:
                ErrorMessage = null;
                Page = InstallerPage.Ready;
                break;

            case InstallOutcomeCode.NewerVersionInstalled:
                ErrorMessage = Strings.NewerVersionError;
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.InvalidDirectory:
                ErrorMessage = Strings.InvalidDirectoryError;
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.InsufficientSpace:
                ErrorMessage = string.Format(
                    CultureInfo.InvariantCulture,
                    Strings.InsufficientSpaceErrorFormat,
                    InstallEnvironment.FormatBytes(RequiredBytes));
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.DirectoryNotWritable:
                ErrorMessage = Strings.DirectoryNotWritableError;
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.DirectoryOccupied:
                ErrorMessage = Strings.DirectoryOccupiedError;
                Page = InstallerPage.Error;
                break;

            case InstallOutcomeCode.PayloadCorrupted:
                ErrorMessage = Strings.PayloadCorruptedError;
                Page = InstallerPage.Error;
                break;

            default:
                ErrorMessage = string.IsNullOrWhiteSpace(result.ErrorDetail)
                    ? Strings.OperationFailedHeading
                    : result.ErrorDetail;
                Page = InstallerPage.Error;
                break;
        }
    }

    public void ReturnToReady()
    {
        ErrorMessage = null;
        Page = InstallerPage.Ready;
        ValidateDirectory();
    }
}
