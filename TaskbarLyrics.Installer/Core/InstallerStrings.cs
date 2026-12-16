using System.Globalization;

namespace TaskbarLyrics.Installer.Core;

internal enum InstallerLanguage
{
    ZhCn,
    ZhTw,
    En
}

internal sealed class InstallerStrings
{
    public required InstallerLanguage Language { get; init; }
    public required string AppName { get; init; }
    public required string WindowTitle { get; init; }
    public required string UninstallHeading { get; init; }
    public required string SubtitleInstallFormat { get; init; }
    public required string SubtitleReinstallFormat { get; init; }
    public required string InstallButton { get; init; }
    public required string UpdateButton { get; init; }
    public required string ReinstallButton { get; init; }
    public required string UninstallButton { get; init; }
    public required string UninstallAndPurgeButton { get; init; }
    public required string CancelButton { get; init; }
    public required string CloseButton { get; init; }
    public required string DoneButton { get; init; }
    public required string LaunchButton { get; init; }
    public required string DownloadWebView2Button { get; init; }
    public required string RetryButton { get; init; }
    public required string BackButton { get; init; }
    public required string CloseAndContinueButton { get; init; }
    public required string OptionsToggle { get; init; }
    public required string SpaceRequiredFormat { get; init; }
    public required string PreserveConfigLabel { get; init; }
    public required string InstallLocationLabel { get; init; }
    public required string AvailableSpaceFormat { get; init; }
    public required string ChangeFolderButton { get; init; }
    public required string StartMenuShortcutLabel { get; init; }
    public required string DesktopShortcutLabel { get; init; }
    public required string AutoStartLabel { get; init; }
    public required string PurgeDataLabel { get; init; }

    public required string ProgressInstallingTitle { get; init; }
    public required string ProgressUpdatingTitle { get; init; }
    public required string ProgressReinstallingTitle { get; init; }
    public required string ProgressUninstallingTitle { get; init; }
    public required string PhaseCheckingEnvironment { get; init; }
    public required string PhaseCopyingFiles { get; init; }
    public required string PhaseUpdatingFiles { get; init; }
    public required string PhaseApplyingOptions { get; init; }
    public required string PhaseRefreshingIntegration { get; init; }
    public required string PhaseFinishingInstall { get; init; }
    public required string PhaseFinishingUpdate { get; init; }
    public required string PhaseCheckingAppState { get; init; }
    public required string PhasePreparingUninstall { get; init; }
    public required string PhaseRemovingFiles { get; init; }
    public required string PhasePurgingUserData { get; init; }
    public required string PhasePreservingUserData { get; init; }
    public required string CancelInstallButton { get; init; }
    public required string CancelUpdateButton { get; init; }
    public required string CancelUninstallButton { get; init; }
    public required string AlmostDoneLabel { get; init; }

    public required string DoneInstallHeading { get; init; }
    public required string DoneUpdateHeadingFormat { get; init; }
    public required string DoneReinstallHeadingFormat { get; init; }
    public required string DoneUninstallHeading { get; init; }
    public required string DoneUninstallPurgedDetail { get; init; }
    public required string DoneUninstallKeptDetail { get; init; }
    public required string WebView2MissingHint { get; init; }

    public required string RunningConflictHeading { get; init; }
    public required string RunningConflictDetail { get; init; }
    public required string LockStillBusyError { get; init; }
    public required string NewerVersionError { get; init; }
    public required string InvalidDirectoryError { get; init; }
    public required string InsufficientSpaceErrorFormat { get; init; }
    public required string DirectoryNotWritableError { get; init; }
    public required string DirectoryOccupiedError { get; init; }
    public required string InstallerAlreadyRunningError { get; init; }
    public required string PayloadCorruptedError { get; init; }
    public required string CancelledError { get; init; }
    public required string OperationFailedHeading { get; init; }
    public required string FolderDialogTitle { get; init; }

    public static InstallerLanguage DetectLanguage(string? overrideCode = null)
    {
        var tag = string.IsNullOrWhiteSpace(overrideCode)
            ? CultureInfo.CurrentUICulture.Name
            : overrideCode.Trim();

        if (tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            if (tag.Contains("TW", StringComparison.OrdinalIgnoreCase) ||
                tag.Contains("HK", StringComparison.OrdinalIgnoreCase) ||
                tag.Contains("MO", StringComparison.OrdinalIgnoreCase) ||
                tag.Contains("Hant", StringComparison.OrdinalIgnoreCase))
            {
                return InstallerLanguage.ZhTw;
            }

            return InstallerLanguage.ZhCn;
        }

        return InstallerLanguage.En;
    }

