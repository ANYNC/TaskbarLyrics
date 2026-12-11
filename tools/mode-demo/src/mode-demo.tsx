import React from 'react';
import {Easing, interpolate, useCurrentFrame, useVideoConfig} from 'remotion';
import {getShowcase} from './showcase';

const stageWidth = 740;
const stageHeight = stageWidth * 5 / 8;
type Box = {x: number; y: number; width: number; height: number; rx: number};
type Point = {x: number; y: number};

const easeReveal = Easing.bezier(0.26, 0.9, 0.32, 1);
const easePointer = Easing.bezier(0.45, 0, 0.25, 1);
const easeMotion = Easing.bezier(0.42, 0, 0.26, 1);
const easeExit = Easing.bezier(0.4, 0, 0.8, 1);

function progress(
  time: number,
  start: number,
  end: number,
  easing: (t: number) => number = easeMotion,
) {
  return interpolate(time, [start, end], [0, 1], {
    easing,
    extrapolateLeft: 'clamp',
    extrapolateRight: 'clamp',
  });
}

function glide(
  time: number,
  start: number,
  end: number,
  from: Point,
  to: Point,
  arcX = 0,
  arcY = 0,
  easing: (t: number) => number = easePointer,
): Point {
  const t = progress(time, start, end, easing);
  const bend = Math.sin(t * Math.PI);
  return {
    x: from.x + (to.x - from.x) * t + arcX * bend,
    y: from.y + (to.y - from.y) * t + arcY * bend,
  };
}

