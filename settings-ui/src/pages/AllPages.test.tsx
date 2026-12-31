import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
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
  UI_SettingsNavigation: "设置导航",
  UI_CollapseSidebar: "收起侧栏",
  UI_ExpandSidebar: "展开侧栏",
  UI_SidebarRailCollapseHint: "点击或拖动以折叠侧栏",
  UI_SidebarRailExpandHint: "点击或拖动以展开侧栏",
  UI_RestoreDefaults: "恢复默认",
  UI_ResetAppSettings: "恢复默认设置",
  UI_RestoreDefaultSettings: "恢复默认设置？",
  UI_DataMaintenanceDescription: "管理本地缓存，或将应用设置恢复为默认值。",
  UI_GetStarted: "开始使用",
  UI_Sources: "歌词来源",
  UI_Lyrics: "歌词",
  UI_DisplayAppearance: "显示与外观",
  UI_Shortcuts: "快捷键",
  UI_TrackOffsets: "单曲偏移",
  UI_General: "常规",
  UI_Advanced: "高级",
  UI_LyricMatching: "歌词匹配",
  UI_About: "关于",
  UI_StartWithWindows: "开机自启动",
  UI_StartWithWindowsDescription: "登录 Windows 后自动运行 TaskbarLyrics。",
  UI_DiagnosticTools: "诊断工具",
  UI_DataMaintenance: "数据维护",
  UI_InterfaceTheme: "界面主题",
  UI_FollowSystem: "跟随系统",
  UI_Light: "浅色",
  UI_Dark: "深色",
  UI_InterfaceLanguage: "语言",
  UI_Select: "请选择",
  UI_OpenMonitor: "打开监控",
  UI_OpenTuning: "打开调优",
  UI_ClearCacheSummary: "同时删除所有“使用并记住”的歌词记录。应用设置不变。",
  UI_ResetDefaultsSummary: "设置立即生效，频谱将关闭。已授予的系统音频采集权限会保留。",
  UI_ClearCacheImpact: "将删除已缓存的歌词和封面，以及所有通过“使用并记住”指定的歌词匹配记录。",
  UI_ClearCacheNote: "应用设置不变。下次匹配可能稍慢。",
  UI_ResetDefaultsImpact: "将重置应用设置并立即应用到歌词窗口，频谱也会关闭。",
  UI_ResetDefaultsNote: "已授予的系统音频采集权限将保留。",
  UI_ClearCache: "清除缓存",
  UI_ClearLyricAndCoverCache: "清除歌词与封面缓存？",
  UI_Cancel: "取消",
  UI_CheckForUpdates: "检查更新",
  UI_CheckingForUpdates: "正在检查更新...",
  UI_YouAreUpToDate: "当前已是最新版本",
  UI_NewVersionAvailable: "发现新版本 {0}",
  Update_ViewNotes: "查看更新说明",
  Update_Download: "下载并重启",
  Update_Notes: "更新日志",
  Update_DialogTitle: "版本更新",
  Update_NotesLoading: "正在加载更新日志…",
  Update_CancelDownload: "取消下载",
  Update_Hide: "收起",
  Update_Later: "稍后",
  Update_RetryRestart: "重试并重启",
  Update_VerifyingPackage: "下载完成，正在校验更新包…",
  UI_AboutSupport: "项目与支持",
  UI_AboutFeedback: "问题反馈",
  UI_GitHubRepository: "GitHub 仓库",
  Update_Failed: "更新失败",
  Update_Reason_DownloadTimeout: "下载超时，请重试。",
  Update_ManualDownload: "手动下载",
  UI_OpenReleasePage: "打开发布页",
  UI_GlobalShortcuts: "全局快捷键",
  UI_EnableGlobalShortcuts: "启用全局快捷键",
  UI_Enabled: "已启用",
  UI_Off: "已关闭",
  UI_Paused: "已暂停",
  UI_NotSet: "未设置",
  UI_Registered: "已注册",
  UI_ShortcutInUse: "已被占用",
  UI_ShortcutDuplicate: "快捷键重复",
  UI_DuplicateShortcut: "与其他快捷键重复",
  UI_ClickToRecord: "点击录制",
  UI_EscToCancel: "Esc 取消",
  UI_InUseByWindowsOrAnotherApp: "已被系统或其他应用占用",
  UI_PressAKeyCombination: "请按下组合键...",
  UI_Clear: "清除",
  UI_Restore: "还原",
  UI_Record: "录制",
  UI_Enable: "启用",
  UI_DefaultShortcut: "默认快捷键",
  UI_PlaybackControls: "播放控制",
  UI_LyricsAndDisplayControls: "歌词与显示",
  UI_ChooseAPlayer: "选择播放器",
  UI_SearchPlayers: "搜索播放器",
  UI_SearchPlayers_2: "搜索播放器",
  UI_ViewSetupGuide: "查看配置指南",
  UI_ShowLyrics: "显示歌词",
  UI_AddPlayer: "添加播放器",
  UI_SkipSetup: "跳过引导",
  UI_NetEaseCloudMusic: "网易云音乐",
  UI_QQMusic: "QQ 音乐",
  UI_KugouMusic: "酷狗音乐",
  UI_OtherPlayer: "其他播放器",
  UI_CurrentTrack: "当前曲目",
  UI_ConfiguredTracks: "已配置曲目",
  UI_Tracks: "{0} 首",
  UI_ResetTo0: "重置为 0",
  UI_OffsetDelay: "延后",
  UI_OffsetAdvance: "提前",
  UI_DelayCurrentTrackLyricsBy100Milliseconds: "当前歌曲歌词延后 100 毫秒",
  UI_AdvanceCurrentTrackLyricsBy100Milliseconds: "当前歌曲歌词提前 100 毫秒",
  UI_CurrentTrackOffsetInMilliseconds: "当前歌曲单曲偏移毫秒",
  UI_ClearAllOffsets: "清空全部偏移",
  UI_ClearAllTrackOffsets: "清空所有单曲偏移",
  UI_ClearAll: "全部清空",
  UI_AllLyricSources: "全部歌词源",
  UI_RecentlyModified: "最近修改",
  UI_AdvanceMs: "提前 {0} ms",
  UI_DelayMs: "延后 {0} ms",
  UI_InSync: "同步",
  UI_FindLyrics: "查找歌词",
  UI_SearchAgain: "重新查找",
  UI_Searching: "查找中...",
  UI_UseThisTime: "本次使用",
  UI_UseAndRemember: "使用并记住",
  UI_Remembering: "正在记住…",
  UI_Applying: "正在应用…",
  UI_MatchingCompleteUsableLyricsFound: "匹配完成，已找到可用歌词",
  UI_Track: "曲目",
  UI_Artist: "歌手",
  UI_Album: "专辑",
  UI_Points: "分",
  UI_MatchSearchTitle: "搜索与匹配",
  UI_MatchDetails: "匹配依据",
  UI_MatchAutoPick: "自动选中",
  UI_MatchSaved: "已记住",
  UI_Applied: "已应用",
  UI_LyricMatchTitleRequired: "请输入歌曲名称后再查找。",
  UI_LyricMatchResetToCurrentTrack: "还原为当前歌曲",
  UI_LyricMatchCustomQueryNotice: "当前使用自定义搜索条件，应用和记住的歌词仍会绑定到「{0}」。",
  UI_LyricMatchTrackChangedNotice: "当前播放已切换为「{0}」。",
  UI_LyricMatchSyncCurrentTrack: "同步当前歌曲",
  UI_TheCurrentTrackHasChangedSearchAgain: "当前歌曲已切换，请重新查找。",
  UI_NoCurrentTrackToApplyLyricsToSearchAgain: "当前没有可应用歌词的歌曲，请重新查找。",
  UI_LyricMatchThresholdTitle: "匹配分数阈值",
  UI_LyricMatchThresholdInputLabel: "准入分数线数值",
  UI_LyricMatchPreferredInputLabel: "优选分数线数值",
  UI_LyricMatchThresholdReset: "恢复默认",
  UI_LyricMatchThresholdSummary: "准入 {0} 分 · 优选 {1} 分",
  UI_LyricMatchThresholdIntro: "自动匹配和本页查找共用这组分数线。",
  UI_LyricMatchIdle: "尚未查找",
  UI_LyricMatchResultsStale: "分数线已更改，重新查找后更新匹配结果。",
  UI_LyricMatchAdmitReadout: "准入 {0}",
  UI_LyricMatchPreferredReadout: "优选 {0}",
  UI_LyricMatchEqualReadout: "同分 {0}",
  UI_LyricMatchPresetLoose: "宽松",
  UI_LyricMatchPresetBalanced: "均衡",
  UI_LyricMatchPresetStrict: "严格",
  UI_LyricMatchAdmitTitle: "准入分数线",
  UI_LyricMatchPreferredTitle: "优选分数线",
  UI_LyricMatchZoneReject: "拒绝",
  UI_LyricMatchZoneAdmit: "普通准入",
  UI_LyricMatchZonePreferred: "高置信优选",
  UI_LyricMatchZoneNone: "无（仅接受优选）",
  UI_LyricMatchCrossScriptCap: "跨语种上限 {0} 分",
  UI_LyricMatchEqualNotice: "两条线同为 {0} 分，仅自动接受高置信候选。跨语种歌手无法自动准入。",
  UI_Players: "播放器",
  UI_Enabled_6: "已启用 {0} / {1}",
  UI_Open: "打开",
  UI_Settings: "设置",
  UI_LyricSourcesEnabled: "{0} / {1} 已启用",
  UI_OnlineLyricSources: "在线歌词源",
  UI_PlayerToAdd: "将添加 {0}",
  UI_DetectedMediaSessions: "检测到的媒体会话",
  UI_DisplayName: "显示名称",
  UI_PreferLocalLyrics: "优先使用本地歌词",
  UI_LocalMusicFolders: "本地音乐目录",
  UI_LocalFolderCount: "{0} 个目录",
  UI_LocalFoldersOff: "已关闭，保留 {0} 个目录",
  UI_Undo: "撤销",
  UI_LocalFoldersRetainedWhenOff: "关闭上方开关后仍会保留目录列表。",
  UI_AddFolder: "添加文件夹",
  UI_RemoveFolder: "移除目录",
  UI_NoLocalFoldersAdded: "尚未添加本地音乐目录",
  UI_Browse: "浏览",
  UI_DisplayMode: "显示模式",
  UI_TaskbarEmbedded: "任务栏嵌入",
  UI_FloatingWindow: "悬浮窗",
  UI_RestoreModeDefaults: "还原当前模式默认",
  UI_ShowLyricWindow: "显示歌词窗口",
  UI_LyricTypography: "歌词排版",
  UI_BothDisplayModesShareLineCountAlignmentAndCover: "两种显示方式共用歌词行数、对齐方式和封面位置。",
  UI_LayoutAndTextStyle: "排版与文字样式",
  UI_CoverHiddenDimensionsInactive: "封面已隐藏 · 封面相关尺寸不生效",
  UI_TwoLines: "双行",
  UI_SingleLine: "单行",
  UI_Hide: "隐藏",
  UI_LeftAbove: "左侧 / 上方",
  UI_RightBelow: "右侧 / 下方",
  UI_TextStyle: "文字样式",
  UI_Font: "字体",
  UI_TextColor: "文字颜色",
  UI_TextShadow: "文字阴影",
  UI_FollowLyricBackground: "跟随背景自适应",
  UI_AutoDetect: "自动检测",
  UI_Custom: "自定义",
  UI_ChooseColor: "选择颜色",
  UI_Apply: "应用",
  UI_Displays: "显示器",
  UI_AllDisplays: "所有显示器",
  UI_SelectedDisplays: "指定显示器",
  UI_PrimaryDisplay: "主显示器",
  UI_SelectAtLeastOneAvailableActivationArea: "请至少保留一个可用的触发区域",
};

function setupHostMock(initialPage: string) {
  const sent: SentEnvelope[] = [];
  window.taskbarLyricsInitialPage = initialPage;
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
  return sent;
}

const neteaseExtensionProfile = {
  sourceApp: "Netease",
  settingsSourceId: "netease",
  capabilities: [
    { id: "openApp", settingKey: "neteaseOpenPlayerEnabled" },
    { id: "playbackQueue" },
    { id: "favorite", settingKey: "neteaseFavoriteShortcutEnabled", shortcut: {
      settingKey: "neteaseFavoriteShortcut", defaultValue: "Ctrl+Alt+L", hintKey: "UI_NeteaseFavoriteRequirement",
    } },
  ],
};

const dispatchPointer = (
  target: Element | Window,
  type: "pointerdown" | "pointermove" | "pointerup",
  clientX: number,
  pointerId = 7
) => {
  const ev = new MouseEvent(type, {
    bubbles: true,
    cancelable: true,
    button: 0,
    clientX,
    clientY: 160,
  });
  Object.defineProperty(ev, "pointerId", { value: pointerId });
  fireEvent(target, ev);
};