    public static InstallerStrings Create(InstallerLanguage language) => language switch
    {
        InstallerLanguage.ZhCn => CreateZhCn(),
        InstallerLanguage.ZhTw => CreateZhTw(),
        _ => CreateEn()
    };

    private static InstallerStrings CreateZhCn() => new()
    {
        Language = InstallerLanguage.ZhCn,
        AppName = "TaskbarLyrics",
        WindowTitle = "TaskbarLyrics 安装程序",
        UninstallHeading = "卸载 TaskbarLyrics",
        SubtitleInstallFormat = "{0} · Windows x64",
        SubtitleReinstallFormat = "已安装 {0} · 重新安装",
        InstallButton = "安装",
        UpdateButton = "更新",
        ReinstallButton = "重新安装",
        UninstallButton = "卸载",
        UninstallAndPurgeButton = "卸载并清除",
        CancelButton = "取消",
        CloseButton = "关闭",
        DoneButton = "完成",
        LaunchButton = "启动",
        DownloadWebView2Button = "下载 WebView2",
        RetryButton = "重试",
        BackButton = "返回",
        CloseAndContinueButton = "关闭并继续",
        OptionsToggle = "安装选项",
        SpaceRequiredFormat = "需要 {0}",
        PreserveConfigLabel = "保留现有配置与数据",
        InstallLocationLabel = "安装位置",
        AvailableSpaceFormat = "可用 {0}",
        ChangeFolderButton = "更改",
        StartMenuShortcutLabel = "开始菜单快捷方式",
        DesktopShortcutLabel = "桌面快捷方式",
        AutoStartLabel = "开机时自动启动",
        PurgeDataLabel = "同时清除配置与缓存",

        ProgressInstallingTitle = "正在安装",
        ProgressUpdatingTitle = "正在更新",
        ProgressReinstallingTitle = "正在重新安装",
        ProgressUninstallingTitle = "正在卸载",
        PhaseCheckingEnvironment = "正在检查安装环境…",
        PhaseCopyingFiles = "正在复制程序文件…",
        PhaseUpdatingFiles = "正在更新程序文件…",
        PhaseApplyingOptions = "正在应用安装选项…",
        PhaseRefreshingIntegration = "正在刷新快捷方式与注册信息…",
        PhaseFinishingInstall = "正在完成安装…",
        PhaseFinishingUpdate = "正在完成更新…",
        PhaseCheckingAppState = "正在检查应用状态…",
        PhasePreparingUninstall = "正在准备卸载…",
        PhaseRemovingFiles = "正在移除程序文件和快捷方式…",
        PhasePurgingUserData = "正在清除个人配置与歌词缓存…",
        PhasePreservingUserData = "正在保留个人配置与歌词缓存…",
        CancelInstallButton = "取消安装",
        CancelUpdateButton = "取消更新",
        CancelUninstallButton = "取消卸载",
        AlmostDoneLabel = "即将完成，请稍候",

        DoneInstallHeading = "安装完成",
        DoneUpdateHeadingFormat = "已更新至 {0}",
        DoneReinstallHeadingFormat = "重新安装完成",
        DoneUninstallHeading = "已卸载",
        DoneUninstallPurgedDetail = "个人配置与缓存已清除",
        DoneUninstallKeptDetail = "个人配置已保留",
        WebView2MissingHint = "运行需要 Microsoft Edge WebView2 Runtime。",

        RunningConflictHeading = "TaskbarLyrics 正在运行",
        RunningConflictDetail = "需要先退出正在运行的 TaskbarLyrics 才能继续操作。",
        LockStillBusyError = "请从托盘退出 TaskbarLyrics，或等待应用内更新完成，然后重试。",
        NewerVersionError = "此目录中已有更新版本的 TaskbarLyrics，请使用更高版本的安装器。",
        InvalidDirectoryError = "请输入有效的完整安装目录。",
        InsufficientSpaceErrorFormat = "目标磁盘可用空间不足，至少需要 {0}。",
        DirectoryNotWritableError = "没有此目录的写入权限，请选择其他位置。",
        DirectoryOccupiedError = "所选目录已包含其他同名文件，请选择空目录或新建子文件夹。",
        InstallerAlreadyRunningError = "已有另一个 TaskbarLyrics 安装程序正在运行。",
        PayloadCorruptedError = "安装包文件损坏或不完整，请重新下载。",
        CancelledError = "操作已取消。",
        OperationFailedHeading = "操作未能完成",
        FolderDialogTitle = "选择安装位置"
    };