function AbstractDesktopWallpaper() {
  return (
    <g id="demo-wallpaper">
      <rect width={stageWidth} height={stageHeight} fill="#0a0b0e" />
      <rect width={stageWidth} height={stageHeight} fill="url(#demo-desk-glow)" />

      {/* Background App Window 1 (Main Workspace) */}
      <g transform="translate(26 24)" filter="url(#demo-win-shadow)">
        <rect width={474} height={338} rx={12} fill="#12141a" stroke="#ffffff" strokeOpacity={0.08} />
        <line x1={1} y1={34} x2={473} y2={34} stroke="#ffffff" strokeOpacity={0.06} />
        <line x1={126} y1={34} x2={126} y2={337} stroke="#ffffff" strokeOpacity={0.05} />
        <rect x={14} y={13} width={64} height={8} rx={4} fill="#ffffff" fillOpacity={0.10} />
        <g fill="#ffffff" fillOpacity={0.09}>
          <rect x={412} y={16} width={10} height={2} rx={1} />
          <rect x={431} y={13} width={8} height={8} rx={1.5} fill="none" stroke="#ffffff" strokeOpacity={0.12} strokeWidth={1.2} />
          <path d="M450,13.5 L457,20.5 M457,13.5 L450,20.5" stroke="#ffffff" strokeOpacity={0.12} strokeWidth={1.3} strokeLinecap="round" />
        </g>
        {/* Sidebar Skeleton */}
        <rect x={14} y={50} width={98} height={24} rx={6} fill="#5e7f9f" fillOpacity={0.22} />
        <rect x={24} y={59} width={52} height={6} rx={3} fill="#a8c3de" fillOpacity={0.35} />
        <rect x={24} y={90} width={64} height={6} rx={3} fill="#ffffff" fillOpacity={0.08} />
        <rect x={24} y={112} width={48} height={6} rx={3} fill="#ffffff" fillOpacity={0.07} />
        <rect x={24} y={134} width={70} height={6} rx={3} fill="#ffffff" fillOpacity={0.07} />
        <rect x={24} y={156} width={56} height={6} rx={3} fill="#ffffff" fillOpacity={0.06} />
        {/* Main Content Skeleton Cards */}
        <rect x={146} y={52} width={144} height={82} rx={8} fill="#ffffff" fillOpacity={0.035} stroke="#ffffff" strokeOpacity={0.05} />
        <rect x={304} y={52} width={150} height={82} rx={8} fill="#ffffff" fillOpacity={0.035} stroke="#ffffff" strokeOpacity={0.05} />
        <rect x={158} y={66} width={58} height={7} rx={3.5} fill="#ffffff" fillOpacity={0.10} />
        <rect x={158} y={82} width={104} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.06} />
        <rect x={158} y={95} width={82} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.05} />
        <rect x={316} y={66} width={66} height={7} rx={3.5} fill="#ffffff" fillOpacity={0.10} />
        <rect x={316} y={82} width={112} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.06} />
        <rect x={146} y={150} width={308} height={164} rx={8} fill="#ffffff" fillOpacity={0.028} stroke="#ffffff" strokeOpacity={0.045} />
        <rect x={162} y={168} width={120} height={7} rx={3.5} fill="#ffffff" fillOpacity={0.09} />
        <rect x={162} y={188} width={260} height={6} rx={3} fill="#ffffff" fillOpacity={0.055} />
        <rect x={162} y={204} width={224} height={6} rx={3} fill="#ffffff" fillOpacity={0.05} />
        <rect x={162} y={220} width={242} height={6} rx={3} fill="#ffffff" fillOpacity={0.045} />
      </g>

      {/* Background App Window 2 (Secondary Right Panel) */}
      <g transform="translate(454 54)" filter="url(#demo-win-shadow)">
        <rect width={260} height={312} rx={12} fill="#161922" stroke="#ffffff" strokeOpacity={0.095} />
        <line x1={1} y1={34} x2={259} y2={34} stroke="#ffffff" strokeOpacity={0.065} />
        <rect x={14} y={13} width={76} height={8} rx={4} fill="#ffffff" fillOpacity={0.11} />
        <rect x={16} y={50} width={228} height={44} rx={7} fill="#ffffff" fillOpacity={0.04} stroke="#ffffff" strokeOpacity={0.05} />
        <rect x={26} y={60} width={24} height={24} rx={5} fill="#627b94" fillOpacity={0.35} />
        <rect x={60} y={63} width={96} height={6} rx={3} fill="#ffffff" fillOpacity={0.12} />
        <rect x={60} y={75} width={62} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.07} />

        <rect x={16} y={106} width={228} height={44} rx={7} fill="#ffffff" fillOpacity={0.03} />
        <rect x={26} y={116} width={24} height={24} rx={5} fill="#ffffff" fillOpacity={0.07} />
        <rect x={60} y={119} width={112} height={6} rx={3} fill="#ffffff" fillOpacity={0.09} />
        <rect x={60} y={131} width={78} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.06} />

        <rect x={16} y={162} width={228} height={44} rx={7} fill="#ffffff" fillOpacity={0.03} />
        <rect x={26} y={172} width={24} height={24} rx={5} fill="#ffffff" fillOpacity={0.07} />
        <rect x={60} y={175} width={84} height={6} rx={3} fill="#ffffff" fillOpacity={0.09} />
        <rect x={60} y={187} width={66} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.06} />

        <rect x={16} y={218} width={228} height={44} rx={7} fill="#ffffff" fillOpacity={0.025} />
        <rect x={26} y={228} width={24} height={24} rx={5} fill="#ffffff" fillOpacity={0.06} />
        <rect x={60} y={231} width={102} height={6} rx={3} fill="#ffffff" fillOpacity={0.08} />
        <rect x={60} y={243} width={54} height={5} rx={2.5} fill="#ffffff" fillOpacity={0.05} />
      </g>
    </g>
  );
}

