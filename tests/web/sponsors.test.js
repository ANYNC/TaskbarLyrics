import { readFileSync } from "node:fs";
import { JSDOM } from "jsdom";
import { describe, expect, it } from "vitest";
import { renderSponsors } from "../../site/sponsors/render.mjs";

describe("GitHub Pages sponsor credits", () => {
  it("keeps the README banner valid for standalone image rendering with embedded QR codes", () => {
    const svg = readFileSync("site/sponsors/banner.svg", "utf8");
    const { document } = new JSDOM(svg, { contentType: "image/svg+xml" }).window;
    expect(document.documentElement.localName).toBe("svg");
    expect(document.querySelector("title").textContent).toContain("查看鸣谢");
    const images = [...document.querySelectorAll("image")];
    expect(images).toHaveLength(2);
    for (const img of images) {
      expect(img.getAttribute("href")).toMatch(/^data:image\/png;base64,/);
    }
  });

  it("omits the public list until there are names to publish", () => {
    expect(renderSponsors([])).toBe("");
    expect(renderSponsors({ sponsors: [], early: [], contact: "mailto:1873444247@qq.com" })).toBe("");
  });

  it("shows a name without empty message or date placeholders", () => {
    const list = JSDOM.fragment(renderSponsors([{ name: "小宇" }]));
    expect(list.querySelector("li").textContent.trim()).toBe("小宇");
    expect(list.querySelector("p, time")).toBeNull();
  });

  it("keeps file order, optional dates and literal text", () => {
    const list = JSDOM.fragment(renderSponsors([
      { name: " 🎵 & <b> ", message: "谢谢 <img>", month: "2026-10" },
      { name: "小宇" }
    ]));
    expect([...list.querySelectorAll("strong")].map(el => el.textContent)).toEqual(["🎵 & <b>", "小宇"]);
    expect(list.querySelector(".avatar svg circle")).not.toBeNull();
    expect(list.querySelectorAll("p")).toHaveLength(1);
    expect(list.querySelector("p").textContent).toBe("谢谢 <img>");
    expect(list.querySelector("img, b")).toBeNull();
    expect(list.querySelectorAll("time")).toHaveLength(1);
    expect(list.querySelector("time").dateTime).toBe("2026-10");
  });

  it("keeps dot avatars stable across list edits", () => {
    const entries = [{ name: "山海" }, { name: "Alex" }];
    const avatars = rows => [...JSDOM.fragment(renderSponsors(rows)).querySelectorAll(".avatar")]
      .map(node => node.innerHTML);
    const [a, b] = avatars(entries);
    expect(a).not.toBe(b);
    expect(avatars(entries.reverse())).toEqual([b, a]);
  });

  it("supports local image, https image, and hidden avatars while keeping dot fallbacks", () => {
    const list = JSDOM.fragment(renderSponsors([
      { name: "本地头像", avatar: "avatars/alice.webp" },
      { name: "远程头像", avatar: "https://github.com/octocat.png" },
      { name: "无头像", avatar: false },
      { name: "默认点阵" }
    ]));
    const items = [...list.querySelectorAll("li")];
    expect(items).toHaveLength(4);

    const localImg = items[0].querySelector(".avatar img");
    expect(localImg?.getAttribute("src")).toBe("./avatars/alice.webp");
    expect(items[0].querySelector(".avatar svg")).not.toBeNull();

    const remoteImg = items[1].querySelector(".avatar img");
    expect(remoteImg?.getAttribute("src")).toBe("https://github.com/octocat.png");
    expect(remoteImg?.getAttribute("loading")).toBe("lazy");
    expect(remoteImg?.getAttribute("referrerpolicy")).toBe("no-referrer");
    expect(items[1].querySelector(".avatar svg")).not.toBeNull();

    expect(items[2].querySelector(".avatar")).toBeNull();
    expect(items[3].querySelector(".avatar svg")).not.toBeNull();
    expect(items[3].querySelector(".avatar img")).toBeNull();
  });

  it("falls back to the dot avatar when a custom avatar image fails to load", () => {
    const html = readFileSync("site/sponsors/index.html", "utf8").replace(
      "<!-- Public sponsor list -->",
      renderSponsors([{ name: "小宇", avatar: "https://example.com/missing.png" }])
    );
    const { window } = new JSDOM(html, { runScripts: "outside-only", pretendToBeVisual: true });
    window.matchMedia = () => ({ matches: false, addEventListener() {} });
    window.ResizeObserver = window.IntersectionObserver = class { observe() {} };
    window.document.querySelector("canvas").getContext = () => null;
    window.eval(readFileSync("site/sponsors/motion.js", "utf8"));

    const img = window.document.querySelector(".avatar img");
    expect(img).not.toBeNull();
    img.dispatchEvent(new window.Event("error"));
    expect(window.document.querySelector(".avatar img")).toBeNull();
    expect(window.document.querySelector(".avatar svg")).not.toBeNull();
    window.close();
  });

  function startAnimation({ skipIntro = true, dark = false } = {}) {
    const html = readFileSync("site/sponsors/index.html", "utf8");
    const { window } = new JSDOM(html, { runScripts: "outside-only", pretendToBeVisual: true });
    const canvas = window.document.querySelector("canvas");
    const pulse = window.document.querySelector("#pulse");
    let frame;
    let now = 0;
    const dots = new Map();
    const allDots = [];
    const mediaListeners = new Map();
    window.matchMedia = query => ({
      matches: query.includes("dark") ? dark : false,
      addEventListener(type, fn) {
        if (type === "change") mediaListeners.set(query, fn);
      }
    });
    window.ResizeObserver = window.IntersectionObserver = class { observe() {} };
    window.performance.now = () => now;
    window.requestAnimationFrame = callback => { frame = callback; };
    window.cancelAnimationFrame = () => {};
    canvas.getBoundingClientRect = () => ({ width: 1280, height: 256 });
    const ctx = {
      fillStyle: "",
      globalAlpha: 1,
      setTransform() {},
      beginPath() {},
      fill() {},
      clearRect() {
        dots.clear();
        allDots.length = 0;
      },
      arc(x, y, radius) {
        const entry = { x, y, radius, fill: ctx.fillStyle, alpha: ctx.globalAlpha };
        allDots.push(entry);
        if (Math.abs(y) < .001) dots.set(x, radius);
      }
    };
    canvas.getContext = () => ctx;
    window.eval(readFileSync("site/sponsors/motion.js", "utf8"));
    function advance(ms, stepMs = 40) {
      const until = now + ms;
      while (now < until) {
        now = Math.min(until, now + stepMs);
        frame(now);
      }
    }

    if (skipIntro) advance(1400);
    return { window, advance, pulse, dots, allDots, mediaListeners };
  }

  it("renders native high-refresh frames without a 30fps cap and keeps intro dots in bounds", () => {
    const { window, advance, allDots } = startAnimation({ skipIntro: false });
    // Frame 0 at t=0 fades from 0 instead of flashing static noise.
    expect(allDots.length).toBe(0);
    advance(16, 16);
    expect(allDots.length).toBeGreaterThan(0);
    for (const dot of allDots) {
      expect(Math.abs(dot.y)).toBeLessThan(15.2);
    }
    const afterOneFrame = allDots.length;
    advance(16, 16);
    // Second 16ms frame redraws immediately (60Hz+ instead of waiting for 33ms).
    expect(allDots.length).not.toBe(afterOneFrame);
    window.close();
  });

  it("breathes organically and rebounds on click without enlarging heart dots or moving outer waves", () => {
    const { window, advance, pulse, dots } = startAnimation();
    const snapshot = () => {
      const center = [...dots.keys()].filter(x => Math.abs(x) <= 24);
      expect(center).toHaveLength(49);
      expect(center[0]).toBe(-24);
      expect(center[48]).toBe(24);
      const spacing = center[25];
      for (let x = -10; x <= 10; x++) {
        expect(center[24 + x]).toBeCloseTo(x * spacing);
      }
      const heart = center.slice(15, 34);
      return {
        width: heart.at(-1) - heart[0],
        coreRadius: dots.get(0),
        edgeRadius: dots.get(heart[0])
      };
    };

    // Sample across a full 2.0s organic lub-dub cycle and verify two distinct peaks separated by a trough.
    let peak = 0;
    let trough = Infinity;
    let baseCoreRadius;
    let baseEdgeRadius;
    const widths = [];
    for (let i = 0; i < 40; i++) {
      advance(50);
      const s = snapshot();
      widths.push(s.width);
      if (baseCoreRadius === undefined) {
        baseCoreRadius = s.coreRadius;
        baseEdgeRadius = s.edgeRadius;
      }
      expect(s.coreRadius).toBeCloseTo(baseCoreRadius);
      expect(s.edgeRadius).toBeCloseTo(baseEdgeRadius);
      expect(s.coreRadius).toBeGreaterThan(s.edgeRadius);
      peak = Math.max(peak, s.width);
      trough = Math.min(trough, s.width);
    }
    expect(peak).toBeGreaterThan(trough + 1.0);
    let localPeaks = 0;
    for (let i = 1; i < widths.length - 1; i++) {
      if (widths[i] > widths[i - 1] && widths[i] >= widths[i + 1] && widths[i] > trough + .4) {
        localPeaks++;
      }
    }
    expect(localPeaks).toBeGreaterThanOrEqual(2);

    // Wait for the calm rest phase (t = 4.95s, u ≈ 0.475) before clicking.
    advance(1550);
    const beforeClick = snapshot().width;
    pulse.click();
    advance(80);
    const afterClick = snapshot();
    expect(afterClick.width).toBeGreaterThan(beforeClick + 1.2);
    expect(afterClick.coreRadius).toBeCloseTo(baseCoreRadius);
    advance(190);
    expect(snapshot().width).toBeLessThan(beforeClick);

    // Pausing mid-pulse freezes the exact heart size and resumes cleanly on unpause.
    pulse.click();
    advance(80);
    const expanded = snapshot().width;
    window.document.querySelector("#motion").click();
    expect(snapshot().width).toBeCloseTo(expanded);
    window.document.querySelector("#motion").click();
    advance(200);
    expect(snapshot().width).toBeLessThan(expanded - 1);
    window.close();
  });

  it("freezes the paused waveform as a true live heartbeat snapshot instead of uniform waves", () => {
    const { window, dots, allDots } = startAnimation({ skipIntro: false });
    window.document.querySelector("#motion").click();
    const center = [...dots.keys()].filter(x => Math.abs(x) <= 24);
    const heart = center.slice(15, 34);
    expect(heart.at(-1) - heart[0]).toBeCloseTo(18, 1);

    const columnEnergy = targetX => allDots
      .filter(d => Math.abs(d.x - targetX) < .25 && Math.abs(d.y) >= 3)
      .reduce((sum, d) => sum + d.alpha * d.radius, 0);

    // At PAUSED_FRAME_TIME (3.95s), near-heart baseline (x=18) is calm while the rolling
    // heartbeat crest sits further out around x=38.
    expect(columnEnergy(38)).toBeGreaterThan(columnEnergy(18) * 3);
    window.close();
  });

  it("flashes a restrained warm accent on click and fades back to monochrome ink", () => {
    const { window, advance, pulse, allDots } = startAnimation();
    const heartFill = () => allDots.find(d => Math.abs(d.x) < .01 && Math.abs(d.y) < .01).fill;
    const isWarm = fill => {
      const [r, g, b] = fill.match(/\d+/g).map(Number);
      return r - b > 30 && r - g > 30;
    };

    expect(isWarm(heartFill())).toBe(false);
    pulse.click();
    advance(50);
    expect(isWarm(heartFill())).toBe(true);
    // Contour-hugging outer feathering picks up warm glow right outside the lower edge.
    const outerDot = allDots.find(d => Math.abs(d.x) < .2 && d.y > 10.5 && d.y < 12.6);
    expect(outerDot).toBeDefined();
    expect(isWarm(outerDot.fill)).toBe(true);
    advance(2200);
    expect(isWarm(heartFill())).toBe(false);
    window.close();
  });

  it("supports press-and-hold charging and stronger resonance on release", () => {
    const { window, advance, pulse, dots } = startAnimation();
    const heartWidth = () => {
      const center = [...dots.keys()].filter(x => Math.abs(x) <= 24);
      const heart = center.slice(15, 34);
      return heart.at(-1) - heart[0];
    };

    // Settle near rest trough.
    advance(600);
    const rest = heartWidth();
    pulse.dispatchEvent(new window.Event("pointerdown"));
    advance(400);
    const squeezed = heartWidth();
    expect(squeezed).toBeLessThan(rest - .3);

    pulse.dispatchEvent(new window.Event("pointerup"));
    advance(80);
    const chargedBurst = heartWidth();
    expect(chargedBurst).toBeGreaterThan(rest + 1.5);
    window.close();
  });

  it("pumps the side waveforms with a propagating heartbeat envelope", () => {
    const { window, advance, allDots } = startAnimation();
    const columnEnergy = targetX => allDots
      .filter(d => Math.abs(d.x - targetX) < .25 && Math.abs(d.y) >= 2)
      .reduce((sum, d) => sum + d.alpha * d.radius, 0);

    // Sample a near column (x=18, ~0.375s after heart) and an outer column (x=46, ~1.54s after heart)
    // across one full 2.35s cycle: both modulate meaningfully and peak at different times.
    let nearPeak = 0;
    let nearPeakStep = 0;
    let nearTrough = Infinity;
    let farPeak = 0;
    let farPeakStep = 0;
    for (let step = 0; step < 47; step++) {
      advance(50);
      const near = columnEnergy(18);
      const far = columnEnergy(46);
      if (near > nearPeak) { nearPeak = near; nearPeakStep = step; }
      if (near < nearTrough) nearTrough = near;
      if (far > farPeak) { farPeak = far; farPeakStep = step; }
    }
    expect(nearPeak).toBeGreaterThan(nearTrough * 1.45);
    expect(Math.abs(nearPeakStep - farPeakStep)).toBeGreaterThan(4);
    window.close();
  });

  it("pumps a visible traveling wave crest behind the fast click ripple", () => {
    const idle = startAnimation();
    const clicked = startAnimation();
    const columnHeight = (dotsList, targetX) => dotsList
      .filter(d => Math.abs(d.x - targetX) < .25 && Math.abs(d.y) >= 3)
      .reduce((sum, d) => sum + d.alpha * d.radius, 0);

    clicked.pulse.click();
    // At 780ms after click, fast ripple is at x=37.4 while the pumped wave crest sits around x=21.8.
    idle.advance(780);
    clicked.advance(780);
    const idleEnergy = columnHeight(idle.allDots, 22);
    const clickedEnergy = columnHeight(clicked.allDots, 22);
    expect(clickedEnergy).toBeGreaterThan(idleEnergy * 1.4);
    idle.window.close();
    clicked.window.close();
  });

  it("joins the heart to both waves without a blank column or a sharp size change", () => {
    const { window, advance, pulse, dots } = startAnimation();
    function checkJoin() {
      const row = [...dots].filter(([x]) => Math.abs(x) <= 24);
      for (const direction of [-1, 1]) {
        let previous = row[24 + direction * 9][1];
        for (let x = 10; x <= 17; x++) {
          const radius = row[24 + direction * x][1];
          expect(radius).toBeGreaterThan(.18);
          expect(Math.abs(radius - previous)).toBeLessThan(.08);
          previous = radius;
        }
      }
    }
    checkJoin();
    advance(1000);
    checkJoin();
    pulse.click();
    advance(100);
    checkJoin();
    window.close();
  });

  it("keeps three quick taps visually separated", () => {
    const { window, advance, pulse, dots } = startAnimation();
    pulse.click();
    advance(150);
    pulse.click();
    advance(150);
    pulse.click();
    advance(500);
    // At 48 cells/s the fronts are at 24, 31.2 and 38.4 cells.
    for (const x of [24, 31, 38]) {
      expect(dots.get(x)).toBeGreaterThan(dots.get(28) + .06);
      expect(dots.get(x)).toBeGreaterThan(dots.get(35) + .06);
    }
    window.close();
  });

  it("keeps earlier ripples moving after another click and lets both fade", () => {
    const { window, advance, pulse, dots } = startAnimation();
    pulse.click();
    advance(500);
    pulse.click();
    advance(500);
    // At 48 cells per second the peaks should be 48 and 24 cells from the heart.
    expect(dots.get(48)).toBeGreaterThan(dots.get(36));
    expect(dots.get(24)).toBeGreaterThan(dots.get(36));
    expect(dots.get(48)).toBeLessThan(dots.get(24));
    advance(2500);
    expect(dots.get(48)).toBeCloseTo(dots.get(36));
    expect(dots.get(24)).toBeCloseTo(dots.get(36));
    window.close();
  });

  it("follows system color-scheme changes until the user manually toggles theme", () => {
    const { window, mediaListeners } = startAnimation({ dark: false });
    const root = window.document.documentElement;
    const onDarkChange = mediaListeners.get("(prefers-color-scheme: dark)");
    expect(root.classList.contains("dark")).toBe(false);
    onDarkChange({ matches: true });
    expect(root.classList.contains("dark")).toBe(true);
    window.document.querySelector("#theme").click();
    expect(root.classList.contains("dark")).toBe(false);
    onDarkChange({ matches: true });
    expect(root.classList.contains("dark")).toBe(false);
    window.close();
  });

  it("renders optional profile urls and separates normal sponsors from early masked capsules", () => {
    const html = renderSponsors({
      contact: "mailto:1873444247@qq.com",
      sponsors: [
        { name: "林声", month: "2026-12", message: "任务栏歌词太顺手了", url: "https://github.com/linsheng" },
        { name: "小宇", month: "2026-11" }
      ],
      early: [
        { name: "*明", month: "2026-08", message: "软件很好用！" },
        { name: "*华", month: "2026-07" }
      ]
    });
    const frag = JSDOM.fragment(html);
    const groups = [...frag.querySelectorAll(".sponsor-group")];
    expect(groups).toHaveLength(2);
    expect(groups[0].querySelector(".group-count")?.textContent).toBe("02");
    expect(groups[0].querySelector(".group-rule")).not.toBeNull();

    const profileLink = groups[0].querySelector("a.sponsor-link");
    expect(profileLink?.getAttribute("href")).toBe("https://github.com/linsheng");
    expect(profileLink?.querySelector("strong")?.textContent).toBe("林声");
    expect(profileLink?.querySelector(".link-icon")).not.toBeNull();

    const earlyList = groups[1].querySelector("ol.early-grid");
    expect(earlyList).not.toBeNull();
    expect(groups[1].querySelector(".group-head h2")?.textContent).toBe("未署名赞赏");
    expect(earlyList.querySelectorAll("li")).toHaveLength(2);
    expect(earlyList.querySelector("li p")?.textContent).toBe("软件很好用！");
    const contactLink = groups[1].querySelector("a.contact-link");
    expect(contactLink?.getAttribute("href")).toBe("mailto:1873444247@qq.com");
    expect(contactLink?.textContent).toBe("1873444247@qq.com");
    expect(contactLink?.hasAttribute("target")).toBe(false);
    expect(groups[1].querySelector(".group-note br")).toBeNull();
    expect(groups[1].querySelector(".group-note")?.textContent).toContain("赞赏时未备注 ID，仅存有收款脱敏记录");
    expect(groups[1].querySelector(".group-note")?.textContent).toContain("补全赞赏信息（个人 ID 或 GitHub 账号）");
  });

  it("auto-fills GitHub username and avatar only when name or avatar is not explicitly provided", () => {
    const frag = JSDOM.fragment(renderSponsors([
      { url: "https://github.com/octocat/", month: "2026-12" },
      { name: "显式昵称", url: "https://github.com/ANYNC" },
      { url: "https://github.com/torvalds", avatar: false },
      { name: "自定义图", url: "https://github.com/octocat", avatar: "avatars/custom.webp" },
      { name: "仓库链接", url: "https://github.com/ANYNC/TaskbarLyrics" }
    ]));
    const items = [...frag.querySelectorAll("li")];
    expect(items).toHaveLength(5);

    // 1. Both name and avatar inferred from GitHub profile URL
    expect(items[0].querySelector("strong")?.textContent).toBe("octocat");
    expect(items[0].querySelector(".avatar img")?.getAttribute("src")).toBe("https://github.com/octocat.png?size=96");

    // 2. Explicit name preserved, avatar inferred
    expect(items[1].querySelector("strong")?.textContent).toBe("显式昵称");
    expect(items[1].querySelector(".avatar img")?.getAttribute("src")).toBe("https://github.com/ANYNC.png?size=96");

    // 3. Name inferred, explicit avatar:false respected
    expect(items[2].querySelector("strong")?.textContent).toBe("torvalds");
    expect(items[2].querySelector(".avatar")).toBeNull();

    // 4. Explicit local avatar preserved over GitHub auto avatar
    expect(items[3].querySelector(".avatar img")?.getAttribute("src")).toBe("./avatars/custom.webp");

    // 5. Repo URL does not auto-infer profile avatar
    expect(items[4].querySelector(".avatar img")).toBeNull();
    expect(items[4].querySelector(".avatar svg")).not.toBeNull();
  });

  it("copies the contact email on click and shows temporary feedback", async () => {
    const html = readFileSync("site/sponsors/index.html", "utf8").replace(
      "<!-- Public sponsor list -->",
      renderSponsors({ contact: "mailto:1873444247@qq.com", early: [{ name: "*明" }] })
    );
    const { window } = new JSDOM(html, { runScripts: "outside-only", pretendToBeVisual: true });
    window.matchMedia = () => ({ matches: false, addEventListener() {} });
    window.ResizeObserver = window.IntersectionObserver = class { observe() {} };
    window.document.querySelector("canvas").getContext = () => null;
    const copied = [];
    Object.defineProperty(window.navigator, "clipboard", {
      value: { writeText: async text => { copied.push(text); } }
    });
    window.eval(readFileSync("site/sponsors/motion.js", "utf8"));

    const link = window.document.querySelector(".contact-email");
    const click = new window.MouseEvent("click", { bubbles: true, cancelable: true });
    link.dispatchEvent(click);
    await new Promise(resolve => setTimeout(resolve, 0));
    expect(click.defaultPrevented).toBe(true);
    expect(copied).toEqual(["1873444247@qq.com"]);
    expect(link.classList.contains("copied")).toBe(true);
    expect(link.dataset.feedback).toBe("已复制");
    window.close();
  });

  it("opens and closes the support modal with both payment QR codes", () => {
    const html = readFileSync("site/sponsors/index.html", "utf8");
    const { window } = new JSDOM(html, { runScripts: "outside-only", pretendToBeVisual: true });
    window.matchMedia = () => ({ matches: false, addEventListener() {} });
    window.ResizeObserver = window.IntersectionObserver = class { observe() {} };
    window.document.querySelector("canvas").getContext = () => null;
    window.eval(readFileSync("site/sponsors/motion.js", "utf8"));

    const dialog = window.document.querySelector("#donate-dialog");
    const openBtn = window.document.querySelector("#donate-open");
    const closeBtn = window.document.querySelector("#donate-close");
    expect(dialog.hasAttribute("open")).toBe(false);
    expect([...dialog.querySelectorAll(".modal-qr img")].map(el => el.getAttribute("src")))
      .toEqual(["./qr-wechat.png", "./qr-alipay.png"]);

    openBtn.click();
    expect(dialog.hasAttribute("open")).toBe(true);
    closeBtn.click();
    expect(dialog.hasAttribute("open")).toBe(false);
    window.close();
  });

  it("ignores top-level _example and $comment documentation fields", () => {
    const html = renderSponsors({
      $comment: "file note",
      _example: {
        name: "示例昵称",
        month: "not-a-date",
        message: "不会被渲染",
        avatar: "avatars/does-not-exist.png",
        url: "https://github.com/example"
      },
      contact: "mailto:1873444247@qq.com",
      sponsors: [{ name: "真实朋友", month: "2026-12" }],
      early: []
    });
    const frag = JSDOM.fragment(html);
    expect([...frag.querySelectorAll("strong")].map(el => el.textContent)).toEqual(["真实朋友"]);
    expect(html).not.toContain("示例昵称");
    expect(html).not.toContain("不会被渲染");
  });

  it("opens an HTTPS contact link in a separate tab", () => {
    const contact = "https://example.org/contact";
    const frag = JSDOM.fragment(renderSponsors({ contact, early: [{ name: "*明" }] }));
    const link = frag.querySelector(".group-note a");
    expect(link.getAttribute("href")).toBe(contact);
    expect(link.textContent).toBe("联系我");
    expect(link.target).toBe("_blank");
    expect(link.rel).toBe("noopener noreferrer");
  });

  it("supports plain-text contact hint when contact is omitted", () => {
    const frag = JSDOM.fragment(renderSponsors({
      contact: "",
      sponsors: [],
      early: [{ name: "*舟", month: "2026-06" }]
    }));
    expect(frag.querySelector("ol.early-grid")).not.toBeNull();
    expect(frag.querySelector("a.contact-link")).toBeNull();
    expect(frag.querySelector(".group-note")?.textContent).toContain("联系我");
  });

  it.each([null, {}, { name: " " }, { name: "a", month: "2026-13" },
    { name: "a", message: 42 }, { name: "a", amount: 1 },
    { name: "a", avatar: "" }, { name: "a", avatar: true }, { name: "a", avatar: 123 },
    { name: "a", avatar: "http://example.com/a.png" },
    { name: "a", avatar: "javascript:alert(1)" },
    { name: "a", avatar: "avatars/../secret.png" },
    { name: "a", avatar: "/etc/passwd" },
    { name: "a", url: "" },
    { name: "a", url: "http://github.com/test" },
    { name: "a", url: "javascript:alert(1)" },
    { url: "https://example.com" },
    { url: "https://github.com/ANYNC/TaskbarLyrics" }])("rejects invalid entries (%j)", entry => {
    expect(() => renderSponsors([{ name: "b" }, entry])).toThrow("第 2 项");
  });

  it.each([
    { extra: [] },
    { contact: "http://example.com" },
    { contact: "javascript:alert(1)" },
    { earlyStyle: "grid" },
    { sponsors: "not-array" }
  ])("rejects invalid top-level config (%j)", config => {
    expect(() => renderSponsors(config)).toThrow();
  });
});