    private static InstallerStrings CreateZhTw() => new()
    {
        Language = InstallerLanguage.ZhTw,
        AppName = "TaskbarLyrics",
        WindowTitle = "TaskbarLyrics 安裝程式",
        UninstallHeading = "解除安裝 TaskbarLyrics",
        SubtitleInstallFormat = "{0} · Windows x64",
        SubtitleReinstallFormat = "已安裝 {0} · 重新安裝",
        InstallButton = "安裝",
        UpdateButton = "更新",
        ReinstallButton = "重新安裝",
        UninstallButton = "解除安裝",
        UninstallAndPurgeButton = "解除並清除",
        CancelButton = "取消",
        CloseButton = "關閉",
        DoneButton = "完成",
        LaunchButton = "啟動",
        DownloadWebView2Button = "下載 WebView2",
        RetryButton = "重試",
        BackButton = "返回",
        CloseAndContinueButton = "關閉並繼續",
        OptionsToggle = "安裝選項",
        SpaceRequiredFormat = "需要 {0}",
        PreserveConfigLabel = "保留現有設定與資料",
        InstallLocationLabel = "安裝位置",
        AvailableSpaceFormat = "可用 {0}",
        ChangeFolderButton = "變更",
        StartMenuShortcutLabel = "開始功能表捷徑",
        DesktopShortcutLabel = "桌面捷徑",
        AutoStartLabel = "開機時自動啟動",
        PurgeDataLabel = "同時清除設定與快取",

        ProgressInstallingTitle = "正在安裝",
        ProgressUpdatingTitle = "正在更新",
        ProgressReinstallingTitle = "正在重新安裝",
        ProgressUninstallingTitle = "正在解除安裝",
        PhaseCheckingEnvironment = "正在檢查安裝環境…",
        PhaseCopyingFiles = "正在複製程式檔案…",
        PhaseUpdatingFiles = "正在更新程式檔案…",
        PhaseApplyingOptions = "正在套用安裝選項…",
        PhaseRefreshingIntegration = "正在更新捷徑與登錄資訊…",
        PhaseFinishingInstall = "正在完成安裝…",
        PhaseFinishingUpdate = "正在完成更新…",
        PhaseCheckingAppState = "正在檢查應用程式狀態…",
        PhasePreparingUninstall = "正在準備解除安裝…",
        PhaseRemovingFiles = "正在移除程式檔案與捷徑…",
        PhasePurgingUserData = "正在清除個人設定與歌詞快取…",
        PhasePreservingUserData = "正在保留個人設定與歌詞快取…",
        CancelInstallButton = "取消安裝",
        CancelUpdateButton = "取消更新",
        CancelUninstallButton = "取消解除安裝",
        AlmostDoneLabel = "即將完成，請稍候",

        DoneInstallHeading = "安裝完成",
        DoneUpdateHeadingFormat = "已更新至 {0}",
        DoneReinstallHeadingFormat = "重新安裝完成",
        DoneUninstallHeading = "已解除安裝",
        DoneUninstallPurgedDetail = "個人設定與快取已清除",
        DoneUninstallKeptDetail = "個人設定已保留",
        WebView2MissingHint = "執行需要 Microsoft Edge WebView2 Runtime。",

        RunningConflictHeading = "TaskbarLyrics 正在執行",
        RunningConflictDetail = "需要先結束正在執行的 TaskbarLyrics 才能繼續操作。",
        LockStillBusyError = "請從系統匣結束 TaskbarLyrics，或等待應用程式內更新完成後重試。",
        NewerVersionError = "此資料夾中已有較新版本的 TaskbarLyrics，請使用更新版本的安裝程式。",
        InvalidDirectoryError = "請輸入有效的完整安裝資料夾。",
        InsufficientSpaceErrorFormat = "目標磁碟可用空間不足，至少需要 {0}。",
        DirectoryNotWritableError = "沒有此資料夾的寫入權限，請選擇其他位置。",
        DirectoryOccupiedError = "所選資料夾已包含其他同名檔案，請選擇空資料夾或新建子資料夾。",
        InstallerAlreadyRunningError = "已有另一個 TaskbarLyrics 安裝程式正在執行。",
        PayloadCorruptedError = "安裝套件已損毀或不完整，請重新下載。",
        CancelledError = "操作已取消。",
        OperationFailedHeading = "操作未能完成",
        FolderDialogTitle = "選擇安裝位置"
    };