function ArtworkDefinitions({floating}: {floating: boolean}) {
  const {definitions, resizeGrip} = getShowcase();
  const blurStdDeviation = floating ? 40 : 44;

  return (
    <>
      <defs dangerouslySetInnerHTML={{__html: definitions}} />
      <defs>
        <radialGradient id="demo-desk-glow" cx={stageWidth / 2} cy="40" r="500" gradientUnits="userSpaceOnUse">
          <stop offset="0" stopColor="#1a1e28" stopOpacity={0.85} />
          <stop offset="0.65" stopColor="#101218" stopOpacity={0.45} />
          <stop offset="1" stopColor="#090a0d" stopOpacity={0} />
        </radialGradient>

        <filter id="demo-win-shadow" x="-10%" y="-10%" width="120%" height="125%" colorInterpolationFilters="sRGB">
          <feDropShadow dx="0" dy="10" stdDeviation="14" floodColor="#000000" floodOpacity={0.48} />
        </filter>
        <filter
          id="demo-backdrop-blur"
          filterUnits="userSpaceOnUse"
          x="-160"
          y="-160"
          width={stageWidth + 320}
          height={stageHeight + 320}
          colorInterpolationFilters="sRGB"
        >
          <feGaussianBlur stdDeviation={blurStdDeviation} edgeMode="duplicate" />
        </filter>
        <filter
          id="demo-outer-shadow"
          filterUnits="userSpaceOnUse"
          x="0"
          y="0"
          width={stageWidth}
          height={stageHeight}
          colorInterpolationFilters="sRGB"
        >
          <feDropShadow dx="0" dy={floating ? 5.5 : 6} stdDeviation={floating ? 13 : 14} floodColor="#000000" floodOpacity={0.36} />
        </filter>

        <AbstractDesktopWallpaper />
        <g id="demo-blurred-wallpaper" filter="url(#demo-backdrop-blur)">
          <use href="#demo-wallpaper" />
        </g>

        <g id="demo-resize-grip" dangerouslySetInnerHTML={{__html: resizeGrip}} />
        <g id="demo-tl-cover">
          <rect width={96} height={96} fill="#627b94" />
          <text x={48} y={68} textAnchor="middle" fontSize={54} fontWeight={700} fill="#e4eaf0" className="brand">TL</text>
        </g>
        <path id="demo-play" d="M9 5a1 1 0 0 0-1.5.86v12.28a1 1 0 0 0 1.5.86l10.24-6.14a1 1 0 0 0 0-1.72Z" fill="#202124" />
        <g id="demo-heart-outline" opacity={0.82}>
          <path
            d="M19,14 C20.49,12.54 22,10.79 22,8.5 A5.5,5.5 0 0 0 16.5,3 C14.74,3 13.5,3.5 12,5 C10.5,3.5 9.26,3 7.5,3 A5.5,5.5 0 0 0 2,8.5 C2,10.8 3.5,12.55 5,14 L12,21 Z"
            fill="none"
            stroke="#f6f7f8"
            strokeWidth={2}
            strokeLinecap="round"
            strokeLinejoin="round"
          />
        </g>
      </defs>
    </>
  );
}

function Glass({id, box}: {id: string; box: Box}) {
  const shadowMaskId = `${id}-shadow-cutout`;
  const inset = Math.min(2.5, box.rx * 0.25);

  return (
    <>
      <clipPath id={id}><rect {...box} /></clipPath>
      <mask id={shadowMaskId} maskUnits="userSpaceOnUse" x="0" y="0" width={stageWidth} height={stageHeight}>
        <rect width={stageWidth} height={stageHeight} fill="#ffffff" />
        <rect {...box} fill="#000000" />
      </mask>
      <g mask={`url(#${shadowMaskId})`} filter="url(#demo-outer-shadow)">
        <rect
          x={box.x + inset}
          y={box.y + inset}
          width={Math.max(0, box.width - inset * 2)}
          height={Math.max(0, box.height - inset * 2)}
          rx={Math.max(0, box.rx - inset)}
          fill="#000000"
        />
      </g>
      <g clipPath={`url(#${id})`}>
        <use href="#demo-blurred-wallpaper" />
        <rect {...box} fill="#3b3b3b" fillOpacity={0.55} />
      </g>
    </>
  );
}

const cursorPaths = {
  move: 'M-8 0H8M0-8V8M-5-3-8 0l3 3m10-6 3 3-3 3M-3-5l3-3 3 3m-6 10 3 3 3-3',
  resize: 'M-7 7 7-7M-7 1v6h6M1-7h6v6',
};

function Pointer({x, y, opacity = 1, gesture, pressed = false, clickPulse = 0}: {
  x: number;
  y: number;
  opacity?: number;
  gesture?: keyof typeof cursorPaths;
  pressed?: boolean;
  clickPulse?: number;
}) {
  const ringOpacity = pressed ? 0.22 : clickPulse > 0 ? (1 - clickPulse) * 0.28 : 0;
  const ringStrokeOpacity = pressed ? 0.65 : clickPulse > 0 ? (1 - clickPulse) * 0.72 : 0;
  const ringRadius = pressed ? 11 : 7 + clickPulse * 11;

  return (
    <g transform={`translate(${x} ${y})`} opacity={opacity}>
      {ringStrokeOpacity > 0.01 && (
        <circle
          r={ringRadius}
          fill="#f6f7f8"
          fillOpacity={ringOpacity}
          stroke="#f6f7f8"
          strokeOpacity={ringStrokeOpacity}
        />
      )}
      {gesture ? (
        <path
          d={cursorPaths[gesture]}
          fill="none"
          stroke="#f6f7f8"
          strokeWidth={1.8}
          strokeLinecap="round"
          strokeLinejoin="round"
          style={{filter: 'drop-shadow(0 1px 1.5px #000)'}}
        />
      ) : (
        <path
          d="M0 0v19l4.8-4.7 3.1 6.5 3-1.4-3.1-6.4h6.7Z"
          fill="#f6f7f8"
          stroke="#111114"
          strokeWidth={1.5}
          strokeLinejoin="round"
          style={{filter: 'drop-shadow(0 1px 2px #0008)'}}
        />
      )}
    </g>
  );
}