describe("shadcn/ui Settings Pages Integration", () => {
  afterEach(() => {
    cleanup();
    delete window.settingsApp;
    delete window.taskbarLyricsInitialPage;
    delete window.taskbarLyricsInitialUiLanguages;
    delete window.taskbarLyricsInitialUiLanguage;
  });

  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it("keeps update actions with release notes from a manual check through retry and verification", async () => {
    const sent = setupHostMock("about");
    const user = userEvent.setup();
    render(<App />);
    const receive = (payload: Record<string, unknown>) => act(() => {
      window.settingsApp?.receive({ version: 1, type: "updateStatus", payload });
    });
    const release = { version: "v2.5.0", url: "https://github.com/ANYNC/TaskbarLyrics/releases", hasUpdate: true, canDownload: true };
    const dialog = () => within(screen.getByRole("dialog", { name: "版本更新" }));
    await user.click(screen.getByRole("button", { name: "检查更新" }));
    expect(sent.at(-1)?.type).toBe("checkForUpdates");
    receive({ sequence: 1, state: "latest", hasUpdate: false });
    expect(screen.queryByRole("dialog")).toBeNull();
    await user.click(screen.getByRole("button", { name: "检查更新" }));
    receive({ ...release, sequence: 2, state: "available" });
    expect(dialog().getByText("正在加载更新日志…")).toBeVisible();
    receive({ ...release, sequence: 3, state: "available", releaseNotesHtml: "<p>Release text</p>", notesComplete: true });
    const body = dialog().getByRole("region");
    body.scrollTop = 80;
    fireEvent.scroll(body);
    await user.click(dialog().getByRole("button", { name: "下载并重启" }));
    expect(sent.at(-1)).toEqual({ version: 1, type: "downloadUpdate", payload: release.version });
    receive({ ...release, sequence: 4, state: "downloading", progressPercent: 54 });
    expect(dialog().getByRole("progressbar")).toHaveAttribute("aria-valuenow", "54");
    await user.click(dialog().getByRole("button", { name: "收起" }));
    expect(screen.getByRole("progressbar")).toHaveAttribute("aria-valuenow", "54");
    await user.click(screen.getByRole("button", { name: "查看更新说明" }));
    expect(dialog().getByRole("region").scrollTop).toBe(80);
    receive({ ...release, sequence: 5, state: "verifying" });
    expect(dialog().getByRole("progressbar")).toHaveAttribute("aria-valuenow", "100");
    expect(dialog().getByText("下载完成，正在校验更新包…")).toBeVisible();
    await user.click(dialog().getByRole("button", { name: "取消下载" }));
    expect(sent.at(-1)?.type).toBe("cancelUpdateDownload");
    receive({ ...release, sequence: 6, state: "canceled" });
    await user.click(dialog().getByRole("button", { name: "重试并重启" }));
    expect(sent.at(-1)?.type).toBe("downloadUpdate");
    receive({ ...release, sequence: 7, state: "error", reasonCode: "DownloadTimeout" });
    expect(dialog().getByText("下载超时，请重试。")).toBeVisible();
    await user.click(dialog().getByRole("button", { name: "稍后" }));
    receive({ ...release, sequence: 8, state: "available" });
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("opens a matching update from the notice or tray and keeps external actions separate", async () => {
    const sent = setupHostMock("general");
    const user = userEvent.setup();
    render(<App />);
    const receive = (type: string, payload: Record<string, unknown>) => act(() => {
      window.settingsApp?.receive({ version: 1, type, payload });
    });
    const url = "https://github.com/ANYNC/TaskbarLyrics/releases";
    receive("updateStatus", { state: "available", hasUpdate: true, version: "2.5.0", url, canDownload: false });
    expect(screen.queryByRole("dialog")).toBeNull();
    await user.click(screen.getByRole("button", { name: "查看更新说明" }));
    expect(document.getElementById("updateNotice")).toBeNull();
    const manual = within(screen.getByRole("dialog")).getByRole("button", { name: "打开发布页" });
    expect(manual.querySelector(".lucide-square-arrow-out-up-right")).not.toBeNull();
    await user.click(manual);
    expect(sent.at(-1)).toMatchObject({ type: "openExternalLink", payload: url });
    await user.keyboard("{Escape}");
    receive("navigate", { page: "about", updateVersion: "2.4.9" });
    expect(screen.queryByRole("dialog")).toBeNull();
    receive("navigate", { page: "about", updateVersion: "2.5.0" });
    expect(screen.getByRole("dialog")).toBeVisible();
    await user.keyboard("{Escape}");
    await user.click(screen.getByRole("button", { name: /问题反馈/ }));
    expect(sent.at(-1)).toMatchObject({ type: "openExternalLink", payload: "https://github.com/ANYNC/TaskbarLyrics/issues" });
    expect(document.querySelectorAll(".support-links .lucide-square-arrow-out-up-right")).toHaveLength(2);
  });

  it("keeps the narrow sidebar temporary and preserves the wide layout through resizing", async () => {
    setupHostMock("general");
    const user = userEvent.setup();
    const matchMedia = window.matchMedia.bind(window);
    const viewport = new EventTarget() as MediaQueryList;
    let narrow = true;
    Object.defineProperty(viewport, "matches", { get: () => narrow });
    vi.spyOn(window, "matchMedia").mockImplementation((query) =>
      query === "(width < 640px)" ? viewport : matchMedia(query)
    );
    const resize = (next: boolean) => act(() => {
      narrow = next;
      viewport.dispatchEvent(new Event("change"));
    });

    render(<App />);
    const sidebar = screen.getByRole("complementary", { name: "设置导航" });
    const rail = within(sidebar).getByRole("button", { name: "展开侧栏" });
    const sources = within(sidebar).getByRole("button", { name: "歌词来源" });
    expect(sidebar).toHaveAttribute("data-compact", "true");
    await user.click(rail);
    expect(rail).toHaveAttribute("aria-expanded", "true");
    act(() => sources.focus());
    await user.keyboard("{Escape}");
    expect(rail).toHaveFocus();
    expect(rail).toHaveAttribute("aria-expanded", "false");

    await user.keyboard("{Enter}");
    await user.click(sources);
    expect(sources).toHaveAttribute("aria-current", "page");
    expect(rail).toHaveAttribute("aria-expanded", "false");
    await user.click(rail);
    fireEvent.pointerDown(screen.getByRole("main"));
    expect(rail).toHaveAttribute("aria-expanded", "false");

    dispatchPointer(rail, "pointerdown", 64);
    dispatchPointer(window, "pointermove", 108);
    expect(sidebar).toHaveAttribute("data-dragging", "true");
    resize(false);
    expect(sidebar).not.toHaveAttribute("data-dragging");
    expect(sidebar.style.getPropertyValue("--sidebar-drag-width")).toBe("");
    expect(rail).toHaveAttribute("aria-expanded", "true");
    await user.click(rail);
    resize(true);
    await user.click(rail);
    expect(rail).toHaveAttribute("aria-expanded", "true");
    resize(false);
    expect(sidebar).toHaveAttribute("data-compact", "false");
    expect(rail).toHaveAttribute("aria-expanded", "false");
    resize(true);
    expect(rail).toHaveAttribute("aria-expanded", "false");
  });

  it("keeps navigation focus, removes sidebar restore and header trigger buttons, and supports rail click, keyboard, and drag", async () => {
    const sent = setupHostMock("general");
    const user = userEvent.setup();
    render(<App />);

    const sidebar = screen.getByRole("complementary", { name: "设置导航" });
    expect(within(sidebar).queryByRole("button", { name: "恢复默认" })).not.toBeInTheDocument();
    expect(document.querySelector("[data-sidebar-trigger]")).toBeNull();

    const rail = within(sidebar).getByRole("button", { name: "收起侧栏" });
    const sources = within(sidebar).getByRole("button", { name: "歌词来源" });
    const sourcesLabel = within(sources).getByText("歌词来源");

    act(() => sources.focus());
    expect(sources).not.toHaveAttribute("aria-describedby");
    fireEvent.click(rail);
    expect(rail).toHaveAccessibleName("展开侧栏");
    expect(rail).toHaveAttribute("aria-expanded", "false");
    expect(sidebar).toHaveAttribute("data-collapsed", "true");
    expect(sources).toHaveFocus();
    expect(sourcesLabel).toBeInTheDocument();

    await user.tab({ shift: true });
    await user.tab();
    expect(sources).toHaveFocus();
    expect(await screen.findByRole("tooltip")).toHaveTextContent("歌词来源");
    await user.keyboard("{Enter}");
    expect(sources).toHaveAttribute("aria-current", "page");
    expect(sent).toContainEqual({ version: 1, type: "settingsPageChanged", payload: "sources" });

    act(() => rail.focus());
    await user.keyboard("{Enter}{Enter}{Enter}");
    expect(rail).toHaveFocus();
    expect(rail).toHaveAccessibleName("收起侧栏");
    expect(rail).toHaveAttribute("aria-expanded", "true");
    expect(within(sidebar).getByRole("button", { name: "歌词来源" })).toBe(sources);
    expect(sources).not.toHaveAttribute("aria-describedby");

    // Short drag below snap threshold snaps back to expanded
    dispatchPointer(rail, "pointerdown", 220, 7);
    dispatchPointer(window, "pointermove", 196, 7);
    expect(sidebar).toHaveAttribute("data-dragging", "true");
    dispatchPointer(window, "pointerup", 196, 7);
    expect(sidebar).not.toHaveAttribute("data-dragging");
    expect(sidebar).toHaveAttribute("data-collapsed", "false");

    // Drag left past snap threshold collapses sidebar and suppresses synthetic click
    dispatchPointer(rail, "pointerdown", 220, 8);
    dispatchPointer(window, "pointermove", 140, 8);
    dispatchPointer(window, "pointerup", 140, 8);
    fireEvent.click(rail);
    expect(sidebar).toHaveAttribute("data-collapsed", "true");
    expect(rail).toHaveAttribute("aria-expanded", "false");

    // Drag right past snap threshold expands sidebar again
    dispatchPointer(rail, "pointerdown", 64, 9);
    dispatchPointer(window, "pointermove", 150, 9);
    dispatchPointer(window, "pointerup", 150, 9);
    expect(sidebar).toHaveAttribute("data-collapsed", "false");
    expect(rail).toHaveAttribute("aria-expanded", "true");
  });

  it("handles General, Advanced, and About update state machine", async () => {
    const sent = setupHostMock("general");
    window.taskbarLyricsInitialUiLanguages = [
      { value: "", name: "自动检测" },
      { value: "Zh-CN", name: "简体中文" },
      { value: "EN", name: "English" },
    ];
    window.taskbarLyricsInitialUiLanguage = "EN";
    const user = userEvent.setup();
    render(<App />);

    // Before settingsState arrives (e.g. immediately after language reload), the row stays visible with the selected language
    const initialLanguageTrigger = screen.getByRole("combobox", { name: "语言" });
    expect(initialLanguageTrigger).toHaveTextContent("English");

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            appVersion: "2.4.0",
            repositoryUrl: "https://github.com/ANYNC/TaskbarLyrics",
            startWithWindows: false,
            toolWindowTheme: "System",
            uiLanguage: "",
            spectrumAudioAccessGranted: false,
            spectrumDisplayMode: "Disabled",
          },
          uiLanguages: [
            { value: "", name: "自动检测" },
            { value: "Zh-CN", name: "简体中文" },
            { value: "EN", name: "English" },
          ],
        },
      });
    });

    // Empty-string Auto-detect value renders its localized label instead of placeholder
    const languageTrigger = screen.getByRole("combobox", { name: "语言" });
    expect(languageTrigger).toHaveTextContent("自动检测");
    await user.click(languageTrigger);
    await user.click(screen.getByRole("option", { name: "English" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "uiLanguage", value: "EN" },
    });
    expect(languageTrigger).toHaveTextContent("English");

    await user.click(languageTrigger);
    await user.click(screen.getByRole("option", { name: "自动检测" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "uiLanguage", value: "" },
    });
    expect(languageTrigger).toHaveTextContent("自动检测");

    // Host omitting uiLanguages hides the language row
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            appVersion: "2.4.0",
            repositoryUrl: "https://github.com/ANYNC/TaskbarLyrics",
            startWithWindows: false,
            toolWindowTheme: "System",
            uiLanguage: "",
            spectrumAudioAccessGranted: false,
            spectrumDisplayMode: "Disabled",
          },
        },
      });
    });
    expect(screen.queryByRole("combobox", { name: "语言" })).not.toBeInTheDocument();

    // General: toggle startWithWindows & switch theme
    expect(screen.getByRole("switch", { name: "开机自启动" })).toHaveAccessibleDescription(
      TEST_STRINGS.UI_StartWithWindowsDescription
    );
    await user.click(screen.getByRole("switch", { name: "开机自启动" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "startWithWindows", value: true },
    });

    await user.click(screen.getByRole("radio", { name: "深色" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "toolWindowTheme", value: "Dark" },
    });

    // Navigate to Advanced: spectrum tuning disabled until granted+enabled; Clear Cache opens Dialog
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "navigate",
        payload: { page: "advanced" },
      });
    });
    expect(screen.getByRole("region", { name: "诊断工具" })).toContainElement(
      screen.getByRole("button", { name: "打开调优" })
    );
    expect(screen.getByRole("region", { name: "数据维护" })).toContainElement(
      screen.getByRole("button", { name: "清除缓存" })
    );
    expect(screen.getByRole("button", { name: "打开调优" })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "打开监控" }));
    expect(sent.at(-1)?.type).toBe("openSmtcMonitor");

    expect(screen.getByText(TEST_STRINGS.UI_ClearCacheSummary)).toBeInTheDocument();
    expect(screen.getByText(TEST_STRINGS.UI_ResetDefaultsSummary)).toBeInTheDocument();
    const clearButton = screen.getByRole("button", { name: "清除缓存" });
    await user.click(clearButton);
    const clearDialog = screen.getByRole("dialog", { name: TEST_STRINGS.UI_ClearLyricAndCoverCache });
    expect(clearDialog).toHaveTextContent(TEST_STRINGS.UI_ClearCacheImpact);
    expect(clearDialog).toHaveTextContent(TEST_STRINGS.UI_ClearCacheNote);
    await user.click(within(clearDialog).getByRole("button", { name: "取消" }));
    await waitFor(() => expect(clearButton).toHaveFocus());
    expect(sent.some(({ type }) => type === "clearCache")).toBe(false);
    await user.click(clearButton);
    const reopened = screen.getByRole("dialog");
    await user.click(within(reopened).getByRole("button", { name: "清除缓存" }));
    expect(sent.at(-1)?.type).toBe("clearCache");

    const restoreButton = screen.getByRole("button", { name: "恢复默认" });
    await user.click(restoreButton);
    await user.keyboard("{Escape}");
    await waitFor(() => expect(restoreButton).toHaveFocus());
    expect(sent.some(({ type }) => type === "resetDefaults")).toBe(false);
    await user.click(restoreButton);
    const restoreDialog = screen.getByRole("dialog");
    expect(restoreDialog).toHaveTextContent("恢复默认设置？");
    expect(restoreDialog).toHaveTextContent(TEST_STRINGS.UI_ResetDefaultsImpact);
    expect(restoreDialog).toHaveTextContent(TEST_STRINGS.UI_ResetDefaultsNote);
    await user.click(within(restoreDialog).getByRole("button", { name: "恢复默认" }));
    expect(sent.at(-1)?.type).toBe("resetDefaults");

    // Navigate to About & receive available update
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "navigate",
        payload: { page: "about" },
      });
    });
    const logos = document.querySelectorAll('img[src="/Assets/AppIcon/TaskbarLyrics.ico"]');
    expect(logos).toHaveLength(2);
    for (const logo of logos) {
      expect(logo).not.toHaveAttribute("srcset");
      expect(logo.closest("picture")?.querySelector("source")).toBeFalsy();
    }
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "updateStatus",
        payload: {
          sequence: 1,
          state: "available",
          version: "2.5.0",
          hasUpdate: true,
          canDownload: true,
          message: "发现新版本 2.5.0",
          releaseNotes: "## What's New\n- shadcn/ui settings",
          releaseNotesHtml: "<h2>What's New</h2><ul><li>shadcn/ui settings</li></ul>",
          notesComplete: true,
          isCumulativeUpdate: true,
          url: "https://github.com/ANYNC/TaskbarLyrics/releases",
        },
      });
    });

    expect(screen.getByText("v2.4.0")).toBeInTheDocument();
    const notesButton = screen.getByRole("button", { name: "查看更新说明" });
    await user.click(notesButton);
    const notesDialog = screen.getByRole("dialog", { name: "版本更新" });
    expect(notesDialog).toHaveAccessibleDescription("v2.4.0 → v2.5.0");
    expect(notesDialog).toHaveFocus();
    expect(within(notesDialog).getByRole("region", { name: "更新日志" })).toHaveTextContent("shadcn/ui settings");
    await user.keyboard("{Escape}");
    await waitFor(() => expect(notesButton).toHaveFocus());
    expect(within(document.getElementById("aboutUpdateSection")!).getByRole("button", { name: "下载并重启" })).toBeEnabled();

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "updateStatus",
        payload: { sequence: 2, state: "error", reasonCode: "DownloadTimeout", hasUpdate: true, canDownload: true },
      });
    });
    expect(screen.getByText("下载超时，请重试。")).toBeVisible();
    expect(screen.getByRole("button", { name: "手动下载" })).toBeEnabled();
  });

  it.each([
    ["occupied", "已被占用", "已被系统或其他应用占用"],
    ["duplicate", "快捷键重复", "与其他快捷键重复"],
  ])("shows the full %s reason and restores it after cancelling recording", async (status, label, detail) => {
    const sent = setupHostMock("shortcuts");
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            enableGlobalMediaHotkeys: true,
            mediaPlayPauseHotkey: "Ctrl+Alt+P",
            hotkeyToggleLyricsVisibility: "Alt+Shift+D",
            mediaHotkeys: [
              {
                action: "PlayPause",
                settingKey: "mediaPlayPauseHotkey",
                enabledSettingKey: "mediaPlayPauseHotkeyEnabled",
                statusKey: "playPause",
                displayName: "播放 / 暂停",
                isEnabled: true,
              },
              {
                action: "ToggleLyricsVisibility",
                settingKey: "hotkeyToggleLyricsVisibility",
                enabledSettingKey: "hotkeyToggleLyricsVisibilityEnabled",
                statusKey: "toggleLyrics",
                displayName: "显示 / 隐藏歌词",
                isEnabled: true,
              },
            ],
            mediaHotkeyStatuses: { playPause: status, toggleLyrics: "registered" },
          },
        },
      });
    });

    expect(screen.getByText("播放控制")).toBeInTheDocument();
    expect(screen.getByText("歌词与显示")).toBeInTheDocument();
    const warning = screen.getByText(label).closest("output");
    expect(warning).toHaveAttribute("title", detail);
    expect(warning).toHaveAccessibleName(detail);
    const registered = screen.getByText("已注册").closest("output");
    expect(warning).toHaveAttribute("data-state", "warning");
    expect(registered).toHaveAttribute("data-state", "ready");
    expect(warning?.querySelector('[aria-hidden="true"]')).toBeInTheDocument();
    expect(registered?.querySelector('[aria-hidden="true"]')).toBeInTheDocument();

    const recorder = screen.getByRole("button", { name: "录制播放 / 暂停快捷键" });
    await user.click(recorder);
    expect(recorder).toHaveTextContent("请按下组合键...");

    expect(warning).toHaveTextContent("Esc 取消");
    expect(warning).not.toHaveAttribute("title");
    fireEvent.keyDown(window, { key: "Escape" });
    expect(warning).toHaveTextContent(label);
    expect(warning).toHaveAttribute("title", detail);

    await user.click(screen.getByRole("button", { name: "清除播放 / 暂停快捷键" }));
    expect(recorder).toHaveTextContent("点击录制");
    expect(warning).toHaveTextContent("未设置");
    await user.click(recorder);
    fireEvent.keyDown(window, { key: "k", ctrlKey: true, shiftKey: true });
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "mediaPlayPauseHotkey", value: "Ctrl+Shift+K" },
    });

    await user.click(screen.getByRole("button", { name: "还原播放 / 暂停默认快捷键" }));
    expect(sent.at(-1)).toMatchObject({
      type: "resetMediaHotkey",
      payload: "PlayPause",
    });

    // Turning a hotkey off then back on enters silent pending state without flashing warning "未注册"
    const rowSwitch = screen.getByRole("switch", { name: "启用播放 / 暂停快捷键" });
    await user.click(rowSwitch);
    await user.click(rowSwitch);
    expect(document.querySelector('[data-state="warning"]')).toBeNull();

    const master = screen.getByRole("switch", { name: "启用全局快捷键" });
    await user.click(master);
    expect(screen.getAllByText("已暂停")).toHaveLength(2);
    expect(rowSwitch).toBeChecked();
    await user.click(rowSwitch);
    expect(screen.getAllByText("已暂停")).toHaveLength(1);
    expect(rowSwitch.parentElement?.querySelector("output")).toHaveTextContent("已关闭");
  });

  it("keeps player offset on reset and clears unfinished edits when switching tracks", async () => {
    const sent = setupHostMock("trackOffsets");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: {} } });
    });
    const play = (title: string, lyricSourceReady = true) => {
      act(() => {
        window.settingsApp?.receive({
          version: 1,
          type: "currentTrackOffset",
          payload: {
            title, artist: "Starship", durationSeconds: 270, sourceApp: "Netease",
            lyricSource: "QQMusic", lyricSourceReady,
            playerOffsetMilliseconds: 100, trackOffsetMilliseconds: -200, effectiveOffsetMilliseconds: -100,
          },
        });
      });
    };
    const input = () => screen.getByRole("spinbutton", { name: "当前歌曲单曲偏移毫秒" });
    expect(screen.getByText("UI_WaitingForPlayback")).toBeInTheDocument();
    play("First", false);
    expect(screen.getByText("UI_SearchingForLyrics_7")).toBeInTheDocument();
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
    play("First");
    expect(screen.getAllByText("QQ 音乐 (c.y.qq.com)")).toHaveLength(1);
    expect(screen.getByText("延后 100 ms")).toBeInTheDocument();
    await user.clear(input());
    await user.type(input(), "420");
    play("Second");
    expect(input()).toHaveValue(-200);
    expect(sent.some((m) => m.type === "setCurrentTrackOffset")).toBe(false);

    const advance = screen.getByRole("button", { name: "当前歌曲歌词提前 100 毫秒" });
    expect(advance).toHaveTextContent("提前");
    expect(screen.getByRole("button", { name: "当前歌曲歌词延后 100 毫秒" })).toHaveTextContent("延后");
    await user.click(advance);
    expect(input()).toHaveValue(-100);
    expect(screen.getByText("同步")).toHaveAttribute("aria-live", "polite");
    const reset = screen.getByRole("button", { name: "重置为 0" });
    expect(advance).toAppearBefore(reset);
    expect(within(reset.parentElement!).queryByText("单曲偏移")).toBeNull();
    await user.click(reset);
    expect(reset).toBeDisabled();
    expect(input()).toHaveValue(0);
    expect(screen.getAllByText("提前 100 ms")).toHaveLength(2);
    expect(sent.filter((m) => m.type === "setCurrentTrackOffset").map((m) => m.payload)).toEqual([-100, 0]);
  });

  it("edits saved offsets by source and shows pagination only for multiple pages", async () => {
    const sent = setupHostMock("trackOffsets");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: {} } });
    });

    const key = {
      normalizedTitle: "iron", normalizedArtist: "woodkid", normalizedLyricSource: "qqmusic",
      durationBucketSeconds: 230,
    };
    const showEntries = (pageCount: number) => {
      const query = [...sent].reverse().find((message) => message.type === "queryTrackOffsets");
      act(() => {
        window.settingsApp?.receive({
          version: 1,
          type: "trackOffsetEntries",
          payload: {
            requestId: (query?.payload as { requestId: number }).requestId,
            page: 1, pageCount, totalCount: pageCount === 1 ? 1 : 12, unfilteredCount: 12, lyricSources: ["QQMusic"],
            entries: [{
              key, title: "Iron", artist: "Woodkid", lyricSource: "QQMusic", sourceApp: "Netease",
              durationSeconds: 230, offsetMilliseconds: -200,
            }],
          },
        });
      });
    };

    showEntries(1);
    const pagination = () => screen.queryByRole("navigation", { name: "UI_ConfiguredTracksPagination" });
    expect(pagination()).not.toBeInTheDocument();
    const adjust = screen.getByRole("button", { name: /UI_Adjust Iron/ });
    await user.click(adjust);
    expect(adjust).toHaveAttribute("aria-expanded", "true");
    const advance = screen.getByRole("button", { name: "UI_AdvanceLyricsBy100Milliseconds" });
    expect(advance).toHaveTextContent("提前");
    await user.click(advance);
    expect(sent.at(-1)).toMatchObject({ type: "setStoredTrackOffset", payload: { key, offsetMilliseconds: -100 } });
    expect(screen.getByRole("spinbutton", { name: /Iron/ })).toHaveValue(-100);

    await user.click(screen.getByRole("button", { name: /UI_Delete Iron/ }));
    const dialog = screen.getByRole("dialog");
    expect(dialog).toHaveTextContent("Iron");
    expect(dialog).toHaveTextContent("Woodkid · QQ 音乐");
    expect(dialog).toHaveTextContent("延后 100 ms");
    await user.click(within(dialog).getByRole("button", { name: "取消" }));
    showEntries(2);
    expect(pagination()).toHaveTextContent("1 / 2");
  });

  it("keeps player guidance in sync with filtering and opens sources without enabling a disabled player", async () => {
    const sent = setupHostMock("gettingStarted");
    const user = userEvent.setup();
    render(<App />);
    expect(sent).toContainEqual({ version: 1, type: "settingsPageChanged", payload: "gettingStarted" });
    act(() => {
      window.settingsApp?.receive({
        version: 1, type: "settingsState", payload: { settings: { enableKugou: false } },
      });
    });
    const search = screen.getByRole("searchbox", { name: "搜索播放器" });
    await user.type(search, "unknown-player");
    expect(screen.getByRole("radio", { name: "其他播放器" })).toBeChecked();
    expect(screen.getByRole("heading", { name: "其他播放器" })).toBeVisible();
    await user.click(screen.getByRole("button", { name: "UI_GuideClearSearch" }));
    expect(search).toHaveFocus();
    await user.type(search, "ku gou{ArrowDown}");
    expect(screen.getByRole("radio", { name: "酷狗音乐" })).toHaveFocus();
    await user.keyboard("{Escape}");
    expect(search).toHaveValue("");
    expect(search).toHaveFocus();
    expect(screen.getByRole("radio", { name: "酷狗音乐" })).toBeChecked();
    await user.click(screen.getByRole("button", { name: "UI_GuideOpenSources" }));
    expect(screen.queryByRole("searchbox", { name: "搜索播放器" })).toBeNull();
    expect(sent.some((m) => m.type === "showLyricsWindow" || m.type === "update")).toBe(false);
  });

  it("renders GettingStartedPage, TrackOffsetsPage, and LyricDiagnosticsPage workflows", async () => {
    const sent = setupHostMock("gettingStarted");
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: { settings: { enableNetease: true, enableQQMusic: true, enableKugou: false } },
      });
    });

    // GettingStarted: default NetEase (setup) exposes both guide & Show Lyrics; Other player exposes Open Monitor; QQ filter works
    expect(screen.getByRole("button", { name: "查看配置指南" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "显示歌词" })).toBeInTheDocument();
    const playerSearch = screen.getByRole("searchbox", { name: "搜索播放器" });
    await user.type(playerSearch, "qq");
    expect(screen.getByRole("radio", { name: "QQ 音乐" })).toHaveAttribute("tabindex", "0");
    expect(screen.getByRole("heading", { name: "QQ 音乐" })).toBeVisible();
    await user.clear(playerSearch);
    expect(screen.getByRole("heading", { name: "网易云音乐" })).toBeVisible();
    await user.click(screen.getByRole("radio", { name: "酷狗音乐" }));
    expect(screen.getByText("UI_EnableKugouSystemPlaybackControls")).toBeInTheDocument();
    expect(screen.getByText("UI_GuideKugouExtensions")).toBeInTheDocument();
    const kugouGuide = screen.getByRole("heading", { name: "酷狗音乐" }).closest<HTMLElement>("[data-support-level]")!;
    expect(within(kugouGuide).getByText("UI_GuideSourceOff")).toBeVisible();
    expect(screen.queryByRole("button", { name: "显示歌词" })).toBeNull();
    expect(screen.getByRole("button", { name: "UI_GuideOpenSources" })).toBeEnabled();

    const other = screen.getByRole("radio", { name: "其他播放器" });
    const scroll = vi.fn();
    other.scrollIntoView = scroll;
    await user.keyboard("{End}");
    expect(other).toHaveFocus();
    expect(other).toBeChecked();
    expect(scroll).toHaveBeenCalledWith(expect.objectContaining({ block: "nearest" }));
    await user.click(screen.getByRole("button", { name: "打开监控" }));
    expect(sent.at(-1)?.type).toBe("openSmtcMonitor");

    await user.type(screen.getByRole("searchbox", { name: "搜索播放器" }), "qq");
    await user.click(screen.getByRole("radio", { name: "QQ 音乐" }));
    expect(screen.getByText("UI_GuideQQExtensions")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "显示歌词" }));
    expect(sent.some((m) => m.type === "showLyricsWindow")).toBe(true);

    // TrackOffsets: receive current track + list and commit offset
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "navigate",
        payload: { page: "trackOffsets", focusCurrentTrack: true },
      });
    });

    const queryMsg = [...sent].reverse().find((m) => m.type === "queryTrackOffsets");
    const reqId = (queryMsg?.payload as { requestId: number })?.requestId ?? 1;

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "currentTrackOffset",
        payload: {
          title: "晴天",
          artist: "周杰伦",
          durationSeconds: 269,
          sourceApp: "QQMusic",
          lyricSource: "QQMusic",
          lyricSourceReady: true,
          playerOffsetMilliseconds: 100,
          trackOffsetMilliseconds: 200,
          effectiveOffsetMilliseconds: 300,
        },
      });
      window.settingsApp?.receive({
        version: 1,
        type: "trackOffsetEntries",
        payload: {
          requestId: reqId,
          page: 1,
          pageCount: 1,
          totalCount: 1,
          unfilteredCount: 1,
          lyricSources: ["QQMusic"],
          entries: [
            {
              key: {
                normalizedTitle: "晴天",
                normalizedArtist: "周杰伦",
                normalizedLyricSource: "qqmusic",
                durationBucketSeconds: 270,
              },
              title: "晴天",
              artist: "周杰伦",
              sourceApp: "QQMusic",
              lyricSource: "QQMusic",
              durationSeconds: 269,
              offsetMilliseconds: 200,
              updatedAtUtc: "2026-11-25T08:00:00Z",
            },
          ],
        },
      });
    });

    await user.click(screen.getByRole("button", { name: "重置为 0" }));
    expect(sent.at(-1)).toMatchObject({
      type: "setCurrentTrackOffset",
      payload: 0,
    });

    const remove = screen.getByRole("button", { name: /UI_Delete 晴天/ });
    await user.click(remove);
    await user.click(screen.getByRole("button", { name: "取消" }));
    await waitFor(() => expect(remove).toHaveFocus());
    await user.click(remove);
    await user.click(screen.getByRole("button", { name: "UI_DeleteOffset" }));
    await waitFor(() => expect(screen.getByRole("searchbox")).toHaveFocus());

    // LyricDiagnostics: run search and apply candidate
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "navigate",
        payload: { page: "lyricDiagnostics" },
      });
    });

    await user.click(screen.getByRole("button", { name: "查找歌词" }));
    expect(sent.at(-1)?.type).toBe("runLyricDiagnostics");

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsState",
        payload: {
          status: "success",
          report: {
            effectiveTrack: { title: "晴天", artist: "周杰伦", sourceApp: "QQMusic" },
            providers: [
              {
                providerId: "QQMusic",
                state: "Succeeded",
                selected: true,
                candidates: [
                  {
                    candidateId: "cand-1",
                    title: "晴天",
                    artists: ["周杰伦"],
                    isAdmitted: true,
                    score: 98,
                  },
                ],
              },
            ],
            selection: { providerId: "QQMusic", candidateId: "cand-1", lineCount: 42 },
          },
        },
      });
    });

    await user.click(screen.getByRole("button", { name: "使用并记住" }));
    expect(sent.at(-1)).toMatchObject({
      type: "applyLyricDiagnosticCandidate",
      payload: { providerId: "QQMusic", candidateId: "cand-1", mode: "remember" },
    });
  });

  it("shows only host-declared support for a second player's extensions", async () => {
    setupHostMock("sources");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: {
        settings: { enableSpotify: true },
        playerExtensionProfiles: [{ sourceApp: "Spotify", settingsSourceId: "spotify", capabilities: [
          { id: "openApp" }, { id: "playbackQueue" }, { id: "unknown" },
        ] }],
      } });
    });
    const spotify = document.querySelector('[data-player-card="spotify"]') as HTMLElement;
    expect(spotify.querySelector("[data-player-extensions-badge]")).not.toBeNull();
    expect(document.querySelector('[data-player-card="netease"] [data-player-extensions-badge]')).toBeNull();
    await user.click(within(spotify).getAllByRole("button")[1]);
    const extensions = within(screen.getByRole("dialog")).getByRole("region", { name: "UI_PlayerExtensions" });
    expect(extensions.querySelector('[data-extension-capability="openApp"]')).toHaveAttribute("data-supported", "true");
    expect(extensions.querySelector('[data-extension-capability="favorite"]')).toHaveAttribute("data-supported", "false");
    expect(extensions.querySelector("[data-hotkey-binding]")).toBeNull();
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: {
        settings: { enableSpotify: true, otherFavoriteBinding: "Ctrl+Alt+G" },
        playerExtensionProfiles: [{ sourceApp: "Spotify", settingsSourceId: "spotify", capabilities: [
          { id: "favorite", shortcut: {
            settingKey: "otherFavoriteBinding", defaultValue: "Ctrl+Alt+S", hintKey: "UI_PlayerFavoriteBinding",
          } },
        ] }],
      } });
    });
    expect(extensions.querySelector('[data-hotkey-binding="otherFavoriteBinding"]')).toHaveTextContent("Ctrl+Alt+G");
  });

  it.each([
    { sourceApp: "Kugou", sourceId: "kugou", enableKey: "enableKugou", settingKey: "kugouFavoriteShortcut", defaultValue: "Ctrl+Alt+L", hintKey: "UI_KugouFavoriteRequirement" },
    { sourceApp: "QQMusic", sourceId: "qqmusic", enableKey: "enableQQMusic", settingKey: "qqMusicFavoriteShortcut", defaultValue: "Ctrl+Alt+V", hintKey: "UI_QqMusicFavoriteRequirement" },
  ])("shows $sourceApp extension capabilities and its shortcut from host navigation", async ({ sourceApp, sourceId, enableKey, settingKey, defaultValue, hintKey }) => {
    setupHostMock("general");
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: {
        settings: { [enableKey]: true, [settingKey]: "Ctrl+Alt+K" },
        playerExtensionProfiles: [{ sourceApp, settingsSourceId: sourceId, capabilities: [
          { id: "openApp" },
          ...(sourceApp === "QQMusic" ? [{ id: "playbackQueue" }] : []),
          { id: "favorite", shortcut: { settingKey, defaultValue, hintKey, addOnly: true } },
        ] }],
      } });
      window.settingsApp?.receive({
        version: 1, type: "navigate", payload: { page: "sources", playerSourceId: sourceId },
      });
    });

    const extensions = within(await screen.findByRole("dialog")).getByRole("region", { name: "UI_PlayerExtensions" });
    expect(extensions.querySelector('[data-extension-capability="openApp"]')).toHaveAttribute("data-supported", "true");
    const playbackQueueTile = extensions.querySelector('[data-extension-capability="playbackQueue"]');
    expect(playbackQueueTile).toHaveAttribute("data-supported", String(sourceApp === "QQMusic"));
    expect(playbackQueueTile).toHaveTextContent(sourceApp === "QQMusic" ? "UI_CapabilitySupported" : "UI_CapabilityUnsupported");
    const favoriteTile = extensions.querySelector('[data-extension-capability="favorite"]');
    expect(favoriteTile).toHaveAttribute("data-supported", "true");
    expect(favoriteTile).toHaveTextContent("UI_FavoriteAddOnly");
    expect(extensions.querySelector(`[data-hotkey-binding="${settingKey}"]`)).toHaveTextContent("Ctrl+Alt+K");
    expect(extensions.querySelector("[title]")).toBeNull();
    expect(within(extensions).getByText(hintKey)).toBeInTheDocument();
  });

  it("checks NetEase plugins from the guide and only installs after an explicit request", async () => {
    const sent = setupHostMock("gettingStarted");
    const user = userEvent.setup();
    render(<App />);
    act(() => window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: { enableNetease: true } } }));
    await user.click(screen.getByRole("button", { name: "UI_PluginCheck" }));
    expect(sent.at(-1)).toEqual({ version: 1, type: "checkNeteasePlugins", payload: {} });
    const missingFramework: {
      client: string | null;
      framework: string | null;
      infLink: string | null;
      queue: string | null;
      unverified: boolean;
      canInstall: boolean;
      queueOnline: boolean;
    } = { client: "3.1.46", framework: null, infLink: null, queue: null, unverified: false, canInstall: true, queueOnline: false };
    const report = (stage: string, busy: boolean, env: typeof missingFramework | null = missingFramework) => act(() => window.settingsApp?.receive({
      version: 1, type: "neteasePlugins", payload: { stage, busy, environment: env, messageKey: stage === "waiting" ? "UI_PluginWaiting" : "UI_PluginPartial" },
    }));
    report("checked", false);
    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByRole("button", { name: "查看配置指南" })).not.toHaveFocus();
    expect(within(dialog).getByText("UI_PluginWarning")).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem")).toHaveLength(4);
    expect(sent.some(m => m.type === "installNeteasePlugins")).toBe(false);
    // Re-checking or failing with environment: null keeps the last component list visible.
    report("checking", true, null);
    expect(within(dialog).getByText("3.1.46")).toBeInTheDocument();
    report("checked", false, { ...missingFramework, framework: "1.3.4" });
    expect(within(dialog).getByRole("button", { name: "UI_PluginFill" })).toBeInTheDocument();
    report("checked", false, missingFramework);
    await user.click(within(dialog).getByRole("button", { name: "UI_PluginFillWithInstaller" }));
    expect(sent.at(-1)).toEqual({ version: 1, type: "installNeteasePlugins", payload: {} });
    report("waiting", true);
    expect(within(dialog).getByText("UI_PluginWaiting")).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "取消" }));
    expect(sent.at(-1)?.type).toBe("cancelNeteasePlugins");
    const stopping = within(dialog).getByRole("button", { name: "UI_PluginCancelling" });
    expect(stopping).toBeDisabled();
    report("cancelled", false);
    await user.keyboard("{Escape}");
    act(() => window.settingsApp?.receive({version: 1, type: "navigate", payload: { page: "sources", managePlugins: true }}));
    expect(await screen.findByRole("dialog")).toBeInTheDocument();
  });

  it("refreshes inline status without forcing the dialog open on toggle and restores focus after closing", async () => {
    const sent = setupHostMock("sources");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: { enableNetease: false } } });
      window.settingsApp?.receive({ version: 1, type: "navigate", payload: { page: "sources", playerSourceId: "netease" } });
    });
    const sheet = await screen.findByRole("dialog");
    expect(sent.some(m => m.type === "previewNeteasePlugins")).toBe(true);
    expect(sent.some(m => m.type === "checkNeteasePlugins")).toBe(false);
    const previewCount = sent.filter(m => m.type === "previewNeteasePlugins").length;
    await user.click(within(sheet).getByRole("switch", { name: "UI_EnablePlayerRecognition" }));
    expect(sent.filter(m => m.type === "previewNeteasePlugins").length).toBe(previewCount + 1);
    expect(sent.some(m => m.type === "checkNeteasePlugins")).toBe(false);
    expect(screen.queryByRole("dialog", { name: /UI_PluginManage/ })).not.toBeInTheDocument();

    const entry = within(sheet).getByRole("region", { name: "UI_PluginCardTitle" });
    expect(within(entry).getByRole("status")).toBeInTheDocument();
    const trigger = within(entry).getByRole("button", { name: "UI_PluginManage" });
    await user.click(trigger);
    expect(sent.at(-1)?.type).toBe("checkNeteasePlugins");
    const pluginDialog = await screen.findByRole("dialog", { name: /UI_PluginManage/ });
    // While the dialog is open, only its status bar carries role="status" for plugins.
    expect(within(pluginDialog).getByRole("status")).toBeInTheDocument();
    expect(within(entry).queryByRole("status")).not.toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog", { name: /UI_PluginManage/ })).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
    expect(sent.some(m => m.type === "installNeteasePlugins")).toBe(false);
  });

  it("opens the NetEase player card from host navigation and handles a second request", async () => {
    setupHostMock("general");
    const user = userEvent.setup();
    render(<App />);
    const navigate = () => window.settingsApp?.receive({
      version: 1, type: "navigate", payload: { page: "sources", playerSourceId: "netease" },
    });
    act(navigate);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: { enableNetease: true, showPlayerExtensions: false }, playerExtensionProfiles: [neteaseExtensionProfile] } });
    });
    expect(within(await screen.findByRole("dialog")).getByRole("region", { name: "UI_PlayerExtensions" })).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    act(navigate);
    expect(within(await screen.findByRole("dialog")).getByRole("region", { name: "UI_PlayerExtensions" })).toBeInTheDocument();
  });

  it("configures the favorite shortcut from the NetEase player sheet", async () => {
    const sent = setupHostMock("sources");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({ version: 1, type: "settingsState", payload: { settings: { enableNetease: true, showPlayerExtensions: false }, playerExtensionProfiles: [neteaseExtensionProfile] } });
    });
    const card = document.querySelector('[data-player-card="netease"]') as HTMLElement;
    expect(card.querySelector("[data-player-extensions-badge]")).not.toBeNull();
    await user.click(within(card).getAllByRole("button")[1]);
    const sheet = screen.getByRole("dialog");
    const extensions = within(sheet).getByRole("region", { name: "UI_PlayerExtensions" });
    expect(extensions).toHaveClass("shrink-0");
    const providers = within(sheet).getByRole("region", { name: "在线歌词源" });
    expect(within(providers).getByText("UI_NeteaseLyricSourceNotice")).toBeVisible();
    expect(within(sheet).getByRole("spinbutton")).toAppearBefore(providers);
    expect(providers).toAppearBefore(extensions);
    expect(within(sheet).queryByRole("switch", { name: "UI_NeteaseMemoryPlayback" })).not.toBeInTheDocument();
    expect(within(extensions).getByRole("button", { name: "UI_GoToEnable" })).toBeInTheDocument();
    expect(within(extensions).queryAllByRole("switch")).toHaveLength(0);
    const capabilityTiles = extensions.querySelectorAll('[data-extension-capability]');
    expect(capabilityTiles).toHaveLength(3);
    capabilityTiles.forEach((tile) => expect(tile).toHaveAttribute("data-supported", "true"));
    const recorder = extensions.querySelector('[data-hotkey-binding="neteaseFavoriteShortcut"]') as HTMLElement;
    expect(recorder).toHaveTextContent("Ctrl+Alt+L");
    expect(recorder).toHaveAttribute("aria-label", "录制UI_PlayerFavoriteBinding");
    expect(recorder).not.toHaveAttribute("title");
    await user.click(recorder);
    await user.keyboard("{Control>}{Shift>}k{/Shift}{/Control}");
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "neteaseFavoriteShortcut", value: "Ctrl+Shift+K" } });
    await user.click(within(extensions).getByRole("button", { name: "UI_PlayerFavoriteEditBinding" }));
    const typed = within(extensions).getByRole("textbox", { name: "UI_PlayerFavoriteBinding" });
    await user.clear(typed);
    await user.type(typed, "Win+M{Enter}");
    expect(typed).toHaveAttribute("aria-invalid", "true");
    expect(document.getElementById(typed.getAttribute("aria-describedby") ?? "")).toHaveAttribute("role", "alert");
    expect(within(extensions).getByRole("alert")).toBeInTheDocument();
    expect(sent.at(-1)).toMatchObject({ payload: { key: "neteaseFavoriteShortcut", value: "Ctrl+Shift+K" } });
    // Escape cancels manual shortcut editing without closing the player sheet.
    await user.keyboard("{Escape}");
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(extensions.querySelector('[data-hotkey-binding="neteaseFavoriteShortcut"]')).not.toBeNull();
    await user.click(within(extensions).getByRole("button", { name: "UI_PlayerFavoriteEditBinding" }));
    const typedAgain = within(extensions).getByRole("textbox", { name: "UI_PlayerFavoriteBinding" });
    await user.clear(typedAgain);
    await user.type(typedAgain, "Ctrl+Alt+M{Enter}");
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "neteaseFavoriteShortcut", value: "Ctrl+Alt+M" } });
    await user.click(within(extensions).getByRole("button", { name: "还原" }));
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "neteaseFavoriteShortcut", value: "Ctrl+Alt+L" } });
    // When global extensions are enabled, the header link navigates to Display & Appearance and focuses the switch.
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: { enableNetease: true, enableControlPanel: true, showPlayerExtensions: true },
          playerExtensionProfiles: [neteaseExtensionProfile],
        },
      });
    });
    const enabledJump = within(extensions).getByRole("button", { name: "UI_GoToSettings" });
    await user.click(enabledJump);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(sent.at(-1)).toMatchObject({ type: "settingsPageChanged", payload: "displayArea" });
    const extensionsSwitch = await screen.findByRole("switch", { name: "UI_PlayerExtensions" });
    await waitFor(() => {
      expect(extensionsSwitch).toHaveFocus();
      expect(document.querySelector('[data-player-extensions-row]')).toHaveAttribute("data-highlight", "true");
    });
  });

  it("retains local folders when disabled and undoes only the latest removal in its original position", async () => {
    const sent = setupHostMock("sources");
    const user = userEvent.setup();
    render(<App />);
    const folders = ["D:\\Music", "E:\\Music", "\\\\NAS\\Music\\现场"];
    function refresh(localMusicFolders: string[]) {
      act(() => {
        window.settingsApp?.receive({
          version: 1, type: "settingsState",
          payload: { settings: { enableLocalLyrics: true, localMusicFolders } },
        });
      });
    }
    refresh(folders);
    const toggle = screen.getByRole("switch", { name: "优先使用本地歌词" });
    const remove = (path: string) => screen.getByRole("button", { name: "移除目录 " + path });
    await user.click(toggle);
    expect(screen.getByText("已关闭，保留 3 个目录")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "添加文件夹" })).toBeDisabled();
    expect(remove(folders[1])).toBeDisabled();
    expect(sent.at(-1)?.payload).toEqual({ key: "enableLocalLyrics", value: false });
    await user.click(toggle);
    await user.click(remove(folders[1]));
    expect(remove(folders[2])).toHaveFocus();
    refresh([folders[0], folders[2]]);
    await user.click(screen.getByRole("button", { name: "撤销" }));
    expect(sent.at(-1)?.payload).toEqual({ key: "localMusicFolders", value: folders });
    expect(remove(folders[1])).toHaveFocus();
    await user.click(remove(folders[0]));
    refresh([folders[2]]);
    expect(screen.queryByRole("button", { name: "撤销" })).not.toBeInTheDocument();
    await user.click(remove(folders[2]));
    expect(screen.getByText("尚未添加本地音乐目录")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "添加文件夹" })).toHaveFocus();
    await user.click(screen.getByRole("button", { name: "撤销" }));
    expect(remove(folders[2])).toHaveFocus();
  });

  it("opens shadcn Sheet for player settings & add player on SourcesPage", async () => {
    const sent = setupHostMock("sources");
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            enableQQMusic: true,
            enableNetease: false,
            enableLocalLyrics: true,
            localMusicFolders: ["D:\\Music"],
            playerSkipLyricSearch: { QQMusic: true, Netease: true, Kugou: true },
          },
        },
      });
    });

    // Local music folders structured list: add & remove
    expect(screen.getByRole("list", { name: "本地音乐目录" })).toHaveTextContent("D:\\Music");
    await user.click(screen.getByRole("button", { name: "添加文件夹" }));
    expect(sent.at(-1)?.type).toBe("pickLocalFolder");
    await user.click(screen.getByRole("button", { name: "移除目录 D:\\Music" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "localMusicFolders", value: [] },
    });

    // Edit existing player sheet: compatibility details removed, small offset stepper, no provider index badges
    const qqCard = document.querySelector('[data-player-card="qqmusic"]') as HTMLElement;
    expect(qqCard.querySelector("[data-player-extensions-badge]")).toBeNull();
    await user.click(within(qqCard).getAllByRole("button")[1]);
    const editSheet = screen.getByRole("dialog");
    expect(within(editSheet).queryByText("UI_NeteaseLyricSourceNotice")).not.toBeInTheDocument();
    const offset = within(editSheet).getByRole("spinbutton") as HTMLInputElement;
    const previousOffset = offset.value;
    const beforeEdit = sent.length;
    await user.clear(offset);
    await user.tab();
    expect(offset.value).toBe(previousOffset);
    await user.clear(offset);
    await user.type(offset, "235{Escape}");
    expect(editSheet).toBeInTheDocument();
    expect(offset.value).toBe(previousOffset);
    await user.tab();
    expect(sent).toHaveLength(beforeEdit);

    await user.clear(offset);
    await user.type(offset, "-235{Enter}");
    await user.tab();
    expect(sent).toHaveLength(beforeEdit + 1);
    expect(sent.at(-1)).toMatchObject({
      type: "update", payload: { key: "playerLyricOffset:QQMusic", value: -235 },
    });
    await user.clear(offset);
    await user.type(offset, "0");
    await user.tab();
    expect(sent.at(-1)?.payload).toEqual({ key: "playerLyricOffset:QQMusic", value: 0 });
    const skipSearch = within(editSheet).getByRole("switch", { name: "UI_SkipLyricSearch" });
    expect(skipSearch).toBeChecked();
    await user.click(skipSearch);
    expect(skipSearch).not.toBeChecked();
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "playerSkipLyricSearch:QQMusic", value: false },
    });
    expect(within(editSheet).queryByText("兼容性参考")).not.toBeInTheDocument();
    expect(within(editSheet).queryByRole("switch", { name: "UI_PlayerFavorite" })).not.toBeInTheDocument();
    expect(editSheet.querySelector('[data-size="sm"]')).not.toBeNull();
    const providerRows = editSheet.querySelectorAll("[data-provider-row]");
    expect(providerRows).toHaveLength(5);
    expect(within(editSheet).getByText("QQ 音乐 (c.y.qq.com)")).toBeInTheDocument();
    expect(within(editSheet).getByText("QQ 音乐 (u.y.qq.com)")).toBeInTheDocument();
    expect(providerRows[0].textContent).not.toMatch(/^\s*1\b/);
    const providerSwitch = within(providerRows[0] as HTMLElement).getByRole("switch");
    expect(within(editSheet).getByText("5 / 5 已启用")).toBeInTheDocument();
    await user.click(providerSwitch);
    expect(within(editSheet).getByText("4 / 5 已启用")).toBeInTheDocument();
    await user.click(providerSwitch);
    // Keyboard reorder inside lyric provider list
    const firstProviderHandle = within(providerRows[0] as HTMLElement).getByRole("button");
    firstProviderHandle.focus();
    await user.keyboard("{Alt>}{ArrowDown}{/Alt}");
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "playerLyricProviders:QQMusic" },
    });

    // Pointer drag reorder inside lyric provider list + cleanup when Sheet closes mid-drag
    const mockRect = (left: number, top: number, width: number, height: number): DOMRect =>
      ({
        left,
        top,
        width,
        height,
        right: left + width,
        bottom: top + height,
        x: left,
        y: top,
        toJSON: () => ({}),
      }) as DOMRect;

    const dispatchPointer = (
      target: Element | Window,
      type: "pointerdown" | "pointermove" | "pointerup" | "pointercancel",
      init: { button?: number; pointerId?: number; clientX?: number; clientY?: number }
    ) => {
      const ev = new MouseEvent(type, {
        bubbles: true,
        cancelable: true,
        button: init.button ?? 0,
        clientX: init.clientX ?? 0,
        clientY: init.clientY ?? 0,
      });
      Object.defineProperty(ev, "pointerId", { value: init.pointerId ?? 1 });
      fireEvent(target, ev);
    };

    const currentProviderRows = Array.from(editSheet.querySelectorAll("[data-provider-row]")) as HTMLElement[];
    currentProviderRows.forEach((row, idx) => {
      vi.spyOn(row, "getBoundingClientRect").mockImplementation(() => mockRect(100, idx * 46, 300, 40));
    });
    const dragRow0Id = currentProviderRows[0].dataset.providerRow;
    const dragRow1Id = currentProviderRows[1].dataset.providerRow;
    const dragHandle0 = within(currentProviderRows[0]).getByRole("button");
    const row0Label = currentProviderRows[0].querySelector("span") as HTMLElement;

    // Dragging on the label text does NOT activate sorting; only the grip handle initiates drag
    dispatchPointer(row0Label, "pointerdown", { button: 0, pointerId: 10, clientX: 160, clientY: 20 });
    dispatchPointer(window, "pointermove", { pointerId: 10, clientX: 160, clientY: 66 });
    expect(document.querySelector('[data-drag-overlay="provider"]')).toBeNull();
    dispatchPointer(window, "pointerup", { pointerId: 10, clientX: 160, clientY: 66 });

    dispatchPointer(dragHandle0, "pointerdown", { button: 0, pointerId: 1, clientX: 120, clientY: 20 });
    dispatchPointer(window, "pointermove", { pointerId: 1, clientX: 120, clientY: 66 });
    expect(document.querySelector('[data-drag-overlay="provider"]')).not.toBeNull();
    expect(currentProviderRows[1].style.transform).toContain("translate3d");

    dispatchPointer(window, "pointerup", { pointerId: 1, clientX: 120, clientY: 66 });
    expect(document.querySelector('[data-drag-overlay="provider"]')).toBeNull();
    expect(currentProviderRows[1].style.transform).toBe("");
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "playerLyricProviders:QQMusic",
        value: expect.arrayContaining([
          expect.objectContaining({ providerId: dragRow1Id }),
          expect.objectContaining({ providerId: dragRow0Id }),
        ]),
      },
    });
    const committedProviders = (sent.at(-1)?.payload as { value: Array<{ providerId: string }> }).value;
    expect(committedProviders[0].providerId).toBe(dragRow1Id);
    expect(committedProviders[1].providerId).toBe(dragRow0Id);

    // Mid-drag Escape cancels the drag without leaving a floating overlay, and closing the Sheet mid-drag also cleans up
    const rowsAfterCommit = Array.from(editSheet.querySelectorAll("[data-provider-row]")) as HTMLElement[];
    rowsAfterCommit.forEach((row, idx) => {
      vi.spyOn(row, "getBoundingClientRect").mockImplementation(() => mockRect(100, idx * 46, 300, 40));
    });
    const dragHandleAgain = within(rowsAfterCommit[0]).getByRole("button");
    dispatchPointer(dragHandleAgain, "pointerdown", { button: 0, pointerId: 2, clientX: 120, clientY: 20 });
    dispatchPointer(window, "pointermove", { pointerId: 2, clientX: 120, clientY: 50 });
    expect(document.querySelector('[data-drag-overlay="provider"]')).not.toBeNull();
    fireEvent.keyDown(window, { key: "Escape" });
    expect(document.querySelector('[data-drag-overlay="provider"]')).toBeNull();
    expect(screen.getByRole("dialog")).toBeInTheDocument();

    // Start dragging again, then close the Sheet directly mid-drag -> no ghost overlay remains on SourcesPage
    dispatchPointer(dragHandleAgain, "pointerdown", { button: 0, pointerId: 3, clientX: 120, clientY: 20 });
    dispatchPointer(window, "pointermove", { pointerId: 3, clientX: 120, clientY: 55 });
    expect(document.querySelector('[data-drag-overlay="provider"]')).not.toBeNull();
    const sheetCloseBtn = within(editSheet).getByRole("button", { name: "Close" });
    fireEvent.click(sheetCloseBtn);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(document.querySelector('[data-drag-overlay="provider"]')).toBeNull();

    await waitFor(() => expect(within(qqCard).getAllByRole("button")[1]).toHaveFocus());
    const grip = screen.getByRole("separator", { name: "播放器" });
    grip.focus();
    await user.keyboard("{Home}{ArrowDown}");
    expect(grip).toHaveAttribute("aria-valuenow", "112");

    // Pointer drag reorder outer player cards in 2D grid
    const playerCards = Array.from(document.querySelectorAll("[data-player-card]")) as HTMLElement[];
    playerCards.forEach((card, idx) => {
      const col = idx % 2;
      const row = Math.floor(idx / 2);
      vi.spyOn(card, "getBoundingClientRect").mockImplementation(() =>
        mockRect(col * 250, row * 92, 240, 82)
      );
    });
    const firstCardDragBtn = within(playerCards[0]).getAllByRole("button")[0];
    dispatchPointer(firstCardDragBtn, "pointerdown", { button: 0, pointerId: 4, clientX: 100, clientY: 40 });
    dispatchPointer(window, "pointermove", { pointerId: 4, clientX: 350, clientY: 40 });
    expect(document.querySelector('[data-drag-overlay="player"]')).not.toBeNull();
    dispatchPointer(window, "pointerup", { pointerId: 4, clientX: 350, clientY: 40 });
    expect(document.querySelector('[data-drag-overlay="player"]')).toBeNull();
    expect(sent.at(-1)?.type).toBe("reorderSources");

    // Keyboard reorder outer player cards
    const qqCardAfterPointer = document.querySelector('[data-player-card="qqmusic"]') as HTMLElement;
    const qqDragBtn = within(qqCardAfterPointer).getAllByRole("button")[0];
    qqDragBtn.focus();
    await user.keyboard("{Alt>}{ArrowRight}{/Alt}");
    expect(sent.at(-1)?.type).toBe("reorderSources");

    await user.click(screen.getByRole("button", { name: "添加播放器" }));
    expect(sent.at(-1)?.type).toBe("discoverPlayerSessions");

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "playerSessions",
        payload: {
          status: "ready",
          sessions: [
            {
              sourceAppUserModelId: "MusicBee.exe",
              displayName: "MusicBee",
              isPlaying: true,
              trackTitle: "Test Song",
              isBuiltIn: false,
            },
          ],
        },
      });
    });

    const sheet = screen.getByRole("dialog");
    const add = within(sheet).getByRole("button", { name: "添加播放器" });
    expect(add).toBeDisabled();
    await user.click(within(sheet).getByRole("button", { name: /MusicBee/i }));
    expect(within(sheet).getByText("将添加 MusicBee")).toBeInTheDocument();
    const providers = within(sheet).getByRole("region", { name: "在线歌词源" });
    expect(providers).toAppearBefore(add);
    const firstProvider = within(providers).getAllByRole("switch")[0];
    await user.click(firstProvider);
    expect(sent.at(-1)?.type).toBe("discoverPlayerSessions");
    await user.click(add);
    expect(sent.at(-1)).toMatchObject({
      type: "addPlayerSource",
      payload: {
        sourceAppUserModelId: "MusicBee.exe",
        displayName: "MusicBee",
        lyricProviders: expect.arrayContaining([expect.objectContaining({ enabled: false })]),
      },
    });
    expect(add).toBeDisabled();
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "playerSourceActionResult",
        payload: { success: false, message: "无法添加播放器" },
      });
    });
    expect(within(sheet).getByText("无法添加播放器")).toHaveAttribute("role", "status");
    expect(add).toBeEnabled();
  });

  it("switches display modes, custom color popover, and monitors on DisplayAreaPage", async () => {
    const sent = setupHostMock("displayArea");
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            useFloatingWindow: false,
            showCover: true,
            coverPosition: "Left",
            singleLineLyrics: false,
            enableControlPanel: true,
            fontFamily: "Microsoft YaHei UI",
            floatingFontFamily: "Source Han Sans SC",
            fontWeight: "SemiBold",
            floatingFontWeight: "Bold",
            foregroundColorMode: "Custom",
            foregroundColor: "#FF3B82F6",
            floatingForegroundColorMode: "Custom",
            floatingForegroundColor: "#FF112233",
            showTextShadow: false,
            floatingShowTextShadow: true,
            lyricsDisplayMode: "Selected",
            selectedDisplayIds: ["disp-1"],
            availableDisplays: [
              { id: "disp-1", name: "DISPLAY 1", width: 2560, height: 1440, isPrimary: true },
              { id: "disp-2", name: "DISPLAY 2", width: 1920, height: 1080, isPrimary: false },
            ],
          },
          fonts: [{ value: "Microsoft YaHei UI", label: "Microsoft YaHei UI" }],
        },
      });
    });

    const extensions = screen.getByRole("switch", { name: "UI_PlayerExtensions" });
    expect(extensions).toBeChecked();
    // Embedded panel defaults match floating material (32 / 25% / 55%) and default to Hover + Cover & Lyrics
    expect(screen.getByRole("radio", { name: "UI_Hover" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getByRole("checkbox", { name: "UI_CoverArt" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getByRole("checkbox", { name: "歌词" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getByRole("spinbutton", { name: "UI_TaskbarPanelBlurValue" })).toHaveValue(32);
    expect(screen.getByRole("spinbutton", { name: "UI_TaskbarPanelBrightnessPercentage" })).toHaveValue(25);
    expect(screen.getByRole("spinbutton", { name: "UI_TaskbarPanelOpacityPercentage" })).toHaveValue(55);
    await user.click(extensions);
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "showPlayerExtensions", value: false } });

    // Hiding the cover keeps the compact layout header and the last cover position.
    expect(document.querySelector("[data-style-preview]")).toBeNull();
    expect(screen.queryByText("封面已隐藏 · 封面相关尺寸不生效")).not.toBeInTheDocument();
    await user.click(screen.getByRole("radio", { name: "隐藏" }));
    expect(screen.queryByText("封面已隐藏 · 封面相关尺寸不生效")).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "歌词排版" })).toBeInTheDocument();
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "showCover", value: false } });

    // Embedded Text Style lives inside the Display Mode card and updates embedded keys
    const embeddedTextStyleGroup = document.querySelector('[data-display-group="text-style"]');
    expect(embeddedTextStyleGroup).not.toBeNull();
    expect(screen.getByText("歌词排版")).toBeInTheDocument();
    const embeddedShadowSwitch = screen.getByRole("switch", { name: "文字阴影" });
    expect(embeddedShadowSwitch).not.toBeChecked();
    await user.click(embeddedShadowSwitch);
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "showTextShadow", value: true } });

    // Switch to Floating Window mode -> Text Style reflects floating values and writes floating keys
    const embedded = screen.getByRole("radio", { name: /任务栏嵌入/ });
    const floating = screen.getByRole("radio", { name: /悬浮窗/i });
    await user.click(embedded);
    expect(embedded).toHaveAttribute("tabindex", "0");
    expect(floating).toHaveAttribute("tabindex", "-1");
    // Radix schedules focus on the next task while the arrow key is down.
    await user.keyboard("{ArrowRight>}");
    await waitFor(() => expect(floating).toHaveFocus());
    await user.keyboard("{/ArrowRight}");
    expect(floating).toBeChecked();
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "useFloatingWindow", value: true },
    });
    expect(screen.getByRole("switch", { name: "文字阴影" })).toBeChecked();
    await user.click(screen.getByRole("switch", { name: "文字阴影" }));
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "floatingShowTextShadow", value: false } });

    // Open Custom Color Popover in Floating mode, pick a hex value, and apply -> sends floatingForegroundColor
    const colorPickerTrigger = screen.getByRole("button", { name: /UI_OpenCustomColorPicker/i });
    expect(colorPickerTrigger).toBeEnabled();
    await user.click(colorPickerTrigger);
    const hue = screen.getByRole("spinbutton", { name: "UI_HueValue" }) as HTMLInputElement;
    const previousHue = hue.value;
    await user.clear(hue);
    await user.type(hue, "123{Escape}");
    expect(hue.value).toBe(previousHue);
    const hexInput = screen.getByRole("textbox", { name: /UI_HexColorValue/i });
    await user.clear(hexInput);
    await user.type(hexInput, "#3B82F6");
    await user.clear(hue);
    await user.type(hue, "75{Escape}");
    expect(hexInput).toHaveValue("#3B82F6");
    await user.clear(hexInput);
    await user.type(hexInput, "#22C55E");
    await user.click(screen.getByRole("button", { name: "应用" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "floatingForegroundColor", value: "#FF22C55E" },
    });

    // Toggle second display monitor
    await user.click(screen.getByRole("checkbox", { name: /DISPLAY 2/i }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "selectedDisplayIds", value: ["disp-1", "disp-2"] },
    });

    // Non-custom modes (System & Background adaptive) keep the color picker visible but disabled
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            useFloatingWindow: true,
            floatingForegroundColorMode: "System",
            floatingForegroundColor: "#FFFFFFFF",
          },
          fonts: [{ value: "Microsoft YaHei UI", label: "Microsoft YaHei UI" }],
        },
      });
    });
    expect(screen.getByRole("button", { name: /UI_OpenCustomColorPicker/i })).toBeDisabled();
    expect(screen.getByRole("button", { name: /UI_OpenCustomColorPicker/i })).toHaveTextContent("#FFFFFF");

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            useFloatingWindow: true,
            floatingForegroundColorMode: "Background",
            floatingForegroundColor: "#FF336699",
          },
          fonts: [{ value: "Microsoft YaHei UI", label: "Microsoft YaHei UI" }],
        },
      });
    });
    const adaptiveTrigger = screen.getByRole("button", { name: /UI_OpenCustomColorPicker/i });
    expect(adaptiveTrigger).toBeDisabled();
    expect(adaptiveTrigger).toHaveTextContent("自动检测");

    const sharedExtensions = screen.getByRole("switch", { name: "UI_PlayerExtensions" });
    expect(sharedExtensions).toBeEnabled();
    await user.click(sharedExtensions);
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "showPlayerExtensions", value: false } });
  });

  it("shares typography and extensions across modes while scoping color, controls and material", async () => {
    const sent = setupHostMock("displayArea");
    const user = userEvent.setup();
    render(<App />);
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            useFloatingWindow: false,
            enableControlPanel: true,
            enableFloatingControlPanel: false,
            showPlayerExtensions: true,
            fontFamily: "Arial",
            fontWeight: "Normal",
            showTextShadow: false,
            floatingShowTextShadow: true,
          },
          fonts: [{ value: "Arial", label: "Arial" }, { value: "Segoe UI", label: "Segoe UI" }],
        },
      });
    });
    const layout = within(screen.getByRole("region", { name: "歌词排版" }));
    const font = layout.getByRole("combobox", { name: "字体" });
    const weight = layout.getByRole("combobox", { name: "UI_FontWeight" });
    await user.click(font);
    await user.click(await screen.findByRole("option", { name: "Segoe UI" }));
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "fontFamily", value: "Segoe UI" } });
    const extensions = screen.getByRole("switch", { name: "UI_PlayerExtensions" });
    await user.click(extensions);
    await user.click(screen.getByRole("radio", { name: /悬浮窗/ }));
    expect(font).toHaveTextContent("Segoe UI");
    expect(extensions).not.toBeChecked();
    expect(extensions).toBeEnabled();
    expect(screen.getByRole("switch", { name: "文字阴影" })).toBeChecked();
    expect(screen.getByRole("spinbutton", { name: "UI_FloatingCardBlurValue" })).toBeEnabled();
    await user.click(weight);
    await user.click(await screen.findByRole("option", { name: "UI_Bold" }));
    expect(sent.at(-1)).toMatchObject({ type: "update", payload: { key: "fontWeight", value: "Bold" } });
    await user.click(screen.getByRole("radio", { name: /任务栏嵌入/ }));
    expect(weight).toHaveTextContent("UI_Bold");
    expect(screen.getByRole("switch", { name: "文字阴影" })).not.toBeChecked();
    await user.click(screen.getByRole("switch", { name: "UI_EnableTaskbarPlaybackControls" }));
    expect(screen.queryByRole("spinbutton", { name: "UI_TaskbarPanelBlurValue" })).toBeNull();
    expect(screen.getByText("UI_SharedPlayerExtensionsPaused")).toBeVisible();
    expect(extensions).toBeEnabled();
    await user.click(screen.getByRole("button", { name: /UI_LyricBackgroundBorder/ }));
    expect(screen.getByRole("switch", { name: "UI_ShowBackground" })).toBeEnabled();
  });

  it("keeps automatic, temporary and remembered matches distinct within a search", async () => {
    const sent = setupHostMock("lyricDiagnostics");
    const user = userEvent.setup();
    render(<App />);
    const receive = (data: Record<string, unknown>) => act(() => {
      window.settingsApp?.receive({ version: 1, type: "lyricDiagnosticsState", payload: { status: "success", ...data } });
    });
    const report = {
      providers: [
        { providerId: "QQMusic", state: "Succeeded", candidates: [
          { candidateId: 1, title: "A", isAdmitted: true, score: 97 },
          { candidateId: 2, title: "B", score: 64, rejectionReasons: ["duration-difference"] },
        ] },
        { providerId: "Kugou", state: "NoLyrics" },
      ],
      selection: { providerId: "QQMusic", candidateId: 1, lineCount: 42 },
    };
    receive({ report });
    const rows = screen.getAllByRole("article");
    expect(rows[0]).toHaveTextContent("自动选中");
    expect(screen.queryByRole("button", { name: "已应用" })).not.toBeInTheDocument();
    expect(document.querySelectorAll(".match-provider-head")[1]).toHaveAttribute("aria-expanded", "false");
    expect(screen.getByText("搜索与匹配").compareDocumentPosition(screen.getByText("匹配分数阈值"))
      & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(document.querySelector(".match-query-fields")?.closest("[data-slot=card]"))
      .toContainElement(document.getElementById("runLyricDiagnosticsButton"));
    expect(screen.queryByText("duration-difference")).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "匹配依据" }));
    expect(screen.getByText("duration-difference")).toBeVisible();
    const remember = within(rows[0]).getByRole("button", { name: "使用并记住" });
    await user.click(remember);
    expect(remember).toHaveAccessibleName("正在记住");
    expect(remember).toHaveAttribute("aria-busy", "true");
    expect(remember).toHaveFocus();
    const other = within(rows[1]).getByRole("button", { name: "使用并记住" });
    expect(other).toHaveAttribute("aria-disabled", "true");
    expect(other).toHaveAttribute("data-done", "false");
    const sentWhileBusy = sent.length;
    await user.click(remember);
    await user.click(other);
    expect(other).toHaveFocus();
    expect(sent).toHaveLength(sentWhileBusy);
    const apply = { providerId: "QQMusic", candidateId: "1", mode: "remember", status: "success" };
    receive({ apply });
    expect(remember).toHaveAccessibleName("已记住");
    expect(remember).toHaveAttribute("aria-busy", "false");
    expect(other).toHaveFocus();
    expect(within(rows[0]).getByRole("button", { name: "已应用" })).toBeVisible();
    const current = within(rows[1]).getByRole("button", { name: "本次使用" });
    await user.click(current);
    expect(current).toHaveAccessibleName("正在应用");
    expect(sent.at(-1)?.payload).toMatchObject({ candidateId: "2", mode: "current" });
    receive({ apply: { ...apply, candidateId: "2", mode: "current" } });
    expect(current).toHaveAccessibleName("已应用");
    expect(current).toHaveFocus();
    expect(within(rows[0]).getByRole("button", { name: "本次使用" })).toBeVisible();
    expect(remember).toHaveAccessibleName("已记住");
    const retry = within(rows[1]).getByRole("button", { name: "使用并记住" });
    await user.click(retry);
    receive({ apply: { ...apply, candidateId: "2", status: "error", message: "失败" } });
    expect(retry).toHaveAccessibleName("使用并记住");
    expect(retry).toHaveAttribute("aria-disabled", "false");
    expect(remember).toHaveAccessibleName("已记住");
    receive({ report: { ...report } });
    expect(screen.queryByRole("button", { name: "已记住" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "已应用" })).not.toBeInTheDocument();
  });

  it("keeps the previous results inert during refresh and discards expired candidates", async () => {
    const sent = setupHostMock("lyricDiagnostics");
    const user = userEvent.setup();
    render(<App />);
    const receive = (payload: Record<string, unknown>) => act(() => {
      window.settingsApp?.receive({ version: 1, type: "lyricDiagnosticsState", payload });
    });
    const result = (title: string) => receive({
      status: "success",
      report: { providers: [{ providerId: "QQMusic", candidates: [{ candidateId: 1, title }] }] },
    });
    result("First song");
    const row = screen.getByRole("article");
    const button = within(row).getByRole("button", { name: "本次使用" });
    const card = row.closest("[data-slot=card]");
    const refresh = screen.getByRole("button", { name: "重新查找" });
    await user.click(refresh);
    expect(row).toBeInTheDocument();
    expect(card).toHaveAttribute("inert");
    expect(refresh).toHaveAccessibleName("查找中...");
    receive({ status: "running", track: { title: "Second song" } });
    receive({ status: "success", apply: { status: "success", providerId: "QQMusic", candidateId: 1 } });
    expect(card).toHaveAttribute("aria-busy", "true");
    expect(button).toHaveAttribute("aria-disabled", "true");
    fireEvent.click(button);
    expect(sent.some((m) => m.type === "applyLyricDiagnosticCandidate")).toBe(false);
    result("Second song");
    expect(screen.queryByText("First song")).not.toBeInTheDocument();
    expect(screen.getByRole("article")).toHaveTextContent("Second song");
    expect(screen.getByRole("button", { name: "本次使用" })).toHaveAttribute("aria-disabled", "false");
    expect(refresh).toHaveAccessibleName("重新查找");

    for (const status of ["error", "empty"]) {
      await user.click(refresh);
      receive({ status, message: "No results" });
      expect(screen.queryByRole("article")).not.toBeInTheDocument();
      expect(screen.getByText("No results")).toBeVisible();
      expect(refresh).toBeEnabled();
      result("Next song");
    }
  });

  it("locks the original song's candidates after a track switch, even across late replies", async () => {
    const sent = setupHostMock("lyricDiagnostics");
    const user = userEvent.setup();
    render(<App />);
    const receive = (type: string, payload: unknown) => act(() => {
      window.settingsApp?.receive({ version: 1, type, payload });
    });
    const track = { title: "不合理な感情", artist: "高橋邦幸", sourceApp: "Netease" };
    const next = { title: "Kiss", artist: "天門", sourceApp: "Netease", songId: "528291" };
    const results = (originalTrack: typeof track) => receive("lyricDiagnosticsState", {
      status: "success",
      report: { originalTrack, providers: [{ providerId: "QQMusic", candidates: [
        { candidateId: "first", title: originalTrack.title },
      ] }] },
    });
    receive("lyricDiagnosticsCurrentTrack", track);
    results(track);
    const row = screen.getByRole("article");
    const remember = within(row).getByRole("button", { name: "使用并记住" });
    receive("lyricDiagnosticsCurrentTrack", { ...track, durationSeconds: 157, songId: "late" });
    expect(remember).toBeEnabled();
    await user.click(remember);
    const beforeSwitch = sent.length;
    receive("lyricDiagnosticsCurrentTrack", next);
    receive("lyricDiagnosticsState", {
      status: "success",
      apply: { providerId: "QQMusic", candidateId: "first", mode: "remember", status: "error", message: "校验失败" },
    });
    expect(screen.queryByText("校验失败")).not.toBeInTheDocument();
    expect(screen.getByText("当前歌曲已切换，请重新查找。")).toBeVisible();
    expect(screen.getByLabelText("曲目")).toHaveValue("Kiss");
    expect(screen.getByRole("article")).toBe(row);
    for (const button of within(row).getAllByRole("button")) {
      expect(button).toBeDisabled();
      await user.click(button);
    }
    expect(sent).toHaveLength(beforeSwitch);
    await user.click(screen.getByRole("button", { name: "重新查找" }));
    expect(sent.at(-1)?.type).toBe("runLyricDiagnostics");
    receive("lyricDiagnosticsCurrentTrack", track);
    results(next);
    expect(screen.getByText("当前歌曲已切换，请重新查找。")).toBeVisible();
    expect(screen.getByRole("button", { name: "使用并记住" })).toBeDisabled();
    receive("lyricDiagnosticsCurrentTrack", null);
    expect(screen.getByText("当前没有可应用歌词的歌曲，请重新查找。")).toBeVisible();
    receive("lyricDiagnosticsCurrentTrack", next);
    expect(screen.getByRole("button", { name: "使用并记住" })).toBeEnabled();
  });

  it("supports prefilled custom query editing, track-switch guard, and score threshold on LyricDiagnosticsPage", async () => {
    const sent = setupHostMock("lyricDiagnostics");
    const user = userEvent.setup();
    render(<App />);

    expect(sent.some((message) => message.type === "lyricDiagnosticsPageActivated")).toBe(true);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            lyricMatchScoreThreshold: 80,
            lyricMatchPreferredScoreThreshold: 95,
          },
        },
      });
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsCurrentTrack",
        payload: {
          title: "Sunny Day",
          artist: "Jay Chou",
          album: "Ye Hui Mei",
          sourceApp: "AppleMusic",
          durationSeconds: 269,
          songId: "am-1",
        },
      });
    });

    const titleInput = screen.getByLabelText("曲目") as HTMLInputElement;
    const artistInput = screen.getByLabelText("歌手") as HTMLInputElement;
    const albumInput = screen.getByLabelText("专辑") as HTMLInputElement;
    expect(screen.getByText("尚未查找")).toBeInTheDocument();
    expect(titleInput.value).toBe("Sunny Day");
    expect(artistInput.value).toBe("Jay Chou");
    expect(albumInput.value).toBe("Ye Hui Mei");
    const resetQuery = document.getElementById("resetLyricDiagnosticsQueryButton");
    expect(resetQuery).toHaveAttribute("aria-hidden", "true");

    // Empty title validation blocks search and sets aria-invalid
    await user.clear(titleInput);
    const sentCountBeforeInvalid = sent.length;
    await user.click(screen.getByRole("button", { name: "查找歌词" }));
    expect(sent.length).toBe(sentCountBeforeInvalid);
    expect(titleInput).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByText("请输入歌曲名称后再查找。")).toBeInTheDocument();

    // Custom Chinese input submits customQuery while keeping original track binding notice
    await user.type(titleInput, "晴天");
    expect(screen.getByRole("button", { name: "还原为当前歌曲" })).toBe(resetQuery);
    await user.clear(artistInput);
    await user.type(artistInput, "周杰伦");
    await user.clear(albumInput);
    expect(
      screen.getByText("当前使用自定义搜索条件，应用和记住的歌词仍会绑定到「Sunny Day - Jay Chou」。")
    ).toBeInTheDocument();

    await user.keyboard("{Enter}");
    expect(sent.at(-1)).toMatchObject({
      type: "runLyricDiagnostics",
      payload: {
        customQuery: {
          title: "晴天",
          artist: "周杰伦",
          album: "",
        },
      },
    });

    // Receiving a new playing track while user edited does not clobber inputs
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsState",
        payload: {
          status: "success",
          report: {
            originalTrack: { title: "Sunny Day", artist: "Jay Chou", sourceApp: "AppleMusic" },
            effectiveTrack: { title: "晴天", artist: "周杰伦", sourceApp: "AppleMusic" },
            minimumAcceptedMatchScore: 80,
            immediateAcceptanceScore: 95,
            usedCustomQuery: true,
            providers: [],
            selection: null,
          },
        },
      });
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsCurrentTrack",
        payload: {
          title: "Nocturne",
          artist: "Jay Chou",
          album: "November's Chopin",
          sourceApp: "AppleMusic",
          durationSeconds: 226,
        },
      });
    });

    expect(titleInput.value).toBe("晴天");
    expect(resetQuery).toHaveAttribute("aria-hidden", "true");
    expect(screen.getByText("当前播放已切换为「Nocturne - Jay Chou」。")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "同步当前歌曲" }));
    expect(titleInput.value).toBe("Nocturne");
    expect(albumInput.value).toBe("November's Chopin");
    expect(screen.getByText("当前歌曲已切换，请重新查找。")).toBeVisible();
    await user.click(screen.getByRole("button", { name: "重新查找" }));
    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsState",
        payload: {
          status: "success",
          report: {
            originalTrack: { title: "Nocturne", artist: "Jay Chou", sourceApp: "AppleMusic" },
            minimumAcceptedMatchScore: 80,
            immediateAcceptanceScore: 95,
            providers: [],
          },
        },
      });
    });
    expect(screen.queryByText("当前歌曲已切换，请重新查找。")).not.toBeInTheDocument();

    // Dual match score thresholds: lower bound 30, preferred line, presets, and reset
    const admitInput = screen.getByLabelText("准入分数线数值") as HTMLInputElement;
    const preferredInput = screen.getByLabelText("优选分数线数值") as HTMLInputElement;
    expect(admitInput.value).toBe("80");
    expect(preferredInput.value).toBe("95");

    const beforeEdit = sent.length;
    await user.clear(preferredInput);
    await user.tab();
    expect(preferredInput).toHaveValue(95);
    await user.clear(preferredInput);
    await user.type(preferredInput, "50");
    expect(admitInput).toHaveValue(50);
    await user.keyboard("{Escape}");
    expect(admitInput).toHaveValue(80);
    expect(preferredInput).toHaveValue(95);
    await user.clear(admitInput);
    await user.keyboard("{Enter}");
    expect(admitInput).toHaveValue(80);
    expect(sent).toHaveLength(beforeEdit);

    fireEvent.change(admitInput, { target: { value: "35" } });
    expect(sent).toHaveLength(beforeEdit);
    fireEvent.keyDown(admitInput, { key: "Enter" });
    fireEvent.blur(admitInput);
    expect(sent).toHaveLength(beforeEdit + 1);
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "lyricMatchScoreThresholds",
        value: { minScore: 35, preferredScore: 95 },
      },
    });
    expect(screen.getByText("分数线已更改，重新查找后更新匹配结果。")).toBeInTheDocument();

    // Lowering preferred below admit pulls admit down cleanly
    fireEvent.change(preferredInput, { target: { value: "30" } });
    fireEvent.blur(preferredInput);
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "lyricMatchScoreThresholds",
        value: { minScore: 30, preferredScore: 30 },
      },
    });
    expect(screen.getByRole("note")).toHaveTextContent("两条线同为 30 分，仅自动接受高置信候选。跨语种歌手无法自动准入。");
    const preferredThumb = screen.getByRole("slider", { name: "优选分数线" });
    fireEvent.focus(preferredThumb);
    expect(screen.getByText("同分 30")).toBeInTheDocument();
    fireEvent.blur(preferredThumb);

    // Preset pill applies paired thresholds
    await user.click(screen.getByRole("button", { name: /宽松/ }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "lyricMatchScoreThresholds",
        value: { minScore: 70, preferredScore: 90 },
      },
    });

    await user.click(screen.getByRole("button", { name: "恢复默认" }));
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "lyricMatchScoreThresholds",
        value: { minScore: 80, preferredScore: 95 },
      },
    });

    // Dragging the dual slider previews locally without spamming host updates until pointerup
    const dualSlider = document.getElementById("lyricMatchScoreDualSlider") as HTMLElement;
    vi.spyOn(dualSlider, "getBoundingClientRect").mockReturnValue({
      left: 0,
      top: 0,
      width: 700,
      height: 28,
      right: 700,
      bottom: 28,
      x: 0,
      y: 0,
      toJSON: () => ({}),
    } as DOMRect);
    const admitThumb = dualSlider.querySelector('[data-thumb="admit"]') as HTMLElement;
    const dispatchPointer = (
      target: Element,
      type: "pointerdown" | "pointermove" | "pointerup",
      clientX: number
    ) => {
      const ev = new MouseEvent(type, { bubbles: true, cancelable: true, button: 0, clientX });
      Object.defineProperty(ev, "pointerId", { value: 1 });
      Object.defineProperty(ev, "pointerType", { value: "mouse" });
      fireEvent(target, ev);
    };
    const sentBeforeDrag = sent.length;
    dispatchPointer(admitThumb, "pointerdown", 500);
    dispatchPointer(dualSlider, "pointermove", 300);
    dispatchPointer(dualSlider, "pointermove", 400);
    expect(admitThumb).toHaveAttribute("aria-valuenow", "70");
    expect(admitInput.value).toBe("70");
    expect(screen.getByText("准入 70")).toBeInTheDocument();
    expect(sent.length).toBe(sentBeforeDrag);

    dispatchPointer(dualSlider, "pointerup", 400);
    expect(screen.queryByText("准入 70")).not.toBeInTheDocument();
    expect(sent.length).toBe(sentBeforeDrag + 1);
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: {
        key: "lyricMatchScoreThresholds",
        value: { minScore: 70, preferredScore: 95 },
      },
    });
    fireEvent.keyDown(admitThumb, { key: "ArrowRight" });
    expect(screen.getByText("准入 71")).toBeInTheDocument();
    expect(admitInput).toHaveValue(71);
    fireEvent.blur(admitThumb);
    expect(screen.queryByText("准入 71")).not.toBeInTheDocument();

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "lyricDiagnosticsState",
        payload: { status: "success", apply: { status: "success", message: "已应用当前歌词。" } },
      });
    });
    expect(screen.getByText("已应用当前歌词。")).toBeInTheDocument();
    expect(screen.getByText("分数线已更改，重新查找后更新匹配结果。")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "恢复默认" }));
    expect(screen.queryByText("分数线已更改，重新查找后更新匹配结果。")).not.toBeInTheDocument();
  });

  it("uses 0.01% step and precision for horizontal and vertical taskbar anchors on DisplayAreaPage", async () => {
    const sent = setupHostMock("displayArea");
    const user = userEvent.setup();
    render(<App />);

    act(() => {
      window.settingsApp?.receive({
        version: 1,
        type: "settingsState",
        payload: {
          settings: {
            useFloatingWindow: false,
            taskbarXAnchorPercent: 30.42,
            taskbarYAnchorPercent: 50,
          },
          fonts: [],
        },
      });
    });

    const xInput = screen.getByRole("spinbutton", { name: "UI_XAnchorPositionValue" }) as HTMLInputElement;
    const yInput = screen.getByRole("spinbutton", { name: "UI_YAnchorPositionValue" }) as HTMLInputElement;
    expect(xInput).toHaveValue(30.42);
    expect(yInput).toHaveValue(50);
    expect(xInput).toHaveAttribute("step", "0.01");
    expect(yInput).toHaveAttribute("step", "0.01");

    const beforeEdit = sent.length;
    await user.clear(xInput);
    await user.tab();
    expect(xInput).toHaveValue(30.42);
    expect(sent).toHaveLength(beforeEdit);
    await user.clear(xInput);
    await user.type(xInput, "65");
    await waitFor(() => expect(sent.at(-1)).toMatchObject({
      type: "previewUpdate", payload: { key: "taskbarXAnchorPercent", value: 65 },
    }));
    await user.keyboard("{Escape}");
    expect(xInput).toHaveValue(30.42);
    expect(sent.at(-1)).toMatchObject({
      type: "previewUpdate", payload: { key: "taskbarXAnchorPercent", value: 30.42 },
    });
    await user.clear(xInput);
    await user.type(xInput, "75");
    await user.clear(xInput);
    await user.tab();
    expect(xInput).toHaveValue(30.42);
    expect(sent.slice(beforeEdit).some((m) => m.type === "update")).toBe(false);

    await user.clear(xInput);
    await user.type(xInput, "72.05{Enter}");
    expect(xInput).toHaveValue(72.05);
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "taskbarXAnchorPercent", value: 72.05 },
    });

    await user.clear(yInput);
    expect(sent.slice(beforeEdit).filter((m) => m.type === "update")).toHaveLength(1);
    await user.type(yInput, "13.567{Enter}");
    expect(yInput).toHaveValue(13.57);
    expect(sent.at(-1)).toMatchObject({
      type: "update",
      payload: { key: "taskbarYAnchorPercent", value: 13.57 },
    });
  });
});