    private static InstallerStrings CreateEn() => new()
    {
        Language = InstallerLanguage.En,
        AppName = "TaskbarLyrics",
        WindowTitle = "TaskbarLyrics Setup",
        UninstallHeading = "Uninstall TaskbarLyrics",
        SubtitleInstallFormat = "{0} · Windows x64",
        SubtitleReinstallFormat = "Installed {0} · Reinstall",
        InstallButton = "Install",
        UpdateButton = "Update",
        ReinstallButton = "Reinstall",
        UninstallButton = "Uninstall",
        UninstallAndPurgeButton = "Uninstall & Purge",
        CancelButton = "Cancel",
        CloseButton = "Close",
        DoneButton = "Done",
        LaunchButton = "Launch",
        DownloadWebView2Button = "Get WebView2",
        RetryButton = "Retry",
        BackButton = "Back",
        CloseAndContinueButton = "Close & Continue",
        OptionsToggle = "Options",
        SpaceRequiredFormat = "{0} required",
        PreserveConfigLabel = "Keeps settings & data",
        InstallLocationLabel = "Install location",
        AvailableSpaceFormat = "{0} free",
        ChangeFolderButton = "Browse",
        StartMenuShortcutLabel = "Start Menu shortcut",
        DesktopShortcutLabel = "Desktop shortcut",
        AutoStartLabel = "Launch at startup",
        PurgeDataLabel = "Also remove settings & cache",

        ProgressInstallingTitle = "Installing",
        ProgressUpdatingTitle = "Updating",
        ProgressReinstallingTitle = "Reinstalling",
        ProgressUninstallingTitle = "Uninstalling",
        PhaseCheckingEnvironment = "Checking environment…",
        PhaseCopyingFiles = "Copying application files…",
        PhaseUpdatingFiles = "Updating application files…",
        PhaseApplyingOptions = "Applying install options…",
        PhaseRefreshingIntegration = "Updating shortcuts and registration…",
        PhaseFinishingInstall = "Finishing installation…",
        PhaseFinishingUpdate = "Finishing update…",
        PhaseCheckingAppState = "Checking application status…",
        PhasePreparingUninstall = "Preparing uninstall…",
        PhaseRemovingFiles = "Removing application files and shortcuts…",
        PhasePurgingUserData = "Removing user settings and cache…",
        PhasePreservingUserData = "Preserving user settings and cache…",
        CancelInstallButton = "Cancel install",
        CancelUpdateButton = "Cancel update",
        CancelUninstallButton = "Cancel uninstall",
        AlmostDoneLabel = "Almost done, please wait",

        DoneInstallHeading = "Installed",
        DoneUpdateHeadingFormat = "Updated to {0}",
        DoneReinstallHeadingFormat = "Reinstalled",
        DoneUninstallHeading = "Uninstalled",
        DoneUninstallPurgedDetail = "Settings and cache removed",
        DoneUninstallKeptDetail = "Settings preserved",
        WebView2MissingHint = "Microsoft Edge WebView2 Runtime is required to run.",

        RunningConflictHeading = "TaskbarLyrics is running",
        RunningConflictDetail = "TaskbarLyrics needs to close before continuing.",
        LockStillBusyError = "Quit TaskbarLyrics from the tray, or wait for an active update to finish, then retry.",
        NewerVersionError = "A newer version of TaskbarLyrics is already installed in this folder.",
        InvalidDirectoryError = "Enter a valid full installation directory.",
        InsufficientSpaceErrorFormat = "Not enough free disk space. At least {0} is required.",
        DirectoryNotWritableError = "Cannot write to this directory. Choose another location.",
        DirectoryOccupiedError = "This folder already contains unrelated files with conflicting names. Choose another folder.",
        InstallerAlreadyRunningError = "Another TaskbarLyrics Setup instance is already running.",
        PayloadCorruptedError = "The installer package is damaged or incomplete. Please download it again.",
        CancelledError = "Operation cancelled.",
        OperationFailedHeading = "Operation failed",
        FolderDialogTitle = "Choose install location"
    };
}
