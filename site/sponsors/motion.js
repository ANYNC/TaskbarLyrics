(() => {
  const root = document.documentElement;
  const theme = document.querySelector("#theme");
  const systemDark = matchMedia("(prefers-color-scheme: dark)");
  const reduced = matchMedia("(prefers-reduced-motion: reduce)");
  const canvas = document.querySelector("canvas");
  const ctx = canvas.getContext("2d");
  const motion = document.querySelector("#motion");
  const pulse = document.querySelector("#pulse");

  function setLabel(button, label) {
    button.title = label;
    button.setAttribute("aria-label", label);
  }

  function parseRgb(color, fallback) {
    const parts = color.match(/\d+/g);
    return parts && parts.length >= 3 ? parts.slice(0, 3).map(Number) : fallback;
  }

  const PALETTE_STEPS = 16;
  const palette = new Array(PALETTE_STEPS + 1);
  let ink = "#111111";
  let manualTheme = false;

  function buildPalette(dark) {
    const base = parseRgb(getComputedStyle(root).color, dark ? [250, 250, 250] : [17, 17, 17]);
    const accent = dark ? [255, 84, 110] : [235, 47, 76];
    ink = `rgb(${base[0]}, ${base[1]}, ${base[2]})`;
    palette[0] = ink;
    for (let i = 1; i <= PALETTE_STEPS; i++) {
      const linear = i / PALETTE_STEPS;
      // Lift chroma so mid-decay rose stays luminous and clean rather than muddy.
      const k = Math.pow(linear, dark ? .82 : .68);
      const r = Math.round(base[0] + (accent[0] - base[0]) * k);
      const g = Math.round(base[1] + (accent[1] - base[1]) * k);
      const b = Math.round(base[2] + (accent[2] - base[2]) * k);
      palette[i] = `rgb(${r}, ${g}, ${b})`;
    }
  }

  function setTheme(dark) {
    root.style.colorScheme = dark ? "dark" : "light";
    root.classList.toggle("dark", dark);
    setLabel(theme, dark ? "切换到浅色" : "切换到深色");
    buildPalette(dark);
  }

  for (const img of document.querySelectorAll(".avatar img")) {
    const clearBroken = () => img.remove();
    const markLoaded = () => img.parentElement?.classList.add("loaded");
    img.addEventListener("error", clearBroken, { once: true });
    img.addEventListener("load", markLoaded, { once: true });
    if (img.complete) {
      if (img.naturalWidth > 0) markLoaded();
      else clearBroken();
    }
  }

  async function copyText(text) {
    if (navigator.clipboard?.writeText) {
      try {
        await navigator.clipboard.writeText(text);
        return true;
      } catch {
        // Fall through to legacy selection copy (e.g., local file:// preview).
      }
    }
    const probe = document.createElement("textarea");
    probe.value = text;
    probe.setAttribute("readonly", "");
    probe.style.cssText = "position:fixed;opacity:0;pointer-events:none";
    document.body.append(probe);
    probe.select();
    let ok = false;
    try { ok = document.execCommand("copy"); } catch { ok = false; }
    probe.remove();
    return ok;
  }

  for (const link of document.querySelectorAll(".contact-email")) {
    let resetTimer;
    link.addEventListener("click", async event => {
      const email = link.dataset.email || link.textContent.trim();
      if (!email) return;
      event.preventDefault();
      if (await copyText(email)) {
        clearTimeout(resetTimer);
        link.dataset.feedback = "已复制";
        link.classList.add("copied");
        resetTimer = setTimeout(() => link.classList.remove("copied"), 1800);
      } else {
        location.href = link.href;
      }
    });
  }

  const donateOpen = document.querySelector("#donate-open");
  const donateDialog = document.querySelector("#donate-dialog");
  const donateClose = document.querySelector("#donate-close");
  if (donateOpen && donateDialog) {
    donateOpen.addEventListener("click", () => {
      if (typeof donateDialog.showModal === "function") {
        donateDialog.showModal();
      } else {
        donateDialog.setAttribute("open", "");
      }
      donateDialog.focus();
    });
    const closeDonate = () => {
      if (typeof donateDialog.close === "function") {
        donateDialog.close();
      } else {
        donateDialog.removeAttribute("open");
      }
    };
    donateClose?.addEventListener("click", closeDonate);
    donateDialog.addEventListener("click", event => {
      if (event.target === donateDialog) closeDonate();
    });
  }

  theme.hidden = false;
  setTheme(systemDark.matches);
  theme.addEventListener("click", () => {
    manualTheme = true;
    setTheme(!root.classList.contains("dark"));
    if (ctx) draw();
  });
  systemDark.addEventListener?.("change", event => {
    if (manualTheme) return;
    setTheme(event.matches);
    if (ctx) draw();
  });

  if (!ctx) return;
  canvas.hidden = false;
  document.querySelector(".fallback").remove();

  // Heart half-widths and top cleft, aligned vertically so its centroid sits on y = 0.
  const widths = [6, 8, 9, 10, 10, 10, 10, 9, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0];
  const notch = [4, 2, 1];
  const topRow = -7;
  const rows = 16;
  const middleWidth = widths[-topRow];
  const maxWidth = 10;

  function isHeartCell(x, y) {
    const row = y - topRow;
    if (row < 0 || row >= widths.length) return false;
    const distance = Math.abs(x);
    return distance <= widths[row] && distance >= (notch[row] ?? 0);
  }

  // Precompute interior depth (0 = perimeter, 1 = core), tight contour aura (1~3 cells),
  // and wider burst-only dot-matrix bloom (1~4.4 cells) for luminous peak feedback.
  const auraRange = maxWidth + 5;
  const auraStride = auraRange + 1;
  const heartDepth = new Float32Array(31 * (maxWidth + 1));
  const heartMask = new Uint8Array(31 * (maxWidth + 1));
  const heartAura = new Float32Array(31 * auraStride);
  const heartBloom = new Float32Array(31 * auraStride);
  for (let y = -15; y <= 15; y++) {
    for (let d = 0; d <= auraRange; d++) {
      const inside = d <= maxWidth && isHeartCell(d, y);
      if (inside) {
        const idx = (y + 15) * (maxWidth + 1) + d;
        heartMask[idx] = 1;
        let minEdge = 4;
        for (let dy = -3; dy <= 3; dy++) {
          for (let dx = -3; dx <= 3; dx++) {
            if (!isHeartCell(d + dx, y + dy)) {
              const dist = Math.hypot(dx, dy);
              if (dist < minEdge) minEdge = dist;
            }
          }
        }
        heartDepth[idx] = Math.min(1, Math.max(0, (minEdge - 1) / 2.6));
      } else {
        let minContour = 5;
        for (let dy = -4; dy <= 4; dy++) {
          for (let dx = -4; dx <= 4; dx++) {
            if (isHeartCell(d + dx, y + dy)) {
              const dist = Math.hypot(dx, dy);
              if (dist < minContour) minContour = dist;
            }
          }
        }
        if (minContour <= 4.6) {
          const slot = (y + 15) * auraStride + d;
          if (minContour <= 3.2) {
            heartAura[slot] = Math.exp(-(((minContour - .9) / 1.15) ** 2));
          }
          heartBloom[slot] = Math.exp(-(((minContour - .95) / 1.95) ** 2));
        }
      }
    }
  }

  const rowFade = new Float32Array(31);
  for (let y = -15; y <= 15; y++) rowFade[y + 15] = 1 - (y / rows) ** 2;

  const PAUSED_FRAME_TIME = 3.37;
  let step, columns;
  let elapsed = reduced.matches ? PAUSED_FRAME_TIME : 0;
  const wavefronts = [];
  const MAX_WAVEFRONTS = 12;
  let hover = 0;
  let paused = reduced.matches;
  let hasInteracted = paused;
  let pointer = null;

  // Press-and-hold charging, damped spring heart thump, combo resonance, and warm accent decay.
  let pressing = false;
  let pressTime = 0;
  let charge = 0;
  let springPos = 0;
  let springVel = 0;
  let resonance = 0;
  let heartWarmth = 0;
  let suppressClickUntil = -Infinity;
  let lastClickTime = -10;

  function resize() {
    const { width, height } = canvas.getBoundingClientRect();
    if (!width || !height) return;
    const ratio = Math.min(devicePixelRatio, 2);
    canvas.width = Math.round(width * ratio);
    canvas.height = Math.round(height * ratio);
    step = height / 32;
    columns = Math.ceil(width / (2 * step));
    ctx.setTransform(ratio * step, 0, 0, ratio * step, canvas.width / 2, canvas.height / 2);
    draw();
  }

  function falloff(distance) {
    return Math.exp(-distance * distance);
  }

  function smoothStep(value) {
    const u = Math.max(0, Math.min(1, value));
    return u * u * (3 - 2 * u);
  }

  // Crisp organic double-beat (lub-dub) with a snappy ~95ms rise, clear inter-beat trough,
  // and ~1.1s calm rest over a 2.0s cycle.
  function organicBeat(t) {
    const u = ((t / 2.0) % 1 + 1) % 1;
    const lub = Math.exp(-(((u - .08) / (u < .08 ? .028 : .055)) ** 2));
    const dub = .62 * Math.exp(-(((u - .23) / (u < .23 ? .028 : .095)) ** 2));
    return Math.min(1, lub + dub);
  }

  // Returns [ringStrength, ringWarmth] at a given radial distance.
  function sampleRipples(radius, out) {
    if (!wavefronts.length) {
      out[0] = 0;
      out[1] = 0;
      return;
    }
    let strength = 0;
    let warmth = 0;
    const width = 1.65 + .38 * Math.min(1, radius / 48);
    for (const front of wavefronts) {
      const offset = radius - front.radius;
      if (Math.abs(offset) < 11) {
        const contrib = front.strength * falloff(offset / width);
        strength += contrib;
        warmth += contrib * front.warmth;
      }
    }
    const onset = smoothStep((radius - 7.5) / 5);
    const atten = 1 / (1 + (radius / 48) ** 2);
    const total = onset * Math.min(1.15, strength) * atten;
    out[0] = Math.min(1, total);
    out[1] = strength > .001
      ? Math.min(1, (warmth / strength) * onset * Math.exp(-radius / 38))
      : 0;
  }

  function firePulse(heldCharge = 0) {
    if (paused) return;
    hasInteracted = true;
    const now = elapsed;
    const quick = now - lastClickTime < .65;
    lastClickTime = now;
    const comboBoost = quick ? .32 : .16;
    resonance = Math.min(1, resonance + comboBoost + .45 * heldCharge);
    const kick = 2.45 + 1.25 * heldCharge + .55 * resonance;
    springVel = Math.min(4.6, Math.max(springVel, 0) + kick);
    heartWarmth = Math.min(1, Math.max(heartWarmth, .94 + .06 * heldCharge + .06 * resonance));

    if (wavefronts.length >= MAX_WAVEFRONTS) wavefronts.shift();
    wavefronts.push({
      radius: 0,
      wavePos: 0,
      waveAmp: 1 + .45 * heldCharge + .2 * resonance,
      strength: 1 + .22 * heldCharge + .15 * resonance,
      warmth: .92 + .08 * heldCharge
    });
    if (heldCharge > .35) {
      if (wavefronts.length >= MAX_WAVEFRONTS) wavefronts.shift();
      wavefronts.push({
        radius: -6.5,
        wavePos: -6.5,
        waveAmp: 0,
        strength: .55 + .25 * heldCharge,
        warmth: .72
      });
    }
  }

  const rippleOut = [0, 0];

  function draw() {
    if (!step) return;
    ctx.clearRect(-columns, -rows, columns * 2, rows * 2);
    let currentFill = "";
    const t = elapsed;
    const introActive = t < 1.15;

    // Gentle periodic invite cue every 6.5s (first at 2.1s) until the user interacts.
    let hint = -1;
    if (!hasInteracted && !paused && t >= 2.1) {
      const cycle = (t - 2.1) % 6.5;
      if (cycle < 1.05) hint = cycle * 44;
    }
    const hintPulse = hint >= 0 ? .48 * falloff((hint - 4.5) / 3.5) : 0;

    const beat = organicBeat(t);
    const pressSqueeze = -.052 * charge;
    const clampedSpring = Math.max(-.045, Math.min(.21, springPos));
    const pulseEnergy = Math.max(0, clampedSpring / .14);
    const swell = .082 * beat + .055 * hover + pressSqueeze + clampedSpring + .045 * hintPulse;
    const baseHeartOpacity = .74 + .12 * beat + .05 * hover + .16 * pulseEnergy + .08 * charge + .06 * hintPulse;
    const auraGain = Math.min(1, .12 + .32 * beat + .38 * hover + .24 * charge + .72 * pulseEnergy + .25 * hintPulse);
    const activeWarmth = Math.min(1, Math.max(heartWarmth, .62 * charge));
    // Keep outer bloom restrained while pressing inward, then bloom outward on release.
    const bloomGain = heartWarmth * (.54 + .46 * pulseEnergy);
    const highlight = 14 * Math.sin(t * 1.05);

    const sideRoom = Math.max(1, columns - middleWidth);
    const blendSpan = Math.min(8, Math.max(4.5, sideRoom * .28));
    const ampFade = Math.min(18, Math.max(8, sideRoom * .45));
    const edgeSpan = Math.max(6, columns * .24);
    const waveBoost = 1 + .28 * resonance;

    const oldestFront = wavefronts.length ? Math.max(0, wavefronts[0].radius) : 0;
    const duckRamp = Math.min(1, oldestFront / 12);

    for (let x = -columns; x <= columns; x++) {
      const distance = Math.abs(x);
      const gap = distance - middleWidth;
      const blend = smoothStep(gap / blendSpan);
      const intro = introActive ? Math.min(1, t / (.64 + .38 * blend)) : 1;
      const edge = Math.min(1, (columns - distance) / edgeSpan);
      // Propagate the organic heartbeat envelope outward at 24 cells/s, and let each click
      // pump a dedicated traveling wave crest (~28 cells/s) trailing behind the fast 48 cells/s ring.
      const outGap = Math.max(0, gap);
      const stereo = x < 0 ? .36 * blend : 0;
      const travelTime = outGap / 24 + (x < 0 ? .08 * blend : 0);
      const echoBeat = organicBeat(t - travelTime);
      let clickWave = 0;
      for (const front of wavefronts) {
        if (!front.waveAmp) continue;
        const crest = front.wavePos - (x < 0 ? 1.8 * blend : 0);
        const offset = distance - crest;
        if (Math.abs(offset) < 12) {
          const atten = Math.exp(-Math.max(0, front.wavePos - middleWidth) / 56);
          clickWave = Math.max(clickWave, front.waveAmp * atten * falloff(offset / 3.4));
        }
      }
      const nearHeart = Math.exp(-outGap / 14);
      const breathGrip = 1 - .32 * charge * nearHeart + .36 * pulseEnergy * nearHeart;
      const envelope = (1.22 * echoBeat + 1.32 * clickWave) * breathGrip;
      const phase = distance * .36 - t * 2.5 + stereo;
      const carrier = Math.cos(phase) ** 2 * 4.4 + Math.sin(.47 * phase) ** 2 * 3.4;
      const bridgeAmp = (1.1 + 1.05 * echoBeat + .65 * Math.max(pulseEnergy, clickWave)) * (1 - .28 * charge);
      const sideAmp = 1.1 + (carrier * envelope + .35 * clickWave) * Math.min(1, (columns - distance) / ampFade);
      const amplitude = (bridgeAmp * (1 - blend) + blend * sideAmp) * waveBoost;

      let nearest = Infinity;
      for (const front of wavefronts) {
        if (front.radius >= 0 && front.radius < columns + 12) {
          nearest = Math.min(nearest, Math.abs(distance - front.radius));
        }
      }
      const background = nearest < Infinity
        ? 1 - .58 * falloff(nearest / 8.5) * duckRamp
        : 1;
      const strand = gap > 0 ? (.84 + .10 * Math.max(echoBeat, clickWave)) * background : 0;
      const strength = edge * (strand * (1 - blend) + background * blend);

      for (let y = -15; y <= 15; y++) {
        const isCoreCol = distance <= maxWidth;
        const maskIdx = isCoreCol ? (y + 15) * (maxWidth + 1) + distance : -1;
        const inside = isCoreCol && heartMask[maskIdx] === 1;
        const radialDistance = Math.hypot(x, y);

        let opacity;
        let radius;
        let warmth = 0;

        if (inside) {
          const depth = heartDepth[maskIdx];
          const shine = .13 * falloff(((x - y * .45) - highlight) / 4.2);
          opacity = baseHeartOpacity + .12 * depth + shine;
          radius = .305 + .032 * depth;
          warmth = activeWarmth * (.84 + .16 * depth);
        } else {
          const wave = strength * falloff(y / amplitude);
          sampleRipples(radialDistance, rippleOut);
          const cue = hint > 0 && hint < 36
            ? .56 * falloff((radialDistance - hint - 4.5) / 2.5) * (1 - hint / 36)
            : 0;
          const ring = (rippleOut[0] + cue) * edge;
          const focus = pointer ? falloff((x - pointer.x) / 4) * falloff((y - pointer.y) / 4) : 0;
          const slot = distance <= auraRange ? (y + 15) * auraStride + distance : -1;
          const auraBase = slot >= 0 ? heartAura[slot] : 0;
          const bloomBase = slot >= 0 ? heartBloom[slot] : 0;
          const aura = auraBase * auraGain;
          const bloom = bloomBase * bloomGain;
          const fade = rowFade[y + 15] * edge;
          const haloFade = (.84 + .16 * rowFade[y + 15]) * edge;
          const waveOpacity = (.10 + .64 * wave) * fade;
          const haloOpacity = (.38 * aura + .36 * bloom) * haloFade;
          const baseOpacity = Math.max(waveOpacity, haloOpacity) + .22 * Math.min(waveOpacity, haloOpacity);
          opacity = baseOpacity + (.42 * focus + .80 * ring) * fade;
          if (opacity < .025) continue;
          const waveRad = .22 * wave;
          const haloRad = .105 * aura + .065 * bloom;
          const combinedRad = Math.max(waveRad, haloRad) + .18 * Math.min(waveRad, haloRad);
          radius = Math.min(.355, .11 + combinedRad + .17 * focus + .245 * ring);
          const ringWarmth = rippleOut[1] * Math.min(1, rippleOut[0] * 1.6);
          const haloWarmth = Math.max(activeWarmth * auraBase, heartWarmth * bloomBase * .92);
          const waveWarmth = clickWave * .26 * wave * Math.exp(-outGap / 28);
          warmth = Math.max(ringWarmth, haloWarmth, waveWarmth);
        }

        const shift = Math.max(0, Math.min(1, 24 / Math.max(1, radialDistance) - 1));
        const scale = 1 + swell * shift;
        let px = x * scale;
        let py = y * scale;

        if (intro < 1) {
          const seed = Math.sin(12.9898 * x + 78.233 * y) * 43758.5453;
          const delay = seed - Math.floor(seed);
          const progress = Math.min(1, Math.max(0, intro * 1.5 - .5 * delay));
          if (progress <= .005) continue;
          const drift = (1 - progress) ** 3;
          const driftX = Math.sin(seed) * 14;
          const rawY = Math.cos(seed) * 9.5;
          const driftY = Math.abs(py + rawY) > 15.1 ? -rawY : rawY;
          px += drift * driftX;
          py = Math.max(-15.1, Math.min(15.1, py + drift * driftY));
          opacity *= progress;
        }

        const fill = warmth > .03
          ? palette[Math.min(PALETTE_STEPS, (warmth * PALETTE_STEPS + .5) | 0)]
          : ink;
        if (fill !== currentFill) {
          ctx.fillStyle = fill;
          currentFill = fill;
        }
        ctx.globalAlpha = Math.min(1, opacity);
        ctx.beginPath();
        ctx.arc(px, py, radius, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  }

  let frame;
  let last = 0;
  let visible = true;

  function stepPhysics(seconds) {
    elapsed += seconds;
    for (let i = 0; i < wavefronts.length; i++) {
      wavefronts[i].radius += seconds * 48;
      wavefronts[i].wavePos += seconds * 28;
    }
    while (wavefronts.length && wavefronts[0].radius > columns + 12 &&
        (!wavefronts[0].waveAmp || wavefronts[0].wavePos > columns + 18)) {
      wavefronts.shift();
    }

    const targetHover = pulse.matches(":hover, :focus-visible") ? 1 : 0;
    hover += (targetHover - hover) * (1 - Math.exp(-seconds * 12));

    if (pressing) {
      pressTime += seconds;
      charge = 1 - Math.exp(-pressTime * 3.2);
    } else {
      charge *= Math.exp(-seconds * 14);
      if (charge < .002) charge = 0;
    }

    // Damped spring (k=210, c=15): crisp outward impulse + gentle negative rebound.
    const accel = -210 * springPos - 15 * springVel;
    springVel += accel * seconds;
    springPos += springVel * seconds;
    if (Math.abs(springPos) < .0002 && Math.abs(springVel) < .0002) {
      springPos = 0;
      springVel = 0;
    }

    resonance *= Math.exp(-seconds * 1.15);
    if (resonance < .002) resonance = 0;

    heartWarmth *= Math.exp(-seconds * 2.15);
    if (heartWarmth < .002) heartWarmth = 0;
  }

  function tick(now) {
    const delta = Math.max(0, now - last);
    if (delta > 0) {
      let remaining = Math.min(delta, 50) / 1000;
      // Substep physics if delta > 20ms so spring integration stays unconditionally stable.
      while (remaining > 0) {
        const dt = Math.min(remaining, .0167);
        stepPhysics(dt);
        remaining -= dt;
      }
      draw();
      last = now;
    }
    frame = requestAnimationFrame(tick);
  }

  function syncPlayback() {
    cancelAnimationFrame(frame);
    if (paused || document.hidden || !visible) return;
    last = performance.now();
    frame = requestAnimationFrame(tick);
  }

  function setPaused(value) {
    paused = value;
    root.classList.toggle("paused", paused);
    pulse.hidden = paused;
    setLabel(motion, paused ? "开启动效" : "暂停动效");
    if (paused) {
      hasInteracted = true;
      root.classList.add("entered");
      if (elapsed < 1.2) elapsed = PAUSED_FRAME_TIME;
      pointer = null;
      hover = 0;
      pressing = false;
      pressTime = 0;
      charge = 0;
      draw();
    }
    syncPlayback();
  }

  pulse.addEventListener("pointerdown", event => {
    if (paused || (event.pointerType === "mouse" && event.button !== 0)) return;
    hasInteracted = true;
    pressing = true;
    pressTime = 0;
  });

  function releasePress(fire) {
    if (!pressing) return;
    const held = charge;
    pressing = false;
    pressTime = 0;
    if (fire) {
      suppressClickUntil = performance.now() + 80;
      firePulse(held);
    }
  }

  pulse.addEventListener("pointerup", () => releasePress(true));
  pulse.addEventListener("pointercancel", () => releasePress(false));
  window.addEventListener("pointerup", () => releasePress(false));

  pulse.addEventListener("click", () => {
    if (performance.now() <= suppressClickUntil) {
      suppressClickUntil = -Infinity;
      return;
    }
    firePulse(0);
  });

  const signal = canvas.parentElement;
  signal.addEventListener("pointermove", event => {
    if (paused || event.pointerType === "touch") return;
    const bounds = canvas.getBoundingClientRect();
    pointer = {
      x: (event.clientX - bounds.left - bounds.width / 2) / step,
      y: (event.clientY - bounds.top - bounds.height / 2) / step
    };
  });
  signal.addEventListener("pointerleave", () => {
    pointer = null;
    if (pressing) releasePress(false);
  });

  document.querySelector("section")?.addEventListener("pointermove", event => {
    if (paused || event.pointerType === "touch") return;
    const card = event.target.closest("li");
    if (!card) return;
    const rect = card.getBoundingClientRect();
    card.style.setProperty("--x", `${event.clientX - rect.left}px`);
    card.style.setProperty("--y", `${event.clientY - rect.top}px`);
  });

  motion.hidden = false;
  motion.addEventListener("click", () => setPaused(!paused));
  reduced.addEventListener("change", () => setPaused(reduced.matches));
  document.addEventListener("visibilitychange", syncPlayback);
  new IntersectionObserver(([entry]) => {
    visible = entry.isIntersecting;
    syncPlayback();
  }).observe(canvas);
  new ResizeObserver(resize).observe(canvas);
  resize();
  setPaused(paused);
})();
