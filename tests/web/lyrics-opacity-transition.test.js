import { describe, expect, it, vi } from "vitest";
import { loadLyricsAssets, createLyricsDom, runLyricsScripts } from "./helpers/lyrics-dom.js";

describe("lyric roll opacity continuity", () => {
  it.each(["complete", "cancel"])("seeds the visible opacity before rolling and clears it on %s", async ending => {
    const assets = await loadLyricsAssets();
    const dom = createLyricsDom(assets.html);
    try {
      const { window } = dom;
      const current = window.document.querySelector("#currentLine");
      const next = window.document.querySelector("#nextLine");
      const track = window.document.querySelector("#track");
      const getComputedStyle = window.getComputedStyle.bind(window);
      let rolling = false;
      window.getComputedStyle = element => {
        const style = getComputedStyle(element);
        if (element !== next) return style;
        return new Proxy(style, {
          get(target, property) {
            // Simulate a secondary opacity still interpolating toward its
            // target. The roll must begin from what is actually visible.
            if (property === "opacity") return rolling ? next.style.opacity || "0.643" : "0.643";
            const value = Reflect.get(target, property, target);
            return typeof value === "function" ? value.bind(target) : value;
          }
        });
      };
      let now = 0;
      let sequence = 0;
      const frames = new Map();
      vi.spyOn(window.performance, "now").mockImplementation(() => now);
      window.requestAnimationFrame = callback => { frames.set(++sequence, callback); return sequence; };
      window.cancelAnimationFrame = id => frames.delete(id);
      const advance = timestamp => {
        now = timestamp;
        const pending = Array.from(frames.values());
        frames.clear();
        pending.forEach(callback => callback(timestamp));
      };
      runLyricsScripts(dom, assets);
      const receive = (index, trackId = "opacity", animateTransition = true) => window.taskbarLyrics.receive({
        version: 1, type: "lyrics", payload: {
          current: index === 0 ? "First line" : "Second line",
          next: index === 0 ? "Second line" : "Third line",
          currentLineIndex: index, trackId, isPlaying: true, progress: 0.2, animateTransition
        }
      });
      receive(0, "opacity", false);
      receive(1);
      rolling = true;
      expect(Number(current.style.opacity)).toBe(0.98);
      expect(Number(next.style.opacity)).toBe(0.643);
      advance(0);
      expect(current.classList.contains("leaving")).toBe(true);
      expect(Number(current.style.opacity)).toBe(0.98);
      expect(Number(next.style.opacity)).toBe(0.643);
      advance(16);
      expect(Number(current.style.opacity)).toBeLessThanOrEqual(0.98);
      expect(Number(current.style.opacity)).toBeGreaterThan(0);
      expect(Number(next.style.opacity)).toBeGreaterThanOrEqual(0.643);
      if (ending === "complete") {
        advance(560);
        expect(Number(current.style.opacity)).toBe(0);
        expect(Number(next.style.opacity)).toBe(0.98);
        const event = new window.Event("transitionend", { bubbles: true });
        Object.defineProperty(event, "propertyName", { value: "transform" });
        track.dispatchEvent(event);
      } else {
        receive(0, "replacement", false);
      }
      expect(track.classList.contains("animating")).toBe(false);
      expect(current.style.opacity).toBe("");
      expect(next.classList.contains("promoting")).toBe(false);
      expect(Number(next.style.opacity)).toBe(0.72);
    } finally {
      dom.window.close();
    }
  });

  it("keeps the secondary line opacity constant across progress updates and standard roll handoff", async () => {
    const assets = await loadLyricsAssets();
    const dom = createLyricsDom(assets.html);
    try {
      const { window } = dom;
      const next = window.document.querySelector("#nextLine");
      const incoming = window.document.querySelector("#incomingLine");
      const track = window.document.querySelector("#track");
      let now = 0;
      let sequence = 0;
      const frames = new Map();
      vi.spyOn(window.performance, "now").mockImplementation(() => now);
      window.requestAnimationFrame = callback => { frames.set(++sequence, callback); return sequence; };
      window.cancelAnimationFrame = id => frames.delete(id);
      const advance = timestamp => {
        now = timestamp;
        const pending = Array.from(frames.values());
        frames.clear();
        pending.forEach(callback => callback(timestamp));
      };
      runLyricsScripts(dom, assets);
      const send = payload => window.taskbarLyrics.receive({ version: 1, type: "lyrics", payload });

      send({
        current: "First line", next: "Second line",
        currentLineIndex: 0, trackId: "constant-secondary", isPlaying: true, progress: 0.05, animateTransition: false
      });
      expect(Number(next.style.opacity)).toBe(0.72);

      // Advancing to the end of the line must not dim the secondary line.
      for (const progress of [0.35, 0.7, 0.98]) {
        send({
          current: "First line", next: "Second line",
          currentLineIndex: 0, trackId: "constant-secondary", isPlaying: true, progress
        });
        expect(Number(next.style.opacity)).toBe(0.72);
      }

      // Rolling to the next line must keep the entering secondary line at the same 0.72 rest opacity.
      send({
        current: "Second line", next: "Third line",
        currentLineIndex: 1, trackId: "constant-secondary", isPlaying: true, progress: 0.02
      });
      expect(Number(incoming.style.opacity)).toBe(0.72);
      advance(0);
      advance(280);
      expect(Number(incoming.style.opacity)).toBe(0.72);
      advance(560);
      expect(Number(incoming.style.opacity)).toBe(0.72);

      const event = new window.Event("transitionend", { bubbles: true });
      Object.defineProperty(event, "propertyName", { value: "transform" });
      track.dispatchEvent(event);

      expect(track.classList.contains("animating")).toBe(false);
      expect(incoming.style.opacity).toBe("");
      expect(Number(next.style.opacity)).toBe(0.72);

      // Post-roll progress patches must keep the settled secondary line constant.
      send({
        current: "Second line", next: "Third line",
        currentLineIndex: 1, trackId: "constant-secondary", isPlaying: true, progress: 0.12
      });
      expect(Number(next.style.opacity)).toBe(0.72);
    } finally {
      dom.window.close();
    }
  });

  it("keeps translation-pair handoff opacity constant when entering an untranslated line", async () => {
    const assets = await loadLyricsAssets();
    const dom = createLyricsDom(assets.html);
    try {
      const { window } = dom;
      const next = window.document.querySelector("#nextLine");
      const incomingTranslationLine = window.document.querySelector("#incomingTranslationLine");
      const track = window.document.querySelector("#track");
      const frames = [];
      window.requestAnimationFrame = callback => { frames.push(callback); return frames.length; };
      window.cancelAnimationFrame = () => {};
      const flush = () => {
        const pending = frames.splice(0, frames.length);
        pending.forEach(callback => callback(0));
      };
      runLyricsScripts(dom, assets);
      const send = payload => window.taskbarLyrics.receive({ version: 1, type: "lyrics", payload });

      send({
        current: "Line 1", next: "Line 2", currentTranslation: "译一", nextTranslation: "",
        translationMode: true, currentLineIndex: 0, trackId: "pair-to-preview",
        isPlaying: true, progress: 0.95, animateTransition: false
      });
      expect(next.style.opacity).toBe("");

      send({
        current: "Line 2", next: "Line 3", currentTranslation: "", nextTranslation: "",
        translationMode: true, currentLineIndex: 1, trackId: "pair-to-preview",
        isPlaying: true, progress: 0.05
      });
      expect(Number(incomingTranslationLine.style.opacity)).toBe(0.72);
      flush();
      flush();
      const event = new window.Event("transitionend", { bubbles: true });
      Object.defineProperty(event, "propertyName", { value: "transform" });
      track.dispatchEvent(event);

      expect(Number(next.style.opacity)).toBe(0.72);
    } finally {
      dom.window.close();
    }
  });
});