function Embedded({time}: {time: number}) {
  // Seamless 5.0s loop: slower, unhurried cursor glides; start & end frames are pixel-identical.
  const taskbarY = stageHeight - 72; // 390.5
  const home: Point = {x: 472, y: 112};
  const triggerPt: Point = {x: 118, y: taskbarY + 34};
  const playBtnPt: Point = {x: 21 + 292 * 1.5, y: taskbarY - 198 + 44 * 1.5}; // (459, 258.5)
  const heartPt: Point = {x: 573 + 30, y: taskbarY - 198 + 48 * 1.5}; // (603, 264.5)

  // Unhurried, fluid curved cursor path with balanced 0.50s pauses at all 3 stops
  let pointer = home;
  if (time < 0.20) {
    pointer = home;
  } else if (time < 0.90) {
    pointer = glide(time, 0.20, 0.90, home, triggerPt, -20, 16);
  } else if (time < 1.40) {
    pointer = triggerPt; // Stop 1: taskbar lyrics/cover (0.50s)
  } else if (time < 2.12) {
    pointer = glide(time, 1.40, 2.12, triggerPt, playBtnPt, -14, -22);
  } else if (time < 2.62) {
    pointer = playBtnPt; // Stop 2: play/pause button (0.50s)
  } else if (time < 3.22) {
    pointer = glide(time, 2.62, 3.22, playBtnPt, heartPt, 0, -8);
  } else if (time < 3.72) {
    pointer = heartPt; // Stop 3: favorite heart button (0.50s)
  } else if (time < 4.52) {
    pointer = glide(time, 3.72, 4.52, heartPt, home, 26, -14);
  } else {
    pointer = home;
  }

  // Panel & extension rail open on taskbar hover and close smoothly as pointer exits panel
  const panelOpen = progress(time, 0.82, 1.06, easeReveal);
  const railOpen = progress(time, 0.90, 1.14, easeReveal);
  const panelClose = 1 - progress(time, 4.22, 4.48, easeExit);
  const railClose = 1 - progress(time, 4.18, 4.44, easeExit);
  const panelOpacity = panelOpen * panelClose;
  const railOpacity = railOpen * railClose;

  const panelYOffset = (1 - panelOpen) * 10 + (1 - panelClose) * 8;
  const railYOffset = (1 - railOpen) * 10 + (1 - railClose) * 8;
  const panel: Box = {x: 21, y: taskbarY - 198 + panelYOffset, width: 540, height: 186, rx: 18};
  const rail: Box = {x: panel.x + 552, y: taskbarY - 198 + railYOffset, width: 60, height: 186, rx: 18};

  // Micro-interactions: cover hover overlay, play click & toggle, heart click (outline -> liked red)
  const triggerHover = progress(time, 0.74, 0.88, easeReveal) * (1 - progress(time, 1.44, 1.60, easeExit));
  const playClickDown = progress(time, 2.18, 2.24, easeReveal) * (1 - progress(time, 2.24, 2.34, easeReveal));
  const playPulse = time >= 2.18 && time <= 2.48 ? progress(time, 2.18, 2.48, easeReveal) : 0;
  const isPlaying = time >= 2.24 && time < 4.55;
  const playBtnScale = 1 - playClickDown * 0.09;

  const heartHover = progress(time, 3.12, 3.26, easeReveal) * (1 - progress(time, 3.76, 3.90, easeExit));
  const heartPress = progress(time, 3.28, 3.34, easeReveal) * (1 - progress(time, 3.34, 3.42, easeReveal));
  const heartPop = progress(time, 3.34, 3.44, easeReveal) * (1 - progress(time, 3.44, 3.60, easeMotion));
  const heartPulse = time >= 3.28 && time <= 3.58 ? progress(time, 3.28, 3.58, easeReveal) : 0;
  const heartLiked = time >= 3.34 && time < 4.55;
  const heartScale = 1 - heartPress * 0.14 + heartPop * 0.14;
  const clickPulse = Math.max(playPulse, heartPulse);

  return (
    <>
      {panelOpacity > 0.002 && (
        <g opacity={panelOpacity}>
          <Glass id="demo-embedded-panel" box={panel} />
          <use href="#taskbar-panel-group" transform={`translate(${panel.x} ${panel.y}) scale(1.5)`} />
          {/* Live interactive Play/Pause button overlay (scales gently on click & swaps to Pause) */}
          <g transform={`translate(${panel.x + 292 * 1.5} ${panel.y + 44 * 1.5}) scale(${1.5 * playBtnScale})`}>
            <circle r={18} fill="#eef1f5" />
            <use href={isPlaying ? '#icon-pause' : '#demo-play'} transform="translate(-11 -11) scale(.916667)" />
          </g>
        </g>
      )}
      {railOpacity > 0.002 && (
        <g opacity={railOpacity}>
          <Glass id="demo-embedded-rail" box={rail} />
          {heartHover > 0.01 && (
            <rect
              x={rail.x + 9}
              y={rail.y + 51}
              width={42}
              height={42}
              rx={11}
              fill="#ffffff"
              fillOpacity={0.11 * heartHover}
            />
          )}
          <use href="#taskbar-extension-rail" transform={`translate(${rail.x} ${rail.y}) scale(1.5)`} />
          {/* Interactive Favorite Heart: starts unliked (outline) and turns filled red on click */}
          <g transform={`translate(${rail.x + 30} ${rail.y + 72}) scale(${1.5 * 0.708333 * heartScale})`}>
            <use href={heartLiked ? '#icon-heart-liked' : '#demo-heart-outline'} transform="translate(-12 -12)" />
          </g>
        </g>
      )}
      <use href="#windows-taskbar" transform={`translate(0 ${taskbarY - 336}) scale(1.5)`} />
      {/* Taskbar cover hover affordance matching real embedded hover trigger */}
      {triggerHover > 0.01 && (
        <g transform={`translate(${8 * 1.5} ${taskbarY + 7 * 1.5}) scale(1.5)`} opacity={triggerHover}>
          <rect width={34} height={34} rx={6} fill="#000000" fillOpacity={0.48} />
          <use href="#icon-cover-panel" transform="translate(8 8) scale(.75)" />
        </g>
      )}
      <Pointer x={pointer.x} y={pointer.y} clickPulse={clickPulse} />
    </>
  );
}

