import { readFile } from "node:fs/promises";
import { JSDOM } from "./helpers/localized-dom.js";
import { describe, expect, it } from "vitest";

const pageUrl = new URL("../../TaskbarLyrics.App/Web/SpectrumTuning/index.html", import.meta.url);

async function createTuningPage() {
  const html = await readFile(pageUrl, "utf8");
  const dom = new JSDOM(html, { runScripts: "outside-only" });
  const sent = [];
  dom.window.chrome = { webview: { postMessage: message => sent.push(JSON.parse(message)) } };
  dom.window.matchMedia = () => ({ matches: false, addEventListener() {} });
  dom.window.ResizeObserver = class { observe() {} };
  dom.window.HTMLCanvasElement.prototype.getContext = () => ({ setTransform() {} });
  dom.window.requestAnimationFrame = () => 1;
  dom.window.eval(dom.window.document.querySelector("script").textContent);

  const document = dom.window.document;
  const rowFor = label => [...document.querySelectorAll("#sliders .row")]
    .find(row => row.querySelector(".label-text")?.textContent === label);
  return { dom, document, sent, rowFor };
}

describe("spectrum tuning defaults and help", () => {
  it("restores each frequency default while keeping the adjustable range", async () => {
    const { dom, sent, rowFor } = await createTuningPage();
    dom.window.spectrumTuning.setSettings({ MinFrequency: 35, MaxFrequency: 5000 });

    const minimum = rowFor("最低频率");
    const maximum = rowFor("最高频率");
    expect(minimum.querySelector(".value").textContent).toBe("35 Hz");
    expect(maximum.querySelector(".value").textContent).toBe("5000 Hz");

    minimum.querySelector(".reset").click();
    expect(minimum.querySelector(".value").textContent).toBe("28 Hz");
    expect(sent.at(-1)).toEqual({ type: "update", key: "MinFrequency", value: 28 });

    maximum.querySelector(".reset").click();
    expect(maximum.querySelector(".value").textContent).toBe("4000 Hz");
    expect(sent.at(-1)).toEqual({ type: "update", key: "MaxFrequency", value: 4000 });

    const frequencyHelp = minimum.querySelector(".label-text").dataset.tip;
    expect(frequencyHelp).toContain("范围 20–20000 · 默认 28");

    dom.window.document.querySelector("#resetBtn").click();
    expect(sent.at(-1)).toEqual({ type: "reset" });
  });

  it("restores a frequency default even when the other bound conflicts", async () => {
    const { dom, sent, rowFor } = await createTuningPage();
    const minimum = rowFor("最低频率");
    const maximum = rowFor("最高频率");

    dom.window.spectrumTuning.setSettings({ MinFrequency: 20, MaxFrequency: 25 });
    minimum.querySelector(".reset").click();
    expect(minimum.querySelector(".value").textContent).toBe("28 Hz");
    expect(maximum.querySelector(".value").textContent).toBe("4000 Hz");
    expect(sent.at(-1)).toEqual({
      type: "updateAll",
      values: { MinFrequency: 28, MaxFrequency: 4000 }
    });

    dom.window.spectrumTuning.setSettings({ MinFrequency: 5000, MaxFrequency: 6000 });
    maximum.querySelector(".reset").click();
    expect(minimum.querySelector(".value").textContent).toBe("28 Hz");
    expect(maximum.querySelector(".value").textContent).toBe("4000 Hz");
    expect(sent.at(-1)).toEqual({
      type: "updateAll",
      values: { MaxFrequency: 4000, MinFrequency: 28 }
    });
  });

  it("shows the custom help overlay on hover and keyboard focus", async () => {
    const { dom, document, rowFor } = await createTuningPage();
    const tip = rowFor("最低频率").querySelector(".label-text");
    const tooltip = document.querySelector("#parameterTooltip");
    expect(document.querySelectorAll(".info-tip")).toHaveLength(0);
    expect(document.querySelectorAll("#sliders .row .label-text[data-tip]")).toHaveLength(
      document.querySelectorAll("#sliders .row").length);
    expect(tooltip.parentElement).toBe(document.body);

    tip.dispatchEvent(new dom.window.Event("pointerover", { bubbles: true }));
    expect(tooltip.dataset.state).toBe("open");
    expect(tooltip.textContent).toContain("默认 28");
    expect(tip.getAttribute("aria-describedby")).toBe("parameterTooltip");

    document.dispatchEvent(new dom.window.KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
    expect(tooltip.dataset.state).toBe("closed");
    expect(tip.hasAttribute("aria-describedby")).toBe(false);

    tip.focus();
    expect(tooltip.dataset.state).toBe("open");
    tip.blur();
    expect(tooltip.dataset.state).toBe("closed");

    const note = document.querySelector(".toolbar-note-text");
    expect(note.hasAttribute("title")).toBe(false);
    note.dispatchEvent(new dom.window.Event("pointerover", { bubbles: true }));
    expect(tooltip.dataset.state).toBe("open");
    expect(tooltip.textContent).toBe("频谱效果持续优化中，欢迎向作者反馈更合适的参数方案。");
    expect(note.getAttribute("aria-describedby")).toBe("parameterTooltip");
  });

  it("defaults bar opacity to primary lyric alignment and restores it on reset", async () => {
    const { dom, sent, rowFor } = await createTuningPage();
    const opacityRow = rowFor("柱子透明度");

    expect(opacityRow.querySelector(".value").textContent).toBe("1");
    expect(opacityRow.querySelector(".label-text").dataset.tip).toContain("范围 0.2–1 · 默认 1");

    dom.window.spectrumTuning.setSettings({ BarOpacity: 0.65 });
    expect(opacityRow.querySelector(".value").textContent).toBe("0.65");

    opacityRow.querySelector(".reset").click();
    expect(opacityRow.querySelector(".value").textContent).toBe("1");
    expect(sent.at(-1)).toEqual({ type: "update", key: "BarOpacity", value: 1 });
  });
});
