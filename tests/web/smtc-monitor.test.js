import { readFile } from "node:fs/promises";
import { JSDOM } from "./helpers/localized-dom.js";
import { describe, expect, it } from "vitest";

const root = new URL("../..", import.meta.url);
const monitorDir = new URL("TaskbarLyrics.App/Web/SmtcMonitor/", root);

async function createMonitorDom({ posted = [], locale = "Zh-CN" } = {}) {
  const [html, script] = await Promise.all([
    readFile(new URL("index.html", monitorDir), "utf8"),
    readFile(new URL("monitor.js", monitorDir), "utf8")
  ]);
  const dom = new JSDOM(html, { locale });
  const w = dom.window;
  w.chrome = {
    webview: {
      postMessage(message) {
        posted.push(JSON.parse(message));
      }
    }
  };
  w.requestAnimationFrame = (cb) => {
    cb();
    return 0;
  };
  w.eval(script);
  return dom;
}

describe("SMTC monitor redesigned layout & long metadata", () => {
  it("renders coverless compact header and keeps full values available for truncated fields", async () => {
    const dom = await createMonitorDom();
    const { document, smtcMonitor } = dom.window;
    const longSource = "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic";

    expect(document.querySelector("#cover")).toBeNull();
    expect(document.querySelector(".footer [data-window-action='close']")).toBeNull();
    expect(document.querySelector("#lyricsCard .card-head h2")?.textContent).toBe("歌词解析");
    expect(document.querySelector("#timelineCard .card-head h2")?.textContent).toBe("时间轴");

    const css = await readFile(new URL("monitor.css", monitorDir), "utf8");
    expect(css).toMatch(/\.content\s*\{[^}]*scrollbar-gutter:\s*stable/);
    expect(css).toMatch(/\.content\s*>\s*\*\s*\{[^}]*flex:\s*0\s+0\s+auto/);

    smtcMonitor.setData({
      resolvedSource: longSource,
      sourceAppUserModelId: longSource,
      title: "夢遊",
      artist: "tayori",
      album: "Midnight"
    });

    const sourceName = document.querySelector("#sourceName");
    expect(sourceName.textContent).toBe(longSource);
    expect(sourceName.dataset.fullValue).toBe(longSource);
    expect(sourceName.title).toBe("");

    const advSource = document.querySelector('[data-adv="SourceAppId"]');
    expect(advSource.textContent).toBe(longSource);
    expect(advSource.dataset.fullValue).toBe(longSource);

    Object.defineProperties(sourceName, {
      scrollWidth: { value: 480, configurable: true },
      clientWidth: { value: 160, configurable: true }
    });
    sourceName.dispatchEvent(new dom.window.Event("focusin", { bubbles: true }));
    const tooltip = document.querySelector("#hoverTooltip");
    expect(tooltip.textContent).toBe(longSource);
    expect(tooltip.dataset.state).toBe("open");
    expect(sourceName.getAttribute("aria-describedby")).toBe("hoverTooltip");

    document.dispatchEvent(new dom.window.KeyboardEvent("keydown", { key: "Escape" }));
    expect(tooltip.dataset.state).toBe("closed");

    const infoBtn = document.querySelector('[data-tip-key="UI_MonitorDeltaHint"]');
    infoBtn.dispatchEvent(new dom.window.Event("focusin", { bubbles: true }));
    expect(tooltip.dataset.state).toBe("open");
    expect(tooltip.textContent).toContain("外推位置");
  });
});

