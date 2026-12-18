using TaskbarLyrics.Installer.Core;
using TaskbarLyrics.Installer.UI;
using Xunit;

namespace TaskbarLyrics.Installer.Tests;

public sealed class InstallerViewModelTests
{
    private static InstallerStrings ZhCn => InstallerStrings.Create(InstallerLanguage.ZhCn);

    [Fact]
    public void UpgradeModeHidesOptionsAndLocksInstallDirectory()
    {
        var vm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Upgrade,
            targetVersion: "1.7.6",
            installedVersion: "1.7.5",
            requiredBytes: 84_000_000,
            initialDirectory: @"D:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => 500_000_000_000,
            canWriteDirectory: _ => true);

        Assert.False(vm.CanToggleOptions);
        Assert.False(vm.ToggleOptions());
        Assert.False(vm.OptionsOpen);
        Assert.Equal("1.7.5 → 1.7.6", vm.HeaderSubtitle);
        Assert.Equal(ZhCn.UpdateButton, vm.PrimaryReadyButtonText);

        vm.SetInstallDirectory(@"C:\Other\Path");
        Assert.Equal(@"D:\Program Files\TaskbarLyrics", vm.InstallDirectory);
    }

    [Fact]
    public void FreshInstallAllowsOptionsToggleAndDirectoryEditingValidation()
    {
        var vm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Install,
            targetVersion: "1.7.6",
            installedVersion: null,
            requiredBytes: 84_000_000,
            initialDirectory: @"D:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => 500_000_000_000,
            canWriteDirectory: _ => true);

        Assert.True(vm.CanToggleOptions);
        Assert.True(vm.ToggleOptions());
        Assert.True(vm.OptionsOpen);

        vm.SetInstallDirectory("invalid-path");
        Assert.NotNull(vm.DirectoryError);
        Assert.False(vm.CanStartPrimaryAction);

        vm.SetInstallDirectory(@"E:\Apps", fromFolderDialog: true);
        Assert.Equal(@"E:\Apps\TaskbarLyrics", vm.InstallDirectory);
        Assert.Null(vm.DirectoryError);
        Assert.True(vm.CanStartPrimaryAction);

        var readOnlyVm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Install,
            targetVersion: "1.7.6",
            installedVersion: null,
            requiredBytes: 84_000_000,
            initialDirectory: @"C:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => 500_000_000_000,
            canWriteDirectory: _ => false);
        Assert.Equal(ZhCn.DirectoryNotWritableError, readOnlyVm.DirectoryError);
        Assert.False(readOnlyVm.CanStartPrimaryAction);
    }

    [Fact]
    public void UninstallModeUpdatesPrimaryLabelWhenPurgeToggled()
    {
        var vm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Uninstall,
            targetVersion: "1.7.6",
            installedVersion: "1.7.6",
            requiredBytes: 0,
            initialDirectory: @"D:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => null);

        Assert.Equal(ZhCn.UninstallButton, vm.PrimaryReadyButtonText);
        vm.PurgeUserData = true;
        Assert.Equal(ZhCn.UninstallAndPurgeButton, vm.PrimaryReadyButtonText);
    }

    [Fact]
    public void ProgressAndOutcomeTransitionsHonorCancelBoundaryAndWebView2State()
    {
        var vm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Install,
            targetVersion: "1.7.6",
            installedVersion: null,
            requiredBytes: 84_000_000,
            initialDirectory: @"D:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => 500_000_000_000,
            canWriteDirectory: _ => true);

        vm.BeginProgress();
        Assert.Equal(InstallerPage.Progress, vm.Page);
        Assert.True(vm.CanCloseWindow);
        Assert.Equal(ZhCn.CancelInstallButton, vm.ProgressCancelText);

        vm.ApplyProgress(new InstallProgress(InstallProgressPhase.ApplyingOptions, 75, CanCancel: false));
        Assert.False(vm.CanCloseWindow);
        Assert.Equal(ZhCn.AlmostDoneLabel, vm.ProgressCancelText);

        // Lock busy prompts running conflict when allowed
        vm.ApplyOutcome(new InstallResult(InstallOutcomeCode.LockBusy), allowRunningConflictPrompt: true);
        Assert.Equal(InstallerPage.RunningConflict, vm.Page);

        // Missing WebView2 swaps Done primary button to Download WebView2
        vm.BeginProgress();
        vm.ApplyOutcome(new InstallResult(InstallOutcomeCode.Success, WebView2Installed: false), allowRunningConflictPrompt: false);
        Assert.Equal(InstallerPage.Done, vm.Page);
        Assert.Equal(ZhCn.DownloadWebView2Button, vm.DonePrimaryButtonText);
        Assert.Equal(ZhCn.WebView2MissingHint, vm.DoneDetail);
    }

    [Fact]
    public void AnimationStateStepsSmoothlyAndSnapsWhenReducedMotionEnabled()
    {
        var vm = new InstallerViewModel(
            ZhCn,
            InstallOperationMode.Install,
            targetVersion: "1.7.6",
            installedVersion: null,
            requiredBytes: 84_000_000,
            initialDirectory: @"D:\Program Files\TaskbarLyrics",
            getAvailableDiskBytes: _ => 500_000_000_000,
            canWriteDirectory: _ => true);

        var anim = new AnimationState();
        anim.SnapToViewModel(vm);
        anim.SyncInternalRefs();

        vm.ToggleOptions();
        var active = anim.Step(0.05f, vm, ControlId.None, animationsEnabled: true);
        Assert.True(active);
        Assert.InRange(anim.OptionsRaw, 0.1f, 0.9f);

        // Reduced motion snaps immediately
        active = anim.Step(0.01f, vm, ControlId.None, animationsEnabled: false);
        Assert.False(active);
        Assert.Equal(1f, anim.OptionsRaw);
    }

    [Fact]
    public void D2DRendererCreatesSymmetricGrayscaleTextRenderingParams()
    {
        using var renderer = new D2DRenderer(InstallerLanguage.ZhCn);
        Assert.True(renderer.HasCustomTextRenderingParams);
        Assert.True(renderer.HasGridFitDisabledTextParams);
    }

    [Fact]
    public void EntryPointDeclaresStaThreadForShellDialogs()
    {
        var main = typeof(Program).GetMethod(nameof(Program.Main));
        Assert.NotNull(main);
        Assert.True(Attribute.IsDefined(main!, typeof(STAThreadAttribute)));
    }

    [Fact]
    public void ThemesUseNeutralGrayPaletteAlignedWithSettingsUi()
    {
        static void AssertNeutral(ColorF color)
        {
            Assert.Equal(color.R, color.G);
            Assert.Equal(color.G, color.B);
        }

        foreach (var theme in new[] { InstallerTheme.Dark, InstallerTheme.Light })
        {
            AssertNeutral(theme.WindowBg);
            AssertNeutral(theme.WindowBorder);
            AssertNeutral(theme.SubtleBg);
            AssertNeutral(theme.HoverBg);
            AssertNeutral(theme.Border);
            AssertNeutral(theme.BorderStrong);
            AssertNeutral(theme.Fg);
            AssertNeutral(theme.Muted);
            AssertNeutral(theme.Faint);
            AssertNeutral(theme.Primary);
            AssertNeutral(theme.PrimaryHover);
            AssertNeutral(theme.PrimaryFg);
            AssertNeutral(theme.Secondary);
            AssertNeutral(theme.SecondaryHover);
            AssertNeutral(theme.InputBg);
            AssertNeutral(theme.Track);
        }

        Assert.Equal(0x00111111u, InstallerTheme.Dark.WindowBg.ToColorRef());
        Assert.Equal(0x00181818u, InstallerTheme.Dark.SubtleBg.ToColorRef());
        Assert.Equal(0x00F2F2F2u, InstallerTheme.Dark.Fg.ToColorRef());
        Assert.Equal(0x00E5E5E5u, InstallerTheme.Dark.Primary.ToColorRef());

        Assert.Equal(0x00F5F5F5u, InstallerTheme.Light.WindowBg.ToColorRef());
        Assert.Equal(0x00EFEFEFu, InstallerTheme.Light.SubtleBg.ToColorRef());
        Assert.Equal(0x00171717u, InstallerTheme.Light.Fg.ToColorRef());
        Assert.Equal(0x00202020u, InstallerTheme.Light.Primary.ToColorRef());
        Assert.NotEqual(InstallerTheme.Light.SubtleBg.ToColorRef(), InstallerTheme.Light.Secondary.ToColorRef());
    }
}
