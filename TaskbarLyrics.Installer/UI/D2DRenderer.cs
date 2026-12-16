using TaskbarLyrics.Installer.Core;
using static TaskbarLyrics.Installer.UI.NativeInterop;

namespace TaskbarLyrics.Installer.UI;

internal enum ControlId
{
    None,
    CaptionMinimize,
    CaptionClose,
    PrimaryAction,
    SecondaryAction,
    ToggleOptions,
    DirectoryInput,
    BrowseFolder,
    SwitchStartMenu,
    SwitchDesktop,
    SwitchAutoStart,
    SwitchPurge,
    CancelProgress
}

internal readonly record struct HitControl(ControlId Id, D2D1_RECT_F Bounds, bool Enabled = true);

internal sealed class AnimationState
{
    private readonly Dictionary<ControlId, float> _hover = [];

    public float OptionsRaw { get; set; }
    public float SwitchStartMenu { get; set; } = 1f;
    public float SwitchDesktop { get; set; } = 1f;
    public float SwitchAutoStart { get; set; }
    public float SwitchPurge { get; set; }
    public float DisplayedProgress { get; set; }
    public float PanelFade { get; set; } = 1f;

    public float OptionsEased => EaseOutCubic(OptionsRaw);

    public float GetHover(ControlId id) => _hover.TryGetValue(id, out var v) ? v : 0f;

    public void TriggerPageTransition(bool animationsEnabled)
    {
        PanelFade = animationsEnabled ? 0f : 1f;
    }

    public void SnapToViewModel(InstallerViewModel vm)
    {
        OptionsRaw = vm.OptionsOpen ? 1f : 0f;
        SwitchStartMenu = vm.StartMenuShortcut ? 1f : 0f;
        SwitchDesktop = vm.DesktopShortcut ? 1f : 0f;
        SwitchAutoStart = vm.AutoStart ? 1f : 0f;
        SwitchPurge = vm.PurgeUserData ? 1f : 0f;
        DisplayedProgress = vm.ProgressPercent / 100f;
        PanelFade = 1f;
    }

    public bool Step(float dtSeconds, InstallerViewModel vm, ControlId hoveredControl, bool animationsEnabled)
    {
        var active = false;

        active |= AdvanceLinear(ref _optionsRef, vm.OptionsOpen ? 1f : 0f, dtSeconds, 0.21f, animationsEnabled);
        OptionsRaw = _optionsRef;

        active |= AdvanceLinear(ref _swStartMenuRef, vm.StartMenuShortcut ? 1f : 0f, dtSeconds, 0.16f, animationsEnabled);
        SwitchStartMenu = _swStartMenuRef;

        active |= AdvanceLinear(ref _swDesktopRef, vm.DesktopShortcut ? 1f : 0f, dtSeconds, 0.16f, animationsEnabled);
        SwitchDesktop = _swDesktopRef;

        active |= AdvanceLinear(ref _swAutoStartRef, vm.AutoStart ? 1f : 0f, dtSeconds, 0.16f, animationsEnabled);
        SwitchAutoStart = _swAutoStartRef;

        active |= AdvanceLinear(ref _swPurgeRef, vm.PurgeUserData ? 1f : 0f, dtSeconds, 0.16f, animationsEnabled);
        SwitchPurge = _swPurgeRef;

        var targetProgress = vm.Page == InstallerPage.Progress ? vm.ProgressPercent / 100f : 0f;
        if (!animationsEnabled || vm.Page != InstallerPage.Progress)
        {
            DisplayedProgress = targetProgress;
        }
        else if (MathF.Abs(DisplayedProgress - targetProgress) > 0.001f)
        {
            var step = MathF.Max(dtSeconds / 0.16f, 0.01f);
            if (DisplayedProgress < targetProgress)
            {
                DisplayedProgress = MathF.Min(targetProgress, DisplayedProgress + MathF.Max((targetProgress - DisplayedProgress) * MathF.Min(1f, dtSeconds * 12f), step * 0.18f));
            }
            else
            {
                DisplayedProgress = targetProgress;
            }

            if (MathF.Abs(DisplayedProgress - targetProgress) > 0.001f)
            {
                active = true;
            }
            else
            {
                DisplayedProgress = targetProgress;
            }
        }

        if (PanelFade < 1f)
        {
            PanelFade = animationsEnabled ? MathF.Min(1f, PanelFade + dtSeconds / 0.17f) : 1f;
            if (PanelFade < 1f)
            {
                active = true;
            }
        }

        // Step hover states smoothly
        if (hoveredControl != ControlId.None && !_hover.ContainsKey(hoveredControl))
        {
            _hover[hoveredControl] = 0f;
        }

        List<ControlId>? keys = null;
        foreach (var k in _hover.Keys)
        {
            keys ??= [];
            keys.Add(k);
        }

        if (keys is not null)
        {
            foreach (var id in keys)
            {
                var current = _hover[id];
                var target = id == hoveredControl ? 1f : 0f;
                if (AdvanceLinear(ref current, target, dtSeconds, 0.14f, animationsEnabled))
                {
                    active = true;
                }

                if (current <= 0.001f && target == 0f)
                {
                    _hover.Remove(id);
                }
                else
                {
                    _hover[id] = current;
                }
            }
        }

        return active;
    }

    private float _optionsRef;
    private float _swStartMenuRef = 1f;
    private float _swDesktopRef = 1f;
    private float _swAutoStartRef;
    private float _swPurgeRef;

    public void SyncInternalRefs()
    {
        _optionsRef = OptionsRaw;
        _swStartMenuRef = SwitchStartMenu;
        _swDesktopRef = SwitchDesktop;
        _swAutoStartRef = SwitchAutoStart;
        _swPurgeRef = SwitchPurge;
    }

    private static bool AdvanceLinear(ref float current, float target, float dt, float duration, bool enabled)
    {
        if (!enabled)
        {
            current = target;
            return false;
        }

        if (MathF.Abs(current - target) <= 0.001f)
        {
            current = target;
            return false;
        }

        var delta = dt / duration;
        current = current < target
            ? MathF.Min(target, current + delta)
            : MathF.Max(target, current - delta);
        return MathF.Abs(current - target) > 0.001f;
    }

    public static float EaseOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var inv = 1f - t;
        return 1f - inv * inv * inv;
    }
}

internal sealed unsafe class D2DRenderer : IDisposable
{
    public const float WindowWidthDip = 400f;
    private const float PadX = 24f;
    private const float ContentWidth = WindowWidthDip - PadX * 2f;