function Floating({time}: {time: number}) {
  // Smooth 6.0s demo: hover to expand -> drag DOWN-LEFT -> resize UP-RIGHT -> exit to close.
  // Drag durations tightened (0.76s / 0.78s) so non-drag pointer moves match Embedded's calm speed.
  const home: Point = {x: 540, y: 54};
  const startScale = 1.00;
  const deltaScale = 0.42; // 1.00 -> 1.42
  const startX = 186;
  const startY = 104;
  const dragDx = -152; // Down-Left: x 186 -> 34
  const dragDy = 120;  // Down-Left: y 104 -> 224 (bottom = 386)

  const drag = progress(time, 1.68, 2.44, easeMotion);
  const resize = progress(time, 3.30, 4.08, easeMotion);

  const scale = startScale + deltaScale * resize;
  const x = startX + dragDx * drag;
  // Anchor bottom-left during up-right resize so the top-right grip stretches upward & rightward
  const y = startY + dragDy * drag - 162 * deltaScale * resize;

  const panelOpen = progress(time, 0.72, 0.94, easeReveal);
  const railOpen = progress(time, 0.78, 1.00, easeReveal);
  const panelClose = 1 - progress(time, 4.94, 5.18, easeExit);
  const railClose = 1 - progress(time, 4.90, 5.14, easeExit);
  const controlsOpacity = panelOpen * panelClose;
  const railOpacity = railOpen * railClose;

  const panel: Box = {x, y, width: 420 * scale, height: 162 * scale, rx: 12 * scale};
  const railSlide = (1 - railOpacity) * 6 * scale;
  const rail: Box = {...panel, x: x + 428 * scale - railSlide, width: 46 * scale};

  // Dynamic anchor points in current card coordinates
  const lyricsHoverPt: Point = {x: startX + 86 * startScale, y: startY + 34 * startScale};
  const dragGripStart: Point = {x: startX + 17 * startScale, y: startY + 91 * startScale};
  const dragGripNow: Point = {x: x + 17 * scale, y: y + 91 * scale};
  const resizeGripStart: Point = {x: (startX + dragDx) + 409 * startScale, y: (startY + dragDy) + 10 * startScale};
  const resizeGripNow: Point = {x: x + 409 * scale, y: y + 10 * scale};
  const resizeGripEnd: Point = {
    x: (startX + dragDx) + 409 * (startScale + deltaScale),
    y: (startY + dragDy - 162 * deltaScale) + 10 * (startScale + deltaScale),
  };

  let pointer = home;
  if (time < 0.14) {
    pointer = home;
  } else if (time < 0.80) {
    pointer = glide(time, 0.14, 0.80, home, lyricsHoverPt, -18, -14);
  } else if (time < 1.08) {
    pointer = lyricsHoverPt;
  } else if (time < 1.64) {
    pointer = glide(time, 1.08, 1.64, lyricsHoverPt, dragGripStart, -14, 10);
  } else if (time < 2.52) {
    pointer = dragGripNow;
  } else if (time < 3.26) {
    pointer = glide(time, 2.52, 3.26, dragGripNow, resizeGripStart, -12, -26);
  } else if (time < 4.24) {
    pointer = resizeGripNow;
  } else if (time < 4.88) {
    pointer = glide(time, 4.24, 4.88, resizeGripEnd, home, 22, -16);
  } else {
    pointer = home;
  }

  const atHandle = time >= 1.56 && time < 2.54;
  const atCorner = time >= 3.18 && time < 4.26;
  const pressed = (time >= 1.64 && time < 2.48) || (time >= 3.26 && time < 4.14);

  // Seamless loop reset: gently dissolve enlarged lyrics out and bring back initial compact lyrics
  const resetOut = progress(time, 5.42, 5.66, easeExit);
  const resetIn = progress(time, 5.70, 5.94, easeReveal);
  const activeLyricsOpacity = 1 - resetOut;

  return (
    <>
      {controlsOpacity > 0.002 && (
        <g opacity={controlsOpacity}>
          <Glass id="demo-floating-panel" box={panel} />
          <g transform={`translate(${x} ${y}) scale(${scale})`}>
            <use href="#demo-resize-grip" />
            {atCorner && <use href="#demo-resize-grip" opacity={0.85} />}
            <use href="#floating-controls-band" y={66} />
          </g>
        </g>
      )}
      {railOpacity > 0.002 && (
        <g opacity={railOpacity}>
          <Glass id="demo-floating-rail" box={rail} />
          <use href="#floating-extension-rail" transform={`translate(${rail.x} ${y}) scale(${scale})`} />
        </g>
      )}
      {activeLyricsOpacity > 0.002 && (
        <g opacity={activeLyricsOpacity}>
          <use href="#floating-lyrics-band" transform={`translate(${x} ${y}) scale(${scale})`} />
        </g>
      )}
      {resetIn > 0.002 && (
        <g opacity={resetIn}>
          <use href="#floating-lyrics-band" transform={`translate(${startX} ${startY}) scale(${startScale})`} />
        </g>
      )}
      <Pointer
        x={pointer.x}
        y={pointer.y}
        gesture={atHandle ? 'move' : atCorner ? 'resize' : undefined}
        pressed={pressed}
      />
    </>
  );
}

export function ModeDemo({mode}: {mode: 'embedded' | 'floating'}) {
  const frame = useCurrentFrame();
  const {fps} = useVideoConfig();
  const time = frame / fps;
  const floating = mode === 'floating';

  return (
    <svg
      width="100%"
      height="100%"
      viewBox={`0 0 ${stageWidth} ${stageHeight}`}
      xmlns="http://www.w3.org/2000/svg"
      xmlnsXlink="http://www.w3.org/1999/xlink"
    >
      <ArtworkDefinitions floating={floating} />
      <use href="#demo-wallpaper" />
      {floating ? <Floating time={time} /> : <Embedded time={time} />}
    </svg>
  );
}