describe("SMTC monitor V1 bridge & split-frequency updates", () => {
  it("sends V1 envelopes and renders copyResult feedback", async () => {
    const posted = [];
    const dom = await createMonitorDom({ posted });

    expect(posted[0]).toEqual({ version: 1, type: "ready", payload: {} });
    dom.window.document.querySelector("#copyBtn").click();
    expect(posted.at(-1)).toEqual({
      version: 1,
      type: "copy",
      payload: { text: "等待 SMTC 诊断数据…" }
    });

    dom.window.smtcMonitor.receive({ version: 1, type: "copyResult", payload: { success: true } });
    expect(dom.window.document.querySelector("#toast").textContent).toBe("已复制到剪贴板");
    dom.window.smtcMonitor.receive({ version: 1, type: "copyResult", payload: { success: false, message: "复制失败" } });
    expect(dom.window.document.querySelector("#toast").textContent).toBe("复制失败");
  });

  it("localizes ordinary fields, handles fallback banners, skipped search, and pure music", async () => {
    const posted = [];
    const dom = await createMonitorDom({ posted });
    const { document, smtcMonitor } = dom.window;
    const field = (name) => document.querySelector(`[data-field="${name}"]`)?.textContent;

    smtcMonitor.receive({
      version: 1,
      type: "setData",
      payload: {
        resolvedSource: "QQMusic",
        lyricSource: "QQMusicV2",
        lyricMatchPath: "OfficialDirect",
        lyricAcquisition: "MemoryCache",
        lyricResolutionElapsedMs: 0,
        lyricFormat: "Qrc",
        lyricTiming: "WordTimed",
        lyricTranslation: true,
        lyricScore: "100",
        lyricLookupCount: 1,
        strategy: "CommonExtrapolated",
        timelineSource: "NativeSmtc",
        rawMs: 133250,
        extrapolatedMs: 133282,
        driftMs: 32,
        selectedMs: 133282,
        lastUpdateAgeMs: 32,
        playerOffsetMs: 0,
        trackOffsetMs: 50,
        effectiveOffsetMs: 50,
        lyricPositionMs: 133332,
        durationMs: 356000,
        activeLineIndex: 17,
        totalLines: 48,
        activeLineTimestampMs: 132800
      }
    });

    expect(document.querySelector("#sourceName").textContent).toBe("QQ 音乐");
    expect(document.querySelector("#matchPath").textContent).toBe("官方直取");
    expect(document.querySelector("#cacheBadge").textContent).toBe("内存命中");
    expect(field("lyricSource")).toBe("QQ 音乐 V2");
    expect(field("lyricAcquisition")).toBe("内存命中");
    expect(field("lyricFormatTiming")).toBe("QRC · 逐字");
    expect(field("lyricTranslation")).toBe("已提供");
    expect(field("lyricScore")).toBe("—");
    expect(field("lyricElapsed")).toBe("0 ms");
    expect(field("timelineStrategy")).toBe("通用外推");
    expect(field("lastUpdateAge")).toBe("32 ms");
    expect(field("totalOffset")).toBe("+50 ms (0 / +50)");
    expect(field("lyricPosition")).toBe("02:13.332");
    expect(field("activeLine")).toBe("#18/48 · 02:12.800");
    expect(document.querySelector("#fallbackBanner").hidden).toBe(true);

    // Fallback to keyword search with failure detail
    smtcMonitor.receive({
      version: 1,
      type: "setData",
      payload: {
        resolvedSource: "Netease",
        lyricSource: "Netease",
        lyricMatchPath: "KeywordSearch",
        lyricAcquisition: "Remote",
        lyricOfficialFallback: "TimedOut",
        officialFailureDetail: "Netease.SmtcTagUnavailable",
        lyricLookupTrigger: "DurationReported",
        lyricScore: "95",
        firstMatchDurationMs: 0,
        durationMs: 231000,
        lyricResolutionElapsedMs: 1548.6
      }
    });

    expect(document.querySelector("#matchPath").textContent).toBe("关键词回退");
    expect(document.querySelector("#cacheBadge").textContent).toBe("在线获取");
    expect(document.querySelector("#fallbackBanner").hidden).toBe(false);
    expect(field("fallbackReason")).toBe("官方直取超时");
    expect(field("lyricScore")).toBe("95");
    expect(field("lyricTrigger")).toBe("补报歌曲时长");
    expect(field("lyricElapsed")).toBe("1549 ms");
    expect(document.querySelector("#advFailureRow").hidden).toBe(false);
    expect(document.querySelector('[data-adv="OfficialFailureDetail"]').textContent).toBe("Netease.SmtcTagUnavailable");
    expect(document.querySelector('[data-adv="FirstMatchDuration"]').textContent).toBe("时长未知");

    document.querySelector("#copyBtn").click();
    expect(posted.at(-1).payload.text).toContain("官方直取超时");
    expect(posted.at(-1).payload.text).toContain("OfficialFailureDetail: Netease.SmtcTagUnavailable");

    // Skipped lyric search in spectrum mode
    smtcMonitor.receive({
      version: 1,
      type: "setMeta",
      payload: {
        skipLyricSearch: true,
        displayMode: "Spectrum"
      }
    });
    expect(document.querySelector("#matchPath").textContent).toBe("已跳过检索");
    expect(document.querySelector("#cacheBadge").textContent).toBe("频谱模式");

    // Pure music state
    smtcMonitor.receive({
      version: 1,
      type: "setMeta",
      payload: {
        skipLyricSearch: false,
        displayMode: "Lyrics",
        lyricIsPureMusic: true,
        lyricAcquisition: "MemoryCache"
      }
    });
    expect(document.querySelector("#matchPath").textContent).toBe("纯音乐");

    smtcMonitor.receive({ version: 1, type: "setData", payload: null });
    expect(document.querySelector("#cacheBadge").textContent).toBe("等待");
    expect(document.querySelector("#fallbackBanner").hidden).toBe(true);
  });

  it("supports split setMeta/setTick, Kugou memory & file modes, extension/module diagnostics, and full copy", async () => {
    const posted = [];
    const dom = await createMonitorDom({ posted });
    const { document, smtcMonitor } = dom.window;
    const field = (name) => document.querySelector(`[data-field="${name}"]`);

    smtcMonitor.receive({
      version: 1,
      type: "setMeta",
      payload: {
        appVersion: "1.7.6",
        title: "Song",
        artist: "Artist",
        album: "Album",
        sourceAppUserModelId: "KuGou.exe",
        normalizedSource: "Kugou",
        resolvedSource: "Kugou",
        sessionRevision: 7,
        displayMode: "Lyrics",
        skipLyricSearch: false,
        matchScoreMinimum: 80,
        matchScorePreferred: 95,
        lyricSource: "Kugou",
        lyricAcquisition: "MemoryCache",
        lyricMatchPath: "OfficialDirect",
        lyricFormat: "Krc",
        lyricTiming: "WordTimed",
        lyricTimingProvenance: "ProviderSupplied",
        lyricTranslation: true,
        lyricLookupCount: 1,
        nativeTrackId: "105884474",
        lyricIdentity: "ABCD1234",
        identitySource: "Kugou.Memory",
        officialLookupState: "Succeeded",
        lyricCandidateId: "456",
        playerOffsetMs: 0,
        trackOffsetMs: 50,
        effectiveOffsetMs: 50,
        extensionEnabled: true,
        extensionCapabilities: "Open(On), Favorite(On)",
        playbackOrder: "Unsupported",
        favoriteStatus: "PanelClosed(OnDemand)",
        moduleName: "kugou.dll",
        moduleStatus: "Ready",
        moduleFingerprint: "0x6B113F64/0x2625000",
        moduleLyricHashLayout: true
      }
    });

    smtcMonitor.receive({
      version: 1,
      type: "setTick",
      payload: {
        capturedAtLocal: "19:15:51.613",
        capturedAtUtc: "2026-12-14T11:15:51.613Z",
        isPlaying: true,
        isFallback: false,
        stabilityGateState: "Stable",
        timelineSource: "KugouMemory",
        smtcTimelineMissing: true,
        strategy: "KugouPlayerMemoryTimeline",
        rawMs: 0,
        extrapolatedMs: 0,
        driftMs: 3200,
        selectedMs: 61000,
        lyricPositionMs: 61050,
        lastUpdateAgeMs: 0,
        durationMs: 123000,
        activeLineIndex: 4,
        totalLines: 30,
        activeLineTimestampMs: 60200
      }
    });

    expect(document.querySelector("#clock").textContent).toBe("01:01 / 02:03");
    expect(document.querySelector("#timelineStat").textContent).toBe("酷狗内存");
    expect(document.querySelector("#timelineDot").classList.contains("ok")).toBe(true);
    expect(field("rawPosition").textContent).toBe("—");
    expect(field("extrapolatedPosition").textContent).toBe("—");
    expect(field("driftDelta").textContent).toBe("—");
    expect(field("lyricPosition").textContent).toBe("01:01.050");
    expect(field("activeLine").textContent).toBe("#5/30 · 01:00.200");
    expect(document.querySelector("#updatedAt").textContent).toBe("最后更新 19:15:51.613");

    // Verify DOM node identity is preserved across ticks
    const lyricRowRef = document.querySelector("#lyricsCard .param-row");
    smtcMonitor.receive({
      version: 1,
      type: "setTick",
      payload: {
        capturedAtLocal: "19:15:51.693",
        isPlaying: true,
        timelineSource: "KugouLocalFile",
        smtcTimelineMissing: true,
        strategy: "KugouLocalFileTimeline",
        selectedMs: 62000,
        lyricPositionMs: 62050,
        durationMs: 123000
      }
    });
    expect(document.querySelector("#lyricsCard .param-row")).toBe(lyricRowRef);
    expect(document.querySelector("#timelineStat").textContent).toBe("酷狗本地文件");
    expect(document.querySelector("#timelineDot").classList.contains("warn")).toBe(true);

    // Collapsed details still copied in full
    expect(document.querySelector("#advancedPanel").open).toBe(false);
    document.querySelector("#copyBtn").click();
    const copied = posted.at(-1).payload.text;
    expect(copied).toContain("[ExtensionAndModule]");
    expect(copied).toContain("NativeTrackId: 105884474");
    expect(copied).toContain("OfficialLyricId: ABCD1234");
    expect(copied).toContain("ModuleName: kugou.dll");
    expect(copied).toContain("ModuleFingerprint: 0x6B113F64/0x2625000");
    expect(copied).toContain("LyricHashLayout: true");
    expect(copied).toContain("FavoriteStatus: PanelClosed(OnDemand)");
    expect(copied).toContain("ScoreThreshold: 80/95");
  });

  it("renders cleanly in EN and Zh-Hant without untranslated tokens", async () => {
    for (const locale of ["EN", "Zh-Hant"]) {
      const dom = await createMonitorDom({ locale });
      const { document, smtcMonitor } = dom.window;
      smtcMonitor.setData({
        title: "Link",
        artist: "Jim Yosef",
        resolvedSource: "Netease",
        lyricSource: "Netease",
        lyricAcquisition: "MemoryCache",
        lyricMatchPath: "OfficialDirect",
        strategy: "CommonExtrapolated",
        timelineSource: "NativeSmtc",
        isPlaying: true,
        rawMs: 1000,
        extrapolatedMs: 1050,
        driftMs: 50,
        selectedMs: 1050,
        lastUpdateAgeMs: 50,
        durationMs: 200000
      });
      expect(document.body.textContent, locale).not.toMatch(/\{\{UI_/);
      expect(document.querySelector('[data-field="lyricAcquisition"]').textContent, locale).not.toBe("MemoryCache");
      expect(document.querySelector('[data-field="timelineStrategy"]').textContent, locale).not.toBe("CommonExtrapolated");
    }
  });

  it("ignores malformed, unknown, and invalid inbound messages", async () => {
    const dom = await createMonitorDom();
    const original = dom.window.document.querySelector("#live").textContent;

    dom.window.smtcMonitor.receive(null);
    dom.window.smtcMonitor.receive({ version: 2, type: "setPaused", payload: true });
    dom.window.smtcMonitor.receive({ version: 1, type: "unknown", payload: {} });
    dom.window.smtcMonitor.receive({ version: 1, type: "setPaused", payload: "true" });
    dom.window.smtcMonitor.receive({ version: 1, type: "setMeta", payload: "bad" });
    dom.window.smtcMonitor.receive({ version: 1, type: "setTick", payload: [] });

    expect(dom.window.document.querySelector("#live").textContent).toBe(original);
  });
});
