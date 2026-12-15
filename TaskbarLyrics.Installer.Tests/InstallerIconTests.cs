using System.Runtime.InteropServices;
using TaskbarLyrics.Installer.Core;
using TaskbarLyrics.Installer.UI;
using Xunit;
using static TaskbarLyrics.Installer.UI.NativeInterop;

namespace TaskbarLyrics.Installer.Tests;

public sealed partial class InstallerIconTests
{
    [Theory]
    [InlineData("TaskbarLyrics.Installer.exe", true)]
    [InlineData("TaskbarLyrics.Installer.Tests.dll", false)]
    public unsafe void HeaderRendersAcrossDpiAndTargetChanges(string resourceFile, bool hasIcon)
    {
        // The test host has its own icon. Read the real installer resources without launching it.
        const uint loadAsDataFile = 2;
        var module = LoadLibraryExW(Path.Combine(AppContext.BaseDirectory, resourceFile), 0, loadAsDataFile);
        Assert.NotEqual(0, module);
        var initialized = CoInitializeEx(0, COINIT_APARTMENTTHREADED);
        nint hwnd = 0;
        try
        {
            fixed (char* name = "STATIC")
            {
                hwnd = CreateWindowExW(0, name, null, unchecked((uint)WS_POPUP), 0, 0, 400, 294, 0, 0, 0, 0);
            }

            Assert.NotEqual(0, hwnd);
            using var renderer = new D2DRenderer(resourceModule: module);
            var vm = new InstallerViewModel(InstallerStrings.Create(InstallerLanguage.ZhCn),
                InstallOperationMode.Install, "1.7.6", null, 84_000_000, @"D:\TaskbarLyrics",
                getAvailableDiskBytes: _ => 500_000_000);
            var animation = new AnimationState();
            foreach (var dpi in new uint[] { 96, 120, 144, 192, 96 })
            {
                var width = 400 * dpi / 96;
                var height = 294 * dpi / 96;
                renderer.Resize(width, height, dpi);
                renderer.Render(hwnd, width, height, dpi, vm, InstallerTheme.Dark, animation,
                    ControlId.None, ControlId.None, nativeEditVisible: false);
                Assert.NotEmpty(renderer.HitControls);
                Assert.Equal(hasIcon, renderer.AppIconBounds.HasValue);
                if (renderer.AppIconBounds is { } bounds)
                {
                    Assert.Equal(MathF.Round(54f * dpi / 96), bounds.Width * dpi / 96, 3);
                    Assert.Equal(bounds.Width, bounds.Height, 3);
                }

                if (dpi == 192)
                {
                    renderer.DiscardDeviceResources();
                    Assert.Null(renderer.AppIconBounds);
                }
            }
        }
        finally
        {
            if (hwnd != 0)
            {
                _ = DestroyWindow(hwnd);
            }

            if (initialized >= 0)
            {
                CoUninitialize();
            }

            NativeLibrary.Free(module);
        }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LoadLibraryExW(string fileName, nint file, uint flags);
}