    private void* _d2dFactory;
    private void* _dwriteFactory;
    private void* _textRenderingParams;
    private void* _renderTarget;
    private void* _brush;
    private void* _roundStrokeStyle;
    private readonly nint _resourceModule;
    private void* _appIcon;
    private float _iconDpi;
    private D2D1_RECT_F _iconBounds;

    private void* _fmtTitle;
    private void* _fmtSubtitle;
    private void* _fmtButton;
    private void* _fmtBody;
    private void* _fmtBodyMedium;
    private void* _fmtBodyRight;
    private void* _fmtSmall;
    private void* _fmtSmallRight;
    private void* _fmtSmallMono;
    private void* _fmtSmallMonoRight;
    private void* _fmtSmallCenter;
    private void* _fmtWrap;
    private void* _fmtDoneHeading;

    private readonly List<HitControl> _hitControls = [];
    public IReadOnlyList<HitControl> HitControls => _hitControls;
    public D2D1_RECT_F DirectoryInputBounds { get; private set; }
    internal D2D1_RECT_F? AppIconBounds => _appIcon is null ? null : _iconBounds;

    public D2DRenderer(InstallerLanguage language = InstallerLanguage.ZhCn, nint resourceModule = 0)
    {
        _resourceModule = resourceModule != 0 ? resourceModule : GetModuleHandleW(null);
        var d2dIid = IidD2D1Factory;
        var hr = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, &d2dIid, null, out _d2dFactory);
        if (hr < 0 || _d2dFactory is null)
        {
            throw new InvalidOperationException($"Failed to initialize Direct2D factory (0x{hr:X8}).");
        }

