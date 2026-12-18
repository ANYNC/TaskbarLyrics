import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "@/App";

interface SentEnvelope {
  version: number;
  type: string;
  payload: Record<string, unknown>;
}

const TEST_STRINGS: Record<string, string> = {
  UI_TaskbarLyricsSettings: "TaskbarLyrics 设置",
  UI_DesktopLyrics: "桌面歌词",
  UI_Lyrics: "歌词",
  UI_Spectrum: "频谱",
  UI_FallbackText: "文字",
  UI_PlaybackDisplayHeading: "播放时显示",
  UI_PlaybackDisplayDescription: "设置播放音乐时，歌词区域默认展示的内容。",
  UI_LyricSearchActive: "歌词检索：开启",
  UI_LyricSearchSkipped: "歌词检索：已跳过",
  UI_PrimaryModeLyricsDesc: "优先同步歌词，无歌词时自动切换",
  UI_PrimaryModeSpectrumDesc: "始终显示音频频谱，不搜索歌词",
  UI_PrimaryModeTextDesc: "始终显示歌名、歌手或固定文字",
  UI_FallbackSectionHeading: "没有歌词时显示",
  UI_FallbackSectionDescription: "检索中、纯音乐或未找到歌词时的替代内容",
  UI_TextModeSectionHeading: "自定义每行内容",
  UI_TextModeSectionDescription: "所有歌曲均按以下设置显示，不再搜索歌词",
  UI_SpectrumModeSectionHeading: "显示效果",
  UI_SpectrumModeSectionDescription: "所有播放状态均直接展示频谱，不再搜索歌词",
  UI_PlaybackPreviewLabel: "显示效果",
  UI_AudioSpectrumLabel: "音频频谱",
  UI_Searching_18: "检索中",
  UI_Instrumental: "纯音乐",
  UI_NoLyrics: "无歌词",
  UI_SearchingForLyrics: "正在检索歌词...",
  Lyrics_NotFound: "暂未找到歌词",
  UI_FallbackTextOnly: "仅文字",
  UI_FallbackChange: "更改",
  UI_FallbackCollapse: "收起",
  UI_FallbackFirstLine: "第一行",
  UI_FallbackSecondLine: "第二行",
  UI_FallbackTitle: "歌名",
  UI_Artist: "歌手",
  UI_FallbackMetadata: "歌名/歌手",
  UI_FallbackCustom: "固定文字",
  UI_FallbackNone: "不显示",
  UI_FallbackEditable: "可编辑文字",
  UI_FallbackPlaceholder: "输入固定显示的文字…",
  UI_FallbackExampleTitle: "示例歌曲",
  UI_FallbackExampleArtist: "示例歌手",
  UI_FallbackEmptyLine: "此行留空",
  UI_FallbackEmptyPreview: "未显示文字",
  UI_FallbackHiddenInSingleLine: "单行下隐藏",
  UI_FallbackSingleLineNote: "当前为单行布局，仅显示第一行；第二行配置会保留。",
  UI_FallbackControlLabel: "{0}，{1}：{2}",
  UI_LyricsBehaviorTitle: "歌词行为",
  UI_ModeEffectActive: "生效中",
  UI_ModeEffectLyricsOnly: "仅歌词模式生效",
  UI_ShowLyricTranslations: "显示歌词翻译",
  UI_WordHighlighting: "逐字扫描",
  UI_RollAnimationTitle: "翻滚动画",
  UI_RollAnimationDescription: "调整歌词切换时的缓动曲线与翻滚时长。",
  UI_RollAnimationDuration: "时长",
  UI_RollCurvePresets: "曲线预设",
  UI_RollPresetDefault: "默认",
  UI_RollPresetSnappy: "利落",
  UI_RollPresetSmooth: "平滑",
  UI_RollPresetLinear: "匀速",
  UI_RollPresetCustom: "自定义",
  UI_RollAnchorPoints: "锚点参数",
  UI_RollAnchorStart: "起步锚点 P1",
  UI_RollAnchorEnd: "收尾锚点 P2",
  UI_RollCurvePreview: "翻滚预览",
  UI_RollCurveReplay: "试播",
  UI_RollCurveCssLabel: "CSS 曲线",
  UI_RollCurveCopy: "复制",
  UI_RollCurveCopied: "已复制",
  UI_RollCurveReset: "恢复默认",
  UI_RollCurveCanvasHint: "拖拽锚点或输入 0–1 数值调整曲线",
  UI_RollPreviewLine1: "向着风，奔赴山海",
  UI_RollPreviewLine2: "让每一句，都留在此刻",
  UI_RollPreviewLine3: "星光落进夜色深处",
  UI_RollPreviewTrans1: "向风而行，跨越山海",
  UI_RollPreviewTrans2: "把每一句，留在此刻",
  UI_RollPreviewTrans3: "星光悄然落入夜色",
  UI_RollModeSingleLine: "单行歌词",
  UI_RollModeSingle: "双行逐行",
  UI_RollModeDouble: "双行翻译",
  UI_RollModeSwitchAria: "翻滚曲线模式",
  UI_SystemAudioAccess: "系统音频访问",
  UI_SpectrumInUseBadge: "已启用频谱",
  UI_SpectrumCaptureBlocked: "采集受阻",
  UI_SpectrumNotInUseBadge: "未使用频谱",
  UI_Retry: "重试",
  UI_TurnOffSpectrum: "关闭频谱",
  UI_OpenTuning: "打开调优",
  UI_StopAndRevoke: "停止并撤销",
  UI_EnableSystemAudioSpectrum: "启用系统音频频谱",
  UI_EnableSpectrum: "启用频谱",
  UI_NotNow: "暂不",
  UI_WindowVisibilityTitle: "窗口显示",
  UI_ShowLyricsOnStartup: "启动时显示歌词",
  UI_HideWhenNoMediaIsActive: "无媒体活动时隐藏",
  UI_ChangesAppliedImmediately: "更改立即生效",
  UI_Applying: "正在应用...",
};