        var dwIid = IidDWriteFactory;
        hr = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, &dwIid, out _dwriteFactory);
        if (hr < 0 || _dwriteFactory is null)
        {
            throw new InvalidOperationException($"Failed to initialize DirectWrite factory (0x{hr:X8}).");
        }

        CreateTextRenderingParams();
        CreateStrokeStyles();
        CreateTextFormats(language);
    }

    public static float ComputeLogicalHeight(InstallerViewModel vm, AnimationState anim)
    {
        return vm.Page switch
        {
            InstallerPage.Ready when vm.IsUninstall => 302f,
            InstallerPage.Ready => 294f + ComputeOptionsPanelHeight(vm) * anim.OptionsEased,
            InstallerPage.Progress => 324f,
            InstallerPage.RunningConflict => 324f,
            InstallerPage.Done => string.IsNullOrEmpty(vm.DoneDetail) ? 268f : 294f,
            InstallerPage.Error => 330f,
            _ => 294f
        };
    }

    private static float ComputeOptionsPanelHeight(InstallerViewModel vm) =>
        string.IsNullOrEmpty(vm.DirectoryError) ? 188f : 208f;

    public void EnsureRenderTarget(nint hwnd, uint pixelWidth, uint pixelHeight, float dpi)
    {
        if (_renderTarget is not null)
        {
            return;
        }

        var rtProps = new D2D1_RENDER_TARGET_PROPERTIES
        {
            Type = 0,
            PixelFormat = new D2D1_PIXEL_FORMAT { Format = 0, AlphaMode = 0 },
            DpiX = dpi,
            DpiY = dpi,
            Usage = 0,
            MinLevel = 0
        };
        var hwndProps = new D2D1_HWND_RENDER_TARGET_PROPERTIES
        {
            Hwnd = hwnd,
            PixelSize = new D2D1_SIZE_U { Width = Math.Max(1u, pixelWidth), Height = Math.Max(1u, pixelHeight) },
            PresentOptions = D2D1_PRESENT_OPTIONS_NONE
        };

        var factoryVtbl = *(nint**)_d2dFactory;
        // ID2D1Factory::CreateHwndRenderTarget (slot 14)
        void* rt = null;
        var hr = ((delegate* unmanaged[Stdcall]<void*, D2D1_RENDER_TARGET_PROPERTIES*, D2D1_HWND_RENDER_TARGET_PROPERTIES*, void**, int>)factoryVtbl[14])(
            _d2dFactory, &rtProps, &hwndProps, &rt);
        if (hr < 0 || rt is null)
        {
            return;
        }

        _renderTarget = rt;

        var rtVtbl = *(nint**)_renderTarget;
        // SetAntialiasMode (slot 32)
        ((delegate* unmanaged[Stdcall]<void*, uint, void>)rtVtbl[32])(_renderTarget, D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        // SetTextAntialiasMode (slot 34) - Symmetric grayscale AA avoids RGB ClearType fringing on dark surfaces
        ((delegate* unmanaged[Stdcall]<void*, uint, void>)rtVtbl[34])(_renderTarget, D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        if (_textRenderingParams is not null)
        {
            // SetTextRenderingParams (slot 36)
            ((delegate* unmanaged[Stdcall]<void*, void*, void>)rtVtbl[36])(_renderTarget, _textRenderingParams);
        }

        var white = new ColorF(1f, 1f, 1f, 1f);
        // CreateSolidColorBrush (slot 8)
        void* brush = null;
        _ = ((delegate* unmanaged[Stdcall]<void*, ColorF*, void*, void**, int>)rtVtbl[8])(
            _renderTarget, &white, null, &brush);
        _brush = brush;
        EnsureAppIcon(dpi);
    }

    public void Resize(uint pixelWidth, uint pixelHeight, float dpi)
    {
        if (_renderTarget is null)
        {
            return;
        }

        var rtVtbl = *(nint**)_renderTarget;
        // SetDpi (slot 51)
        ((delegate* unmanaged[Stdcall]<void*, float, float, void>)rtVtbl[51])(_renderTarget, dpi, dpi);
        // Resize (slot 58 on ID2D1HwndRenderTarget)
        var size = new D2D1_SIZE_U { Width = Math.Max(1u, pixelWidth), Height = Math.Max(1u, pixelHeight) };
        _ = ((delegate* unmanaged[Stdcall]<void*, D2D1_SIZE_U*, int>)rtVtbl[58])(_renderTarget, &size);
        EnsureAppIcon(dpi);
    }

    public void DiscardDeviceResources()
    {
        ComRelease(ref _appIcon);
        _iconDpi = 0;
        ComRelease(ref _brush);
        ComRelease(ref _renderTarget);
    }

    public void Render(
        nint hwnd,
        uint pixelWidth,
        uint pixelHeight,
        float dpi,
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressedControl,
        ControlId focusedControl,
        bool nativeEditVisible)
    {
        EnsureRenderTarget(hwnd, pixelWidth, pixelHeight, dpi);
        if (_renderTarget is null || _brush is null)
        {
            return;
        }

        _hitControls.Clear();
        DirectoryInputBounds = default;

        var rtVtbl = *(nint**)_renderTarget;
        // BeginDraw (slot 48)
        ((delegate* unmanaged[Stdcall]<void*, void>)rtVtbl[48])(_renderTarget);

        var identity = D2D1_MATRIX_3X2_F.Identity;
        SetTransform(identity);

        var bg = theme.WindowBg;
        // Clear (slot 47)
        ((delegate* unmanaged[Stdcall]<void*, ColorF*, void>)rtVtbl[47])(_renderTarget, &bg);

        DrawCaptionButtons(vm, theme, anim);
        DrawIdentityHeader(vm, theme);

        var alpha = anim.PanelFade;
        switch (vm.Page)
        {
            case InstallerPage.Ready when vm.IsUninstall:
                DrawUninstallReady(vm, theme, anim, pressedControl, focusedControl, alpha);
                break;

            case InstallerPage.Ready:
                DrawInstallOrUpgradeReady(vm, theme, anim, pressedControl, focusedControl, nativeEditVisible, alpha);
                break;

            case InstallerPage.Progress:
                DrawProgressPage(vm, theme, anim, focusedControl, alpha);
                break;

            case InstallerPage.RunningConflict:
                DrawRunningConflictPage(vm, theme, anim, pressedControl, focusedControl, alpha);
                break;

            case InstallerPage.Done:
                DrawDonePage(vm, theme, anim, pressedControl, focusedControl, alpha);
                break;

            case InstallerPage.Error:
                DrawErrorPage(vm, theme, anim, pressedControl, focusedControl, alpha);
                break;
        }

        // EndDraw (slot 49)
        ulong tag1 = 0, tag2 = 0;
        var hr = ((delegate* unmanaged[Stdcall]<void*, ulong*, ulong*, int>)rtVtbl[49])(_renderTarget, &tag1, &tag2);
        if (hr == D2DERR_RECREATE_TARGET)
        {
            DiscardDeviceResources();
        }
    }

    private void DrawCaptionButtons(InstallerViewModel vm, InstallerTheme theme, AnimationState anim)
    {
        var minRect = new D2D1_RECT_F(WindowWidthDip - 66f, 6f, WindowWidthDip - 38f, 34f);
        var closeRect = new D2D1_RECT_F(WindowWidthDip - 36f, 6f, WindowWidthDip - 8f, 34f);

        _hitControls.Add(new HitControl(ControlId.CaptionMinimize, minRect, Enabled: true));
        _hitControls.Add(new HitControl(ControlId.CaptionClose, closeRect, Enabled: vm.CanCloseWindow));

        var minHover = anim.GetHover(ControlId.CaptionMinimize);
        if (minHover > 0.001f)
        {
            FillRoundedRect(minRect, 6f, theme.HoverBg.WithAlpha(minHover));
        }

        var minFg = ColorF.Lerp(theme.Muted, theme.Fg, minHover);
        DrawLine(new D2D1_POINT_2F(minRect.Left + 10.5f, minRect.Top + 14f),
                 new D2D1_POINT_2F(minRect.Left + 17.5f, minRect.Top + 14f), minFg, 1.15f);

        var closeHover = vm.CanCloseWindow ? anim.GetHover(ControlId.CaptionClose) : 0f;
        if (closeHover > 0.001f)
        {
            FillRoundedRect(closeRect, 6f, theme.CloseHoverBg.WithAlpha(closeHover));
        }

        var closeFg = vm.CanCloseWindow
            ? ColorF.Lerp(theme.Muted, theme.CloseHoverFg, closeHover)
            : theme.Muted.WithAlpha(0.35f);
        var cx = closeRect.Left + 14f;
        var cy = closeRect.Top + 14f;
        DrawLine(new D2D1_POINT_2F(cx - 3.5f, cy - 3.5f), new D2D1_POINT_2F(cx + 3.5f, cy + 3.5f), closeFg, 1.15f);
        DrawLine(new D2D1_POINT_2F(cx + 3.5f, cy - 3.5f), new D2D1_POINT_2F(cx - 3.5f, cy + 3.5f), closeFg, 1.15f);
    }

    private void DrawIdentityHeader(InstallerViewModel vm, InstallerTheme theme)
    {
        DrawAppIcon(theme);

        DrawText(vm.HeaderTitle, _fmtTitle, new D2D1_RECT_F(PadX, 122f, WindowWidthDip - PadX, 148f), theme.Fg);
        if (vm.Page == InstallerPage.Done)
        {
            var statusColor = vm.IsUninstall ? theme.Muted : theme.Success;
            DrawText("✓ " + vm.DoneHeading, _fmtSmallCenter, new D2D1_RECT_F(PadX, 150f, WindowWidthDip - PadX, 172f), statusColor);
            return;
        }

        var subtitleFmt = vm.Mode == InstallOperationMode.Reinstall ? _fmtSmallCenter : _fmtSubtitle;
        DrawText(vm.HeaderSubtitle, subtitleFmt, new D2D1_RECT_F(PadX, 150f, WindowWidthDip - PadX, 172f), theme.Muted);
    }

    private void DrawInstallOrUpgradeReady(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressed,
        ControlId focused,
        bool nativeEditVisible,
        float alpha)
    {
        var primaryRect = new D2D1_RECT_F(PadX, 204f, WindowWidthDip - PadX, 240f);
        _hitControls.Add(new HitControl(ControlId.PrimaryAction, primaryRect, vm.CanStartPrimaryAction));
        DrawButton(
            primaryRect,
            vm.PrimaryReadyButtonText,
            ButtonVariant.Primary,
            theme,
            anim.GetHover(ControlId.PrimaryAction),
            pressed == ControlId.PrimaryAction,
            focused == ControlId.PrimaryAction,
            vm.CanStartPrimaryAction,
            alpha);

        var footerTop = 252f;
        var footerBottom = 274f;

        if (vm.IsUpgradeOrReinstall)
        {
            DrawText(vm.Strings.PreserveConfigLabel, _fmtSmall, new D2D1_RECT_F(PadX, footerTop, 200f, footerBottom), theme.Faint.WithAlpha(alpha));
            var shortDir = InstallEnvironment.ShortenPath(vm.InstallDirectory, 28);
            DrawText(shortDir, _fmtSmallMonoRight, new D2D1_RECT_F(190f, footerTop, WindowWidthDip - PadX, footerBottom), theme.Faint.WithAlpha(alpha));
            return;
        }

        // Fresh install footer
        DrawText(vm.SpaceRequiredText, _fmtSmall, new D2D1_RECT_F(PadX, footerTop, 276f, footerBottom), theme.Faint.WithAlpha(alpha));

        var toggleRect = new D2D1_RECT_F(294f, footerTop - 2f, WindowWidthDip - PadX, footerBottom + 2f);
        _hitControls.Add(new HitControl(ControlId.ToggleOptions, toggleRect, Enabled: true));
        var toggleHover = anim.GetHover(ControlId.ToggleOptions);
        var toggleColor = ColorF.Lerp(theme.Muted, theme.Fg, toggleHover).WithAlpha(alpha);
        DrawText(vm.Strings.OptionsToggle, _fmtBodyRight, new D2D1_RECT_F(toggleRect.Left, toggleRect.Top, toggleRect.Right - 16f, toggleRect.Bottom), toggleColor);

        // Rotating chevron
        var chevX = toggleRect.Right - 6.5f;
        var chevY = (toggleRect.Top + toggleRect.Bottom) * 0.5f;
        DrawChevron(chevX, chevY, anim.OptionsEased * 180f, toggleColor);

        if (focused == ControlId.ToggleOptions)
        {
            DrawFocusRing(new D2D1_RECT_F(toggleRect.Left + 2f, toggleRect.Top + 1f, toggleRect.Right + 2f, toggleRect.Bottom - 1f), 5f, theme.Fg.WithAlpha(0.45f * alpha));
        }

        // Animated expandable options section
        var t = anim.OptionsEased;
        if (t <= 0.002f)
        {
            return;
        }

        var fullHeight = ComputeOptionsPanelHeight(vm);
        var visibleHeight = fullHeight * t;
        var panelTop = 294f;
        var clipRect = new D2D1_RECT_F(0f, panelTop, WindowWidthDip, panelTop + visibleHeight);

        PushClip(clipRect);
        var optAlpha = Math.Clamp(anim.OptionsRaw * 1.15f, 0f, 1f) * alpha;
        FillRect(new D2D1_RECT_F(0f, panelTop, WindowWidthDip, panelTop + fullHeight), theme.SubtleBg.WithAlpha(optAlpha));
        DrawLine(new D2D1_POINT_2F(0f, panelTop + 0.5f), new D2D1_POINT_2F(WindowWidthDip, panelTop + 0.5f), theme.Border.WithAlpha(optAlpha), 1f);

        var y = panelTop + 12f;
        DrawText(vm.Strings.InstallLocationLabel, _fmtSmall, new D2D1_RECT_F(PadX, y, 220f, y + 20f), theme.Muted.WithAlpha(optAlpha));
        if (!string.IsNullOrEmpty(vm.AvailableSpaceText))
        {
            DrawText(vm.AvailableSpaceText, _fmtSmallRight, new D2D1_RECT_F(220f, y, WindowWidthDip - PadX, y + 20f), theme.Faint.WithAlpha(optAlpha));
        }

        y += 24f;
        const float browseWidth = 76f;
        const float gap = 8f;
        var inputRect = new D2D1_RECT_F(PadX, y, WindowWidthDip - PadX - browseWidth - gap, y + 32f);
        var browseRect = new D2D1_RECT_F(inputRect.Right + gap, y, WindowWidthDip - PadX, y + 32f);
        DirectoryInputBounds = inputRect;

        var inputBorder = !string.IsNullOrEmpty(vm.DirectoryError)
            ? theme.Destructive
            : focused == ControlId.DirectoryInput
                ? theme.Fg.WithAlpha(0.55f)
                : theme.BorderStrong;
        FillRoundedRect(inputRect, 6f, theme.InputBg.WithAlpha(optAlpha));
        DrawHairlineRoundedRect(inputRect, 6f, inputBorder.WithAlpha(optAlpha));

        if (!nativeEditVisible)
        {
            DrawText(vm.InstallDirectory, _fmtSmallMono, new D2D1_RECT_F(inputRect.Left + 9f, inputRect.Top, inputRect.Right - 9f, inputRect.Bottom), theme.Fg.WithAlpha(optAlpha));
        }

        if (t > 0.9f)
        {
            _hitControls.Add(new HitControl(ControlId.DirectoryInput, inputRect, Enabled: true));
            _hitControls.Add(new HitControl(ControlId.BrowseFolder, browseRect, Enabled: true));
        }

        DrawButton(
            browseRect,
            vm.Strings.ChangeFolderButton,
            ButtonVariant.Secondary,
            theme,
            anim.GetHover(ControlId.BrowseFolder),
            pressed == ControlId.BrowseFolder,
            focused == ControlId.BrowseFolder,
            enabled: true,
            optAlpha,
            cornerRadius: 6f,
            withFolderIcon: true);

        y += 36f;
        if (!string.IsNullOrEmpty(vm.DirectoryError))
        {
            DrawText(vm.DirectoryError, _fmtSmall, new D2D1_RECT_F(PadX, y, WindowWidthDip - PadX, y + 16f), theme.Destructive.WithAlpha(optAlpha));
            y += 20f;
        }

        // Extra spacing above switches, no horizontal divider line
        y += 10f;
        DrawSwitchRow(ControlId.SwitchStartMenu, vm.Strings.StartMenuShortcutLabel, y, anim.SwitchStartMenu, theme, anim, focused, optAlpha, t > 0.9f);
        y += 30f;
        DrawSwitchRow(ControlId.SwitchDesktop, vm.Strings.DesktopShortcutLabel, y, anim.SwitchDesktop, theme, anim, focused, optAlpha, t > 0.9f);
        y += 30f;
        DrawSwitchRow(ControlId.SwitchAutoStart, vm.Strings.AutoStartLabel, y, anim.SwitchAutoStart, theme, anim, focused, optAlpha, t > 0.9f);

        PopClip();
    }

    private void DrawUninstallReady(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressed,
        ControlId focused,
        float alpha)
    {
        const float gap = 10f;
        var half = (ContentWidth - gap) * 0.5f;
        var leftRect = new D2D1_RECT_F(PadX, 204f, PadX + half, 240f);
        var rightRect = new D2D1_RECT_F(leftRect.Right + gap, 204f, WindowWidthDip - PadX, 240f);

        _hitControls.Add(new HitControl(ControlId.PrimaryAction, leftRect, Enabled: true));
        _hitControls.Add(new HitControl(ControlId.SecondaryAction, rightRect, Enabled: true));

        DrawButton(
            leftRect,
            vm.PrimaryReadyButtonText,
            ButtonVariant.Destructive,
            theme,
            anim.GetHover(ControlId.PrimaryAction),
            pressed == ControlId.PrimaryAction,
            focused == ControlId.PrimaryAction,
            enabled: true,
            alpha);

        DrawButton(
            rightRect,
            vm.Strings.CancelButton,
            ButtonVariant.Secondary,
            theme,
            anim.GetHover(ControlId.SecondaryAction),
            pressed == ControlId.SecondaryAction,
            focused == ControlId.SecondaryAction,
            enabled: true,
            alpha);

        DrawSwitchRow(
            ControlId.SwitchPurge,
            vm.Strings.PurgeDataLabel,
            258f,
            anim.SwitchPurge,
            theme,
            anim,
            focused,
            alpha,
            interactive: true,
            mutedLabel: true);
    }

    private void DrawProgressPage(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId focused,
        float alpha)
    {
        var displayedPercent = Math.Clamp((int)MathF.Round(anim.DisplayedProgress * 100f), 0, 100);
        DrawText(vm.ProgressTitle, _fmtBodyMedium, new D2D1_RECT_F(PadX, 202f, WindowWidthDip - PadX - 48f, 222f), theme.Fg.WithAlpha(alpha));
        DrawText($"{displayedPercent}%", _fmtSmallMonoRight, new D2D1_RECT_F(WindowWidthDip - PadX - 54f, 203f, WindowWidthDip - PadX, 222f), theme.Muted.WithAlpha(alpha));

        var trackRect = new D2D1_RECT_F(PadX, 232f, WindowWidthDip - PadX, 236f);
        FillRoundedRect(trackRect, 2f, theme.Track.WithAlpha(alpha));

        var fillWidth = ContentWidth * Math.Clamp(anim.DisplayedProgress, 0f, 1f);
        if (fillWidth > 0.5f)
        {
            var fillRect = new D2D1_RECT_F(trackRect.Left, trackRect.Top, trackRect.Left + MathF.Max(4f, fillWidth), trackRect.Bottom);
            var fillColor = vm.IsUninstall ? theme.Destructive : theme.Primary;
            FillRoundedRect(fillRect, 2f, fillColor.WithAlpha(alpha));
        }

        DrawText(vm.ProgressPhaseText, _fmtSmall, new D2D1_RECT_F(PadX, 246f, WindowWidthDip - PadX, 266f), theme.Muted.WithAlpha(alpha));

        const float cancelWidth = 148f;
        var cancelRect = new D2D1_RECT_F((WindowWidthDip - cancelWidth) * 0.5f, 276f, (WindowWidthDip + cancelWidth) * 0.5f, 304f);
        _hitControls.Add(new HitControl(ControlId.CancelProgress, cancelRect, vm.CanCancelProgress));
        DrawButton(
            cancelRect,
            vm.ProgressCancelText,
            ButtonVariant.Ghost,
            theme,
            vm.CanCancelProgress ? anim.GetHover(ControlId.CancelProgress) : 0f,
            pressed: false,
            focused == ControlId.CancelProgress,
            vm.CanCancelProgress,
            alpha,
            cornerRadius: 6f);
    }

    private void DrawRunningConflictPage(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressed,
        ControlId focused,
        float alpha)
    {
        DrawText(vm.Strings.RunningConflictHeading, _fmtDoneHeading, new D2D1_RECT_F(PadX, 202f, WindowWidthDip - PadX, 224f), theme.Fg.WithAlpha(alpha));
        DrawText(vm.Strings.RunningConflictDetail, _fmtWrap, new D2D1_RECT_F(PadX, 226f, WindowWidthDip - PadX, 258f), theme.Muted.WithAlpha(alpha));

        const float gap = 10f;
        var half = (ContentWidth - gap) * 0.5f;
        var leftRect = new D2D1_RECT_F(PadX, 268f, PadX + half, 304f);
        var rightRect = new D2D1_RECT_F(leftRect.Right + gap, 268f, WindowWidthDip - PadX, 304f);

        _hitControls.Add(new HitControl(ControlId.PrimaryAction, leftRect, Enabled: true));
        _hitControls.Add(new HitControl(ControlId.SecondaryAction, rightRect, Enabled: true));

        DrawButton(leftRect, vm.Strings.CloseAndContinueButton, ButtonVariant.Primary, theme, anim.GetHover(ControlId.PrimaryAction), pressed == ControlId.PrimaryAction, focused == ControlId.PrimaryAction, true, alpha);
        DrawButton(rightRect, vm.Strings.BackButton, ButtonVariant.Secondary, theme, anim.GetHover(ControlId.SecondaryAction), pressed == ControlId.SecondaryAction, focused == ControlId.SecondaryAction, true, alpha);
    }

    private void DrawDonePage(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressed,
        ControlId focused,
        float alpha)
    {
        if (vm.IsUninstall)
        {
            var btnRect = new D2D1_RECT_F(PadX, 204f, WindowWidthDip - PadX, 240f);
            _hitControls.Add(new HitControl(ControlId.SecondaryAction, btnRect, Enabled: true));
            DrawButton(btnRect, vm.Strings.DoneButton, ButtonVariant.Primary, theme, anim.GetHover(ControlId.SecondaryAction), pressed == ControlId.SecondaryAction, focused == ControlId.SecondaryAction, true, alpha);
        }
        else
        {
            const float gap = 10f;
            var half = (ContentWidth - gap) * 0.5f;
            var leftRect = new D2D1_RECT_F(PadX, 204f, PadX + half, 240f);
            var rightRect = new D2D1_RECT_F(leftRect.Right + gap, 204f, WindowWidthDip - PadX, 240f);

            _hitControls.Add(new HitControl(ControlId.PrimaryAction, leftRect, Enabled: true));
            _hitControls.Add(new HitControl(ControlId.SecondaryAction, rightRect, Enabled: true));

            DrawButton(leftRect, vm.DonePrimaryButtonText, ButtonVariant.Primary, theme, anim.GetHover(ControlId.PrimaryAction), pressed == ControlId.PrimaryAction, focused == ControlId.PrimaryAction, true, alpha);
            DrawButton(rightRect, vm.Strings.CloseButton, ButtonVariant.Secondary, theme, anim.GetHover(ControlId.SecondaryAction), pressed == ControlId.SecondaryAction, focused == ControlId.SecondaryAction, true, alpha);
        }

        if (!string.IsNullOrEmpty(vm.DoneDetail))
        {
            DrawText(vm.DoneDetail, _fmtSmallCenter, new D2D1_RECT_F(PadX, 252f, WindowWidthDip - PadX, 274f), theme.Faint.WithAlpha(alpha));
        }
    }

    private void DrawErrorPage(
        InstallerViewModel vm,
        InstallerTheme theme,
        AnimationState anim,
        ControlId pressed,
        ControlId focused,
        float alpha)
    {
        DrawText(vm.Strings.OperationFailedHeading, _fmtDoneHeading, new D2D1_RECT_F(PadX, 200f, WindowWidthDip - PadX, 222f), theme.Destructive.WithAlpha(alpha));
        DrawText(vm.ErrorMessage ?? vm.Strings.OperationFailedHeading, _fmtWrap, new D2D1_RECT_F(PadX, 224f, WindowWidthDip - PadX, 264f), theme.Muted.WithAlpha(alpha));

        const float gap = 10f;
        var half = (ContentWidth - gap) * 0.5f;
        var leftRect = new D2D1_RECT_F(PadX, 272f, PadX + half, 308f);
        var rightRect = new D2D1_RECT_F(leftRect.Right + gap, 272f, WindowWidthDip - PadX, 308f);

        _hitControls.Add(new HitControl(ControlId.PrimaryAction, leftRect, Enabled: true));
        _hitControls.Add(new HitControl(ControlId.SecondaryAction, rightRect, Enabled: true));

        DrawButton(leftRect, vm.Strings.RetryButton, ButtonVariant.Primary, theme, anim.GetHover(ControlId.PrimaryAction), pressed == ControlId.PrimaryAction, focused == ControlId.PrimaryAction, true, alpha);
        DrawButton(rightRect, vm.Strings.BackButton, ButtonVariant.Secondary, theme, anim.GetHover(ControlId.SecondaryAction), pressed == ControlId.SecondaryAction, focused == ControlId.SecondaryAction, true, alpha);
    }

    private void DrawSwitchRow(
        ControlId id,
        string label,
        float topY,
        float switchProgress,
        InstallerTheme theme,
        AnimationState anim,
        ControlId focused,
        float alpha,
        bool interactive,
        bool mutedLabel = false)
    {
        var rowRect = new D2D1_RECT_F(PadX, topY, WindowWidthDip - PadX, topY + 24f);
        if (interactive)
        {
            _hitControls.Add(new HitControl(id, rowRect, Enabled: true));
        }

        var labelColor = (mutedLabel ? theme.Muted : theme.Fg).WithAlpha(alpha);
        DrawText(label, _fmtSmall, new D2D1_RECT_F(rowRect.Left, rowRect.Top, rowRect.Right - 40f, rowRect.Bottom), labelColor);

        // 30x17 pill switch aligned right
        const float swW = 30f;
        const float swH = 17f;
        var swRect = new D2D1_RECT_F(rowRect.Right - swW, rowRect.Top + (24f - swH) * 0.5f, rowRect.Right, rowRect.Top + (24f + swH) * 0.5f);
        var eased = AnimationState.EaseOutCubic(switchProgress);

        var trackFill = ColorF.Lerp(theme.Track, theme.Primary, eased).WithAlpha(alpha);
        FillRoundedRect(swRect, swH * 0.5f, trackFill);
        if (eased < 0.99f)
        {
            DrawHairlineRoundedRect(swRect, swH * 0.5f, theme.BorderStrong.WithAlpha((1f - eased) * alpha));
        }

        const float thumbRadius = 5.5f;
        var thumbCx = swRect.Left + 3f + thumbRadius + 13f * eased;
        var thumbCy = (swRect.Top + swRect.Bottom) * 0.5f;
        var thumbColor = ColorF.Lerp(theme.Muted, theme.PrimaryFg, eased).WithAlpha(alpha);
        FillEllipse(new D2D1_ELLIPSE { Point = new D2D1_POINT_2F(thumbCx, thumbCy), RadiusX = thumbRadius, RadiusY = thumbRadius }, thumbColor);

        if (focused == id)
        {
            DrawFocusRing(new D2D1_RECT_F(swRect.Left - 2f, swRect.Top - 2f, swRect.Right + 2f, swRect.Bottom + 2f), swH * 0.5f + 2f, theme.Fg.WithAlpha(0.45f * alpha));
        }
    }

    private enum ButtonVariant
    {
        Primary,
        Secondary,
        Destructive,
        Ghost
    }

    private void DrawButton(
        D2D1_RECT_F rect,
        string label,
        ButtonVariant variant,
        InstallerTheme theme,
        float hoverT,
        bool pressed,
        bool focused,
        bool enabled,
        float alpha,
        float cornerRadius = 8f,
        bool withFolderIcon = false)
    {
        var effectiveAlpha = enabled ? alpha : alpha * 0.45f;
        var drawRect = pressed && enabled
            ? new D2D1_RECT_F(rect.Left + 0.75f, rect.Top + 0.5f, rect.Right - 0.75f, rect.Bottom - 0.5f)
            : rect;

        var (bgBase, bgHover, fgBase, fgHover) = variant switch
        {
            ButtonVariant.Primary => (theme.Primary, theme.PrimaryHover, theme.PrimaryFg, theme.PrimaryFg),
            ButtonVariant.Secondary => (theme.Secondary, theme.SecondaryHover, theme.Fg, theme.Fg),
            ButtonVariant.Destructive => (theme.DestructiveBg, theme.DestructiveBgHover, theme.Destructive, theme.Destructive),
            _ => (new ColorF(0, 0, 0, 0), theme.HoverBg, theme.Muted, theme.Fg)
        };

        var bg = ColorF.Lerp(bgBase, bgHover, enabled ? hoverT : 0f).WithAlpha(effectiveAlpha);
        var fg = ColorF.Lerp(fgBase, fgHover, enabled ? hoverT : 0f).WithAlpha(effectiveAlpha);

        if (bg.A > 0.001f)
        {
            FillRoundedRect(drawRect, cornerRadius, bg);
        }

        if (withFolderIcon)
        {
            var iconX = drawRect.Left + 12f;
            var iconY = (drawRect.Top + drawRect.Bottom) * 0.5f - 5f;
            DrawFolderIcon(iconX, iconY, fg);
            DrawText(label, _fmtSmallCenter, new D2D1_RECT_F(drawRect.Left + 18f, drawRect.Top, drawRect.Right - 4f, drawRect.Bottom), fg);
        }
        else
        {
            var fmt = variant == ButtonVariant.Ghost ? _fmtSmallCenter : _fmtButton;
            DrawText(label, fmt, drawRect, fg);
        }

        if (focused && enabled)
        {
            DrawFocusRing(new D2D1_RECT_F(drawRect.Left - 1.5f, drawRect.Top - 1.5f, drawRect.Right + 1.5f, drawRect.Bottom + 1.5f), cornerRadius + 1.5f, theme.Fg.WithAlpha(0.45f * alpha));
        }
    }

    private void EnsureAppIcon(float dpi)
    {
        if (_iconDpi == dpi)
        {
            return;
        }

        ComRelease(ref _appIcon);
        _iconDpi = dpi;
        // Keep the 54 DIP layout slot, snapping the full icon to physical pixels.
        var scale = dpi / 96f;
        var pixels = (uint)MathF.Round(54f * scale);
        var x = MathF.Round((WindowWidthDip * scale - pixels) / 2f);
        var y = MathF.Round(56f * scale);
        _iconBounds = new D2D1_RECT_F(x / scale, y / scale, (x + pixels) / scale, (y + pixels) / scale);
        _appIcon = CreateAppIconBitmap(_resourceModule, _renderTarget, pixels);
    }

    private void DrawAppIcon(InstallerTheme theme)
    {
        var bounds = _iconBounds;
        if (_appIcon is null)
        {
            DrawText("TL", _fmtTitle, bounds, theme.Fg);
            return;
        }

        // ID2D1RenderTarget::DrawBitmap (slot 26), linear interpolation.
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, void*, D2D1_RECT_F*, float, uint, D2D1_RECT_F*, void>)vtbl[26])(
            _renderTarget, _appIcon, &bounds, 1f, 1, null);
    }

    private void DrawChevron(float cx, float cy, float angleDegrees, ColorF color)
    {
        SetTransform(D2D1_MATRIX_3X2_F.Rotation(angleDegrees, cx, cy));
        DrawLine(new D2D1_POINT_2F(cx - 3.5f, cy - 1.5f), new D2D1_POINT_2F(cx, cy + 2f), color, 1.4f);
        DrawLine(new D2D1_POINT_2F(cx, cy + 2f), new D2D1_POINT_2F(cx + 3.5f, cy - 1.5f), color, 1.4f);
        SetTransform(D2D1_MATRIX_3X2_F.Identity);
    }

    private void DrawFolderIcon(float x, float y, ColorF color)
    {
        var r = new D2D1_RECT_F(x, y + 2.5f, x + 11f, y + 10.5f);
        DrawRoundedRect(r, 1.5f, color, 1.2f);
        DrawLine(new D2D1_POINT_2F(x + 1f, y + 2.5f), new D2D1_POINT_2F(x + 4.5f, y + 1f), color, 1.2f);
        DrawLine(new D2D1_POINT_2F(x + 4.5f, y + 1f), new D2D1_POINT_2F(x + 6.5f, y + 2.5f), color, 1.2f);
    }

    private void DrawFocusRing(D2D1_RECT_F rect, float radius, ColorF color) =>
        DrawHairlineRoundedRect(rect, radius, color);

    private void DrawHairlineRoundedRect(D2D1_RECT_F rect, float radius, ColorF color)
    {
        var inset = new D2D1_RECT_F(rect.Left + 0.5f, rect.Top + 0.5f, rect.Right - 0.5f, rect.Bottom - 0.5f);
        DrawRoundedRect(inset, MathF.Max(0f, radius - 0.5f), color, 1f);
    }

    internal bool HasCustomTextRenderingParams => _textRenderingParams is not null;
    internal bool HasGridFitDisabledTextParams { get; private set; }

    private void CreateTextRenderingParams()
    {
        const uint DWRITE_PIXEL_GEOMETRY_FLAT = 0;
        const uint DWRITE_GRID_FIT_MODE_DISABLED = 1;

        var dwVtbl = *(nint**)_dwriteFactory;
        var iidFactory2 = new Guid("0439fc60-ca44-4994-8dee-3a9af7b732ec");
        void* factory2 = null;

        // Try IDWriteFactory2::CreateCustomRenderingParams (slot 29) with DWRITE_GRID_FIT_MODE_DISABLED
        // so Microsoft YaHei UI at 12px renders smooth symmetric grayscale outlines without broken small-size hinting.
        if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)dwVtbl[0])(_dwriteFactory, &iidFactory2, &factory2) >= 0 &&
            factory2 is not null)
        {
            try
            {
                var f2Vtbl = *(nint**)factory2;
                void* customParams2 = null;
                if (((delegate* unmanaged[Stdcall]<void*, float, float, float, float, uint, uint, uint, void**, int>)f2Vtbl[29])(
                        factory2,
                        1.8f,
                        0.5f,
                        0.5f,
                        0.0f,
                        DWRITE_PIXEL_GEOMETRY_FLAT,
                        DWRITE_RENDERING_MODE_CLEARTYPE_NATURAL_SYMMETRIC,
                        DWRITE_GRID_FIT_MODE_DISABLED,
                        &customParams2) >= 0 && customParams2 is not null)
                {
                    _textRenderingParams = customParams2;
                    HasGridFitDisabledTextParams = true;
                    return;
                }
            }
            finally
            {
                ComRelease(ref factory2);
            }
        }

        void* customParams = null;
        if (((delegate* unmanaged[Stdcall]<void*, float, float, float, uint, uint, void**, int>)dwVtbl[12])(
                _dwriteFactory,
                1.8f,
                0.5f,
                0.0f,
                DWRITE_PIXEL_GEOMETRY_FLAT,
                DWRITE_RENDERING_MODE_CLEARTYPE_NATURAL_SYMMETRIC,
                &customParams) >= 0 && customParams is not null)
        {
            _textRenderingParams = customParams;
        }
    }

    private void CreateStrokeStyles()
    {
        var props = new D2D1_STROKE_STYLE_PROPERTIES
        {
            StartCap = D2D1_CAP_STYLE_ROUND,
            EndCap = D2D1_CAP_STYLE_ROUND,
            DashCap = D2D1_CAP_STYLE_ROUND,
            LineJoin = D2D1_LINE_JOIN_ROUND,
            MiterLimit = 10f
        };
        var factoryVtbl = *(nint**)_d2dFactory;
        // ID2D1Factory::CreateStrokeStyle (slot 11)
        void* strokeStyle = null;
        _ = ((delegate* unmanaged[Stdcall]<void*, D2D1_STROKE_STYLE_PROPERTIES*, float*, uint, void**, int>)factoryVtbl[11])(
            _d2dFactory, &props, null, 0, &strokeStyle);
        _roundStrokeStyle = strokeStyle;
    }

    private void CreateTextFormats(InstallerLanguage language)
    {
        var (uiFont, locale) = language switch
        {
            InstallerLanguage.ZhCn => ("Microsoft YaHei UI", "zh-CN"),
            InstallerLanguage.ZhTw => ("Microsoft JhengHei UI", "zh-TW"),
            _ => ("Segoe UI", "en-US")
        };
        const string monoFont = "Consolas";

        _fmtTitle = CreateTextFormat("Segoe UI", locale, DWRITE_FONT_WEIGHT_SEMIBOLD, 17f, DWRITE_TEXT_ALIGNMENT_CENTER, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSubtitle = CreateTextFormat(monoFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_CENTER, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtButton = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 13f, DWRITE_TEXT_ALIGNMENT_CENTER, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtBody = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12.5f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtBodyMedium = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_SEMIBOLD, 13f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtBodyRight = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_TRAILING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSmall = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSmallRight = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_TRAILING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSmallMono = CreateTextFormat(monoFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSmallMonoRight = CreateTextFormat(monoFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_TRAILING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtSmallCenter = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_CENTER, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
        _fmtWrap = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_NORMAL, 12f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_NEAR, wrap: true);
        _fmtDoneHeading = CreateTextFormat(uiFont, locale, DWRITE_FONT_WEIGHT_SEMIBOLD, 14f, DWRITE_TEXT_ALIGNMENT_LEADING, DWRITE_PARAGRAPH_ALIGNMENT_CENTER, wrap: false);
    }

    private void* CreateTextFormat(
        string fontFamily,
        string locale,
        uint weight,
        float fontSize,
        uint textAlignment,
        uint paragraphAlignment,
        bool wrap)
    {
        var dwVtbl = *(nint**)_dwriteFactory;
        void* fmt = null;
        fixed (char* pFont = fontFamily)
        fixed (char* pLocale = locale)
        {
            // IDWriteFactory::CreateTextFormat (slot 15)
            _ = ((delegate* unmanaged[Stdcall]<void*, char*, void*, uint, uint, uint, float, char*, void**, int>)dwVtbl[15])(
                _dwriteFactory,
                pFont,
                null,
                weight,
                DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_STRETCH_NORMAL,
                fontSize,
                pLocale,
                &fmt);
        }

        if (fmt is null)
        {
            return null;
        }

        var fmtVtbl = *(nint**)fmt;
        _ = ((delegate* unmanaged[Stdcall]<void*, uint, int>)fmtVtbl[3])(fmt, textAlignment);
        _ = ((delegate* unmanaged[Stdcall]<void*, uint, int>)fmtVtbl[4])(fmt, paragraphAlignment);
        _ = ((delegate* unmanaged[Stdcall]<void*, uint, int>)fmtVtbl[5])(fmt, wrap ? DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING_NO_WRAP);

        if (!wrap)
        {
            var trimming = new DWRITE_TRIMMING { Granularity = DWRITE_TRIMMING_GRANULARITY_CHARACTER };
            _ = ((delegate* unmanaged[Stdcall]<void*, DWRITE_TRIMMING*, void*, int>)fmtVtbl[9])(fmt, &trimming, null);
        }

        return fmt;
    }

    private void SetBrushColor(ColorF color)
    {
        var vtbl = *(nint**)_brush;
        // ID2D1SolidColorBrush::SetColor (slot 8)
        ((delegate* unmanaged[Stdcall]<void*, ColorF*, void>)vtbl[8])(_brush, &color);
    }

    private void SetTransform(D2D1_MATRIX_3X2_F matrix)
    {
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_MATRIX_3X2_F*, void>)vtbl[30])(_renderTarget, &matrix);
    }

    private void PushClip(D2D1_RECT_F rect)
    {
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_RECT_F*, uint, void>)vtbl[45])(_renderTarget, &rect, D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    }

    private void PopClip()
    {
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, void>)vtbl[46])(_renderTarget);
    }

    private void FillRect(D2D1_RECT_F rect, ColorF color)
    {
        SetBrushColor(color);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_RECT_F*, void*, void>)vtbl[17])(_renderTarget, &rect, _brush);
    }

    private void FillRoundedRect(D2D1_RECT_F rect, float radius, ColorF color)
    {
        SetBrushColor(color);
        var rr = new D2D1_ROUNDED_RECT(rect, radius);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_ROUNDED_RECT*, void*, void>)vtbl[19])(_renderTarget, &rr, _brush);
    }

    private void DrawRoundedRect(D2D1_RECT_F rect, float radius, ColorF color, float strokeWidth)
    {
        SetBrushColor(color);
        var rr = new D2D1_ROUNDED_RECT(rect, radius);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_ROUNDED_RECT*, void*, float, void*, void>)vtbl[18])(_renderTarget, &rr, _brush, strokeWidth, null);
    }

    private void FillEllipse(D2D1_ELLIPSE ellipse, ColorF color)
    {
        SetBrushColor(color);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_ELLIPSE*, void*, void>)vtbl[21])(_renderTarget, &ellipse, _brush);
    }

    private void DrawEllipse(D2D1_ELLIPSE ellipse, ColorF color, float strokeWidth)
    {
        SetBrushColor(color);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_ELLIPSE*, void*, float, void*, void>)vtbl[20])(_renderTarget, &ellipse, _brush, strokeWidth, null);
    }

    private void DrawLine(D2D1_POINT_2F p0, D2D1_POINT_2F p1, ColorF color, float strokeWidth)
    {
        SetBrushColor(color);
        var vtbl = *(nint**)_renderTarget;
        ((delegate* unmanaged[Stdcall]<void*, D2D1_POINT_2F, D2D1_POINT_2F, void*, float, void*, void>)vtbl[15])(_renderTarget, p0, p1, _brush, strokeWidth, _roundStrokeStyle);
    }

    private void DrawText(string text, void* textFormat, D2D1_RECT_F rect, ColorF color)
    {
        if (string.IsNullOrEmpty(text) || textFormat is null)
        {
            return;
        }

        SetBrushColor(color);
        var vtbl = *(nint**)_renderTarget;
        fixed (char* pText = text)
        {
            // ID2D1RenderTarget::DrawText (slot 27)
            ((delegate* unmanaged[Stdcall]<void*, char*, uint, void*, D2D1_RECT_F*, void*, uint, uint, void>)vtbl[27])(
                _renderTarget,
                pText,
                (uint)text.Length,
                textFormat,
                &rect,
                _brush,
                D2D1_DRAW_TEXT_OPTIONS_CLIP,
                DWRITE_MEASURING_MODE_NATURAL);
        }
    }

    public void Dispose()
    {
        DiscardDeviceResources();
        ComRelease(ref _fmtTitle);
        ComRelease(ref _fmtSubtitle);
        ComRelease(ref _fmtButton);
        ComRelease(ref _fmtBody);
        ComRelease(ref _fmtBodyMedium);
        ComRelease(ref _fmtBodyRight);
        ComRelease(ref _fmtSmall);
        ComRelease(ref _fmtSmallRight);
        ComRelease(ref _fmtSmallMono);
        ComRelease(ref _fmtSmallMonoRight);
        ComRelease(ref _fmtSmallCenter);
        ComRelease(ref _fmtWrap);
        ComRelease(ref _fmtDoneHeading);
        ComRelease(ref _roundStrokeStyle);
        ComRelease(ref _textRenderingParams);
        ComRelease(ref _dwriteFactory);
        ComRelease(ref _d2dFactory);
    }
}