describe("shadcn/ui Settings LyricsPage", () => {
  let sent: SentEnvelope[];

  beforeEach(() => {
    sent = [];
    window.taskbarLyricsInitialPage = "lyrics";
    window.taskbarLyricsI18n = {
      language: "Zh-CN",
      locale: "zh-CN",
      t: (key) => TEST_STRINGS[key] ?? key,
      format: (key, ...values) =>
        (TEST_STRINGS[key] ?? key).replace(/\{(\d+)\}/g, (match, index) => {
          const i = Number(index);
          return i < values.length ? String(values[i] ?? "") : match;
        }),
    };
    window.chrome = {
      webview: {
        postMessage: vi.fn((raw: string) => {
          sent.push(JSON.parse(raw) as SentEnvelope);
        }),
      },
    };
  });

  afterEach(() => {
    cleanup();
    delete window.settingsApp;
    delete window.taskbarLyricsInitialPage;
  });

  it("keeps the two window visibility settings independently accessible", async () => {
    const user = userEvent.setup();
    render(<App />);
    const group = screen.getByRole("region", { name: "窗口显示" });
    const startup = screen.getByRole("switch", { name: "启动时显示歌词" });
    const hide = screen.getByRole("switch", { name: "无媒体活动时隐藏" });
    expect(group).toContainElement(startup);
    expect(group).toContainElement(hide);
    await user.click(startup);
    expect(sent.at(-1)?.payload).toEqual({ key: "showLyricsOnStartup", value: false });
    await user.click(hide);
    expect(sent.at(-1)?.payload).toEqual({ key: "autoHideWhenNoPlayback", value: true });
  });

  it("keeps the inline editor inside its row and preserves keyboard navigation", async () => {
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({
        version: 1, type: "settingsState",
        payload: { settings: { spectrumDisplayMode: "Disabled", spectrumAudioAccessGranted: true } },
      });
    });
    const row = document.querySelector('[data-fallback-state="searching"]')!;
    const preview = row.querySelector('[data-fallback-preview]')!;
    await user.click(preview);
    expect(preview).toHaveAttribute("aria-expanded", "true");
    const line = row.querySelector('[data-fallback-line="firstLine"]')!;
    const metadata = line.querySelector<HTMLButtonElement>('[data-fallback-kind="Metadata"]')!;
    metadata.focus();
    await user.keyboard("{ArrowRight}");
    expect(line.querySelector('[data-fallback-kind="Text"]')).toHaveFocus();
    await user.keyboard("{ArrowLeft}");
    expect(metadata).toHaveFocus();
    await user.click(line.querySelector('[data-fallback-part="showArtist"]')!);
    expect(line.querySelector('[data-fallback-part="showTitle"]')).toBeDisabled();
    expect(line).toHaveTextContent("UI_FallbackKeepMetadata");
    await user.keyboard("{Escape}");
    expect(preview).toHaveAttribute("aria-expanded", "false");
    expect(row.querySelector("[data-fallback-change]")).toHaveFocus();
    await user.click(preview);
    await user.click(document.querySelector('[data-fallback-preview="instrumental"]')!);
    expect(preview).toHaveAttribute("aria-expanded", "false");
  });

  it("switches between Lyrics, Spectrum, and Text modes while preserving fallback preferences", async () => {
    const user = userEvent.setup();
    render(<App />);

    expect(sent[0]).toEqual({ version: 1, type: "ready", payload: {} });

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            spectrumDisplayMode: "Disabled",
            spectrumAudioAccessGranted: true,
            showLyricTranslation: true,
            enableWordScanning: true,
          },
        },
      });
    });

    expect(screen.getByText("歌词检索：开启")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "没有歌词时显示" })).toBeInTheDocument();
    expect(document.querySelectorAll("#lyricsFallbackRules [data-fallback-state]")).toHaveLength(3);

    // Enable spectrum for the notFound row while in Lyrics mode
    const notFoundRow = document.querySelector('[data-fallback-state="notFound"]')!;
    await user.click(notFoundRow.querySelector('[data-fallback-mode="spectrum"]')!);
    expect(sent.at(-1)?.payload).toMatchObject({
      key: "lyricsFallback",
      value: { primaryMode: "Lyrics", notFound: { useSpectrum: true } },
    });
    expect(notFoundRow.querySelector('[data-fallback-change="notFound"]')).toBeNull();
    expect(notFoundRow.querySelectorAll(".spectrum-bar-item")).toHaveLength(24);

    // Switch to Spectrum mode
    await user.click(document.querySelector('[data-primary-mode="Spectrum"]')!);
    expect(sent.at(-1)?.payload).toMatchObject({
      key: "lyricsFallback",
      value: { primaryMode: "Spectrum", notFound: { useSpectrum: true } },
    });
    expect(screen.getByText("歌词检索：已跳过")).toBeInTheDocument();
    expect(screen.getByText("仅歌词模式生效")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "显示效果" })).toBeInTheDocument();
    const spectrum = screen.getByRole("img", { name: "音频频谱" });
    expect(spectrum.querySelectorAll(".spectrum-bar-item")).toHaveLength(24);
    const openTuningBtn = screen.getByRole("button", { name: "打开调优" });
    await user.click(openTuningBtn);
    expect(sent.at(-1)?.type).toBe("openSpectrumTuning");

    // Switch to Text mode and edit lines
    await user.click(document.querySelector('[data-primary-mode="Text"]')!);
    expect(sent.at(-1)?.payload).toMatchObject({
      key: "lyricsFallback",
      value: { primaryMode: "Text", notFound: { useSpectrum: true } },
    });
    expect(screen.getByText("未使用频谱")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "自定义每行内容" })).toBeInTheDocument();
    expect(screen.queryByText("显示效果")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "打开调优" })).not.toBeInTheDocument();
    expect(screen.getByText("示例歌曲")).toBeInTheDocument();
    expect(screen.getByText("示例歌手")).toBeInTheDocument();

    const firstLine = document.querySelector(
      '[data-fallback-state="textMode"] [data-fallback-line="firstLine"]'
    )!;
    await user.click(firstLine.querySelector('[data-fallback-part="showArtist"]')!);
    expect(sent.at(-1)?.payload).toMatchObject({
      key: "lyricsFallback",
      value: { textMode: { firstLine: { kind: "Metadata", showTitle: true, showArtist: true } } },
    });
    expect(screen.getByText("示例歌曲 - 示例歌手")).toBeInTheDocument();
  });

  it("gates Spectrum primary mode behind Radix consent dialog when audio access is not granted", async () => {
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            spectrumDisplayMode: "Disabled",
            spectrumAudioAccessGranted: false,
          },
        },
      });
    });

    // Text mode should NOT trigger consent dialog
    await user.click(document.querySelector('[data-primary-mode="Text"]')!);
    expect(screen.queryByText("启用系统音频频谱")).not.toBeInTheDocument();
    expect(sent.at(-1)?.payload).toMatchObject({
      key: "lyricsFallback",
      value: { primaryMode: "Text" },
    });

    // Spectrum mode opens Radix consent dialog
    await user.click(document.querySelector('[data-primary-mode="Spectrum"]')!);
    expect(screen.getByText("启用系统音频频谱")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "启用频谱" }));
    expect(sent.at(-1)).toMatchObject({
      version: 1,
      type: "confirmSpectrumAudioAccess",
      payload: {
        spectrumDisplayMode: "Always",
        lyricsFallback: { primaryMode: "Spectrum" },
      },
    });
  });

  it("keeps lyric options editable in spectrum mode and identifies blocked capture", async () => {
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            spectrumDisplayMode: "Always",
            spectrumAudioAccessGranted: true,
          },
        },
      });
      window.settingsApp?.receive({
        version: 1,
        type: "spectrumCaptureState",
        payload: { state: "capturing", message: "正在读取系统播放声音并生成频谱。" },
      });
    });

    expect(screen.queryByRole("button", { name: "重试" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "停止并撤销" })).toBeInTheDocument();
    expect(screen.getByText("已启用频谱")).toBeInTheDocument();
    expect(screen.getByText("仅歌词模式生效")).toBeInTheDocument();
    await user.click(screen.getByRole("switch", { name: "显示歌词翻译" }));
    expect(sent.at(-1)?.payload).toEqual({ key: "showLyricTranslation", value: true });

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "spectrumCaptureState",
        payload: { state: "blocked", message: "系统音频访问被阻止" },
      });
    });

    const dialog = screen.getByRole("dialog");
    expect(dialog).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(dialog).toHaveFocus();
    await user.tab();
    expect(screen.getByRole("button", { name: "关闭频谱" })).toHaveFocus();
    await user.tab();
    expect(screen.getByRole("button", { name: "重试" })).toHaveFocus();
    await user.keyboard("{Escape}");
    expect(screen.getByRole("switch", { name: "显示歌词翻译" })).toHaveFocus();
    expect(screen.getByText("采集受阻")).toBeInTheDocument();
    expect(screen.queryByText("已启用频谱")).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "重试" }));
    expect(sent.at(-1)?.type).toBe("retrySpectrumCapture");
    expect(screen.queryByText("采集受阻")).not.toBeInTheDocument();
  });

  it("uses the initial lyrics layout when the host sends its settings after mount", async () => {
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: { settings: { singleLineLyrics: true } },
      });
    });
    await user.click(document.querySelector("#rollAnimationToggleButton")!);
    expect(document.querySelector('[data-roll-curve-active="singleLine"]')).toBeInTheDocument();
  });

  it("starts collapsed and lets dashed references switch modes without saving", async () => {
    const user = userEvent.setup();
    render(<App />);

    const toggle = document.querySelector("#rollAnimationToggleButton")!;
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(document.querySelector("#rollCurveEditor")).not.toBeInTheDocument();
    const messages = sent.length;
    await user.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    const canvas = document.querySelector("[data-roll-curve-canvas]")!;
    const active = canvas.querySelector('[data-roll-curve-active="single"]')!;
    expect(active).not.toHaveAttribute("stroke-dasharray");
    const references = canvas.querySelectorAll("[data-roll-curve-inactive] path[stroke-dasharray]");
    expect(references).toHaveLength(2);
    const singleLine = canvas.querySelector('[data-roll-curve-inactive="singleLine"] path[stroke-dasharray]')!;
    const originalPath = active.getAttribute("d");
    const referencePath = singleLine.getAttribute("d");
    await user.click(singleLine);
    expect(canvas.querySelector('[data-roll-curve-active="singleLine"]')).toHaveAttribute(
      "d", referencePath
    );
    const previous = canvas.querySelector('[data-roll-curve-inactive="single"] path[stroke-dasharray]');
    expect(previous).toHaveAttribute("d", originalPath);
    await user.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(document.querySelector("[data-roll-summary]")).toBeInTheDocument();
    expect(sent).toHaveLength(messages);
  });

  it("restores keyboard focus styling after editing roll values with the pointer", async () => {
    const user = userEvent.setup();
    render(<App />);
    await user.click(document.querySelector("#rollAnimationToggleButton")!);

    const coordinate = document.querySelector<HTMLInputElement>('[data-roll-coord="x1"]')!;
    const duration = screen.getByRole("textbox", { name: "时长 (ms)" });
    const messagesBeforeEdit = sent.length;
    for (const input of [coordinate, duration]) {
      await user.click(input);
      expect(input).toHaveFocus();
      expect(input).toHaveAttribute("data-pointer-focus");
      await user.tab({ shift: true });
      await user.tab();
      expect(input).toHaveFocus();
      expect(input).not.toHaveAttribute("data-pointer-focus");
    }
    expect(sent).toHaveLength(messagesBeforeEdit);
  });

  it("edits roll presets, anchor coordinates and duration independently after expanding", async () => {
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            lyricRollEasing: { x1: 0.22, y1: 0.72, x2: 0.24, y2: 1 },
            lyricRollDurationMs: 560,
            singleLineRollEasing: { x1: 0.44, y1: 0.94, x2: 0.52, y2: 0.98 },
            singleLineRollDurationMs: 560,
            translationRollEasing: { x1: 0.22, y1: 0.72, x2: 0.24, y2: 1 },
            translationRollDurationMs: 600,
          },
        },
      });
    });

    const summary = document.querySelector("[data-roll-summary]")!;
    expect(summary).toHaveTextContent("单行歌词");
    expect(summary).toHaveTextContent("双行逐行");
    expect(summary).toHaveTextContent("双行翻译");
    expect(summary).toHaveTextContent("560ms");
    expect(summary).toHaveTextContent("600ms");
    expect(document.querySelector("#rollCurveEditor")).toBeNull();

    // Expand roll animation card
    await user.click(document.querySelector("#rollAnimationToggleButton")!);
    expect(document.querySelector("#rollCurveEditor")).not.toBeNull();
    expect(document.querySelector('[data-roll-curve-active="single"]')).not.toBeNull();
    expect(document.querySelector('[data-roll-curve-inactive="singleLine"]')).not.toBeNull();
    expect(document.querySelector('[data-roll-curve-inactive="double"]')).not.toBeNull();

    // Pick Snappy preset on 2-line step mode
    const presets = screen.getByRole("combobox", { name: "曲线预设" });
    expect(presets).toHaveTextContent("默认");
    await user.click(presets);
    expect(screen.getAllByRole("option")).toHaveLength(4);
    await user.click(screen.getByRole("option", { name: "利落" }));
    expect(presets).toHaveTextContent("利落");
    expect(presets).toHaveFocus();
    expect(sent.at(-1)?.payload).toEqual({
      key: "lyricRollEasing",
      value: { x1: 0.16, y1: 1, x2: 0.3, y2: 1 },
    });

    // Replay is the last preview action before the preset selector and never saves settings.
    const replay = screen.getByRole("button", { name: "试播" });
    const reset = document.querySelector("[data-roll-reset]")!;
    await user.tab({ shift: true });
    expect(replay).toHaveFocus();
    await user.tab();
    await user.tab();
    expect(reset).toHaveFocus();
    const messagesBeforeReplay = sent.length;
    await user.click(replay);
    expect(sent).toHaveLength(messagesBeforeReplay);

    // Switch to Single-line lyrics curve and verify highlight + independent commits
    await user.click(document.querySelector('[data-roll-mode="singleLine"]')!);
    expect(document.querySelector('[data-roll-curve-active="singleLine"]')).not.toBeNull();
    expect(document.querySelector('[data-roll-preview-track="singleLine"]')).not.toBeNull();
    expect(presets).toHaveTextContent("默认");
    await user.click(presets);
    await user.click(screen.getByRole("option", { name: "平滑" }));
    expect(presets).toHaveTextContent("平滑");
    expect(sent.at(-1)?.payload).toEqual({
      key: "singleLineRollEasing",
      value: { x1: 0.42, y1: 0, x2: 0.58, y2: 1 },
    });
    const duration = screen.getByRole("slider", { name: "时长" });
    const beforeDrag = sent.length;
    fireEvent.change(duration, { target: { value: "580" } });
    expect(sent).toHaveLength(beforeDrag);
    fireEvent.pointerUp(duration);
    expect(sent.at(-1)?.payload).toEqual({
      key: "singleLineRollDurationMs",
      value: 580,
    });
    // Reset single-line mode back to its dedicated default
    await user.click(document.querySelector("[data-roll-reset]")!);
    const singleLineResetPayloads = sent.slice(-2).map((item) => item.payload);
    expect(presets).toHaveTextContent("默认");
    expect(singleLineResetPayloads).toContainEqual({
      key: "singleLineRollEasing",
      value: { x1: 0.44, y1: 0.94, x2: 0.52, y2: 0.98 },
    });
    expect(singleLineResetPayloads).toContainEqual({
      key: "singleLineRollDurationMs",
      value: 560,
    });

    // Switch to Double-line translation curve and verify highlight + independent commits
    await user.click(document.querySelector('[data-roll-mode="double"]')!);
    expect(document.querySelector('[data-roll-curve-active="double"]')).not.toBeNull();
    expect(document.querySelector('[data-roll-preview-track="double"]')).not.toBeNull();

    // Keyboard nudge P1 anchor right (+0.01) on double mode
    const p1Handle = document.querySelector('[data-roll-anchor="p1"]') as HTMLElement;
    p1Handle.focus();
    await user.keyboard("{ArrowRight}");
    expect(presets).toHaveTextContent("自定义");
    expect(sent.at(-1)?.payload).toEqual({
      key: "translationRollEasing",
      value: { x1: 0.23, y1: 0.72, x2: 0.24, y2: 1 },
    });

    // Enter out-of-range coordinate and verify strict [0, 1] clamping
    const y1Input = document.querySelector('[data-roll-coord="y1"]') as HTMLInputElement;
    await user.clear(y1Input);
    await user.type(y1Input, "1.5");
    await user.tab();
    expect(sent.at(-1)?.payload).toEqual({
      key: "translationRollEasing",
      value: { x1: 0.23, y1: 1, x2: 0.24, y2: 1 },
    });

    expect(document.querySelector("#rollCurveCssInput")).toBeNull();
    const beforeCancel = sent.length;
    await user.clear(y1Input);
    await user.type(y1Input, "0.3{Escape}");
    expect(y1Input).toHaveValue("1.00");
    expect(sent).toHaveLength(beforeCancel);

    // Custom describes the edited curve and is not a fifth preset.
    await user.click(presets);
    expect(screen.queryByRole("option", { name: "自定义" })).not.toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(presets).toHaveFocus();
    expect(presets).toHaveTextContent("自定义");

    // Edit duration directly on double mode (600 -> 620).
    const ms = screen.getByRole("textbox", { name: "时长 (ms)" });
    await user.clear(ms);
    await user.type(ms, "620{Enter}");
    expect(sent.at(-1)?.payload).toEqual({
      key: "translationRollDurationMs",
      value: 620,
    });

    // Reset double mode back to default (600ms)
    await user.click(document.querySelector("[data-roll-reset]")!);
    const recentPayloads = sent.slice(-2).map((item) => item.payload);
    expect(recentPayloads).toContainEqual({
      key: "translationRollEasing",
      value: { x1: 0.22, y1: 0.72, x2: 0.24, y2: 1 },
    });
    expect(recentPayloads).toContainEqual({
      key: "translationRollDurationMs",
      value: 600,
    });
    expect(presets).toHaveTextContent("默认");
    await user.click(document.querySelector('[data-roll-mode="single"]')!);
    expect(presets).toHaveTextContent("利落");
  });
});
