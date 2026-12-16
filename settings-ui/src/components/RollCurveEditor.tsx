import * as React from "react";
import { Check, Copy, Play, RotateCcw } from "lucide-react";
import { NumberStepper } from "@/components/NumberStepper";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { t } from "@/lib/i18n";
import type { LyricRollEasing } from "@/lib/types";
import { cn } from "@/lib/utils";

export const DEFAULT_ROLL_EASING: LyricRollEasing = {
  x1: 0.22,
  y1: 0.72,
  x2: 0.24,
  y2: 1,
};

export const DEFAULT_SINGLE_LINE_ROLL_EASING: LyricRollEasing = {
  x1: 0.44,
  y1: 0.94,
  x2: 0.52,
  y2: 0.98,
};

export const DEFAULT_ROLL_DURATION_MS = 560;
export const DEFAULT_SINGLE_LINE_ROLL_DURATION_MS = 560;
export const DEFAULT_TRANSLATION_ROLL_DURATION_MS = 600;
export const MIN_ROLL_DURATION_MS = 200;
export const MAX_ROLL_DURATION_MS = 1200;

export type RollCurveMode = "singleLine" | "single" | "double";

export interface RollCurvePreset {
  id: string;
  labelKey: string;
  easing: LyricRollEasing;
}

export const ROLL_CURVE_PRESETS: readonly RollCurvePreset[] = [
  {
    id: "default",
    labelKey: "UI_RollPresetDefault",
    easing: { x1: 0.22, y1: 0.72, x2: 0.24, y2: 1 },
  },
  {
    id: "snappy",
    labelKey: "UI_RollPresetSnappy",
    easing: { x1: 0.16, y1: 1, x2: 0.3, y2: 1 },
  },
  {
    id: "smooth",
    labelKey: "UI_RollPresetSmooth",
    easing: { x1: 0.42, y1: 0, x2: 0.58, y2: 1 },
  },
  {
    id: "linear",
    labelKey: "UI_RollPresetLinear",
    easing: { x1: 0, y1: 0, x2: 1, y2: 1 },
  },
] as const;

const ROLL_MODE_ORDER: readonly RollCurveMode[] = ["single", "double", "singleLine"];

function clampUnit(value: unknown, fallback: number, decimals = 2): number {
  const num = Number(value);
  if (!Number.isFinite(num)) return fallback;
  const clamped = Math.min(1, Math.max(0, num));
  const factor = 10 ** decimals;
  return Math.round(clamped * factor) / factor;
}

export function normalizeRollEasing(
  value?: Partial<LyricRollEasing> | null,
  decimals = 3,
  fallback: LyricRollEasing = DEFAULT_ROLL_EASING
): LyricRollEasing {
  return {
    x1: clampUnit(value?.x1, fallback.x1, decimals),
    y1: clampUnit(value?.y1, fallback.y1, decimals),
    x2: clampUnit(value?.x2, fallback.x2, decimals),
    y2: clampUnit(value?.y2, fallback.y2, decimals),
  };
}

export function clampRollDurationMs(
  value: unknown,
  fallback = DEFAULT_ROLL_DURATION_MS
): number {
  const num = Number(value);
  if (!Number.isFinite(num)) return fallback;
  return Math.min(MAX_ROLL_DURATION_MS, Math.max(MIN_ROLL_DURATION_MS, Math.round(num)));
}

function formatNumberCompact(value: number): string {
  return String(Number(value.toFixed(3)));
}

export function formatCssCubicBezier(easing: LyricRollEasing): string {
  const n = normalizeRollEasing(easing, 3);
  return `cubic-bezier(${formatNumberCompact(n.x1)}, ${formatNumberCompact(n.y1)}, ${formatNumberCompact(n.x2)}, ${formatNumberCompact(n.y2)})`;
}

export function parseCssCubicBezier(raw: string): LyricRollEasing | null {
  const trimmed = raw.trim();
  const wrapped = /^cubic-bezier\(\s*([^)]+)\s*\)$/i.exec(trimmed);
  const body = wrapped ? wrapped[1] : trimmed;
  const parts = body.split(/[,\s]+/).filter(Boolean);
  if (parts.length !== 4) return null;
  const nums = parts.map((item) => Number(item));
  if (nums.some((n) => !Number.isFinite(n))) return null;
  return {
    x1: clampUnit(nums[0], DEFAULT_ROLL_EASING.x1, 3),
    y1: clampUnit(nums[1], DEFAULT_ROLL_EASING.y1, 3),
    x2: clampUnit(nums[2], DEFAULT_ROLL_EASING.x2, 3),
    y2: clampUnit(nums[3], DEFAULT_ROLL_EASING.y2, 3),
  };
}

export function isSameRollEasing(a: LyricRollEasing, b: LyricRollEasing): boolean {
  return (
    Math.abs(a.x1 - b.x1) < 0.0005 &&
    Math.abs(a.y1 - b.y1) < 0.0005 &&
    Math.abs(a.x2 - b.x2) < 0.0005 &&
    Math.abs(a.y2 - b.y2) < 0.0005
  );
}

export function matchRollCurvePreset(easing: LyricRollEasing): RollCurvePreset | null {
  return ROLL_CURVE_PRESETS.find((preset) => isSameRollEasing(preset.easing, easing)) ?? null;
}

function sampleCubic(a: number, b: number, tVal: number): number {
  const u = 1 - tVal;
  return 3 * u * u * tVal * a + 3 * u * tVal * tVal * b + tVal * tVal * tVal;
}

function sampleCubicDerivative(a: number, b: number, tVal: number): number {
  const u = 1 - tVal;
  return 3 * u * u * a + 6 * u * tVal * (b - a) + 3 * tVal * tVal * (1 - b);
}

function evaluateCubicBezierY(x: number, easing: LyricRollEasing): number {
  if (x <= 0) return 0;
  if (x >= 1) return 1;
  let u = x;
  for (let i = 0; i < 6; i += 1) {
    const xErr = sampleCubic(easing.x1, easing.x2, u) - x;
    if (Math.abs(xErr) < 1e-5) break;
    const slope = sampleCubicDerivative(easing.x1, easing.x2, u);
    if (Math.abs(slope) < 1e-6) break;
    u = Math.min(1, Math.max(0, u - xErr / slope));
  }
  if (Math.abs(sampleCubic(easing.x1, easing.x2, u) - x) > 1e-4) {
    let lo = 0;
    let hi = 1;
    u = x;
    for (let i = 0; i < 12; i += 1) {
      const est = sampleCubic(easing.x1, easing.x2, u);
      if (est < x) lo = u;
      else hi = u;
      u = (lo + hi) * 0.5;
    }
  }
  return Math.min(1, Math.max(0, sampleCubic(easing.y1, easing.y2, u)));
}

export function RollCurveSparkline({
  easing,
  className,
}: {
  easing: LyricRollEasing;
  className?: string;
}) {
  const n = normalizeRollEasing(easing, 3);
  const pad = 2.5;
  const size = 15;
  const x = (v: number) => pad + v * size;
  const y = (v: number) => pad + (1 - v) * size;
  const d = `M ${x(0)} ${y(0)} C ${x(n.x1)} ${y(n.y1)}, ${x(n.x2)} ${y(n.y2)}, ${x(1)} ${y(1)}`;

  return (
    <svg
      viewBox="0 0 20 20"
      aria-hidden="true"
      className={cn("size-4 shrink-0 overflow-visible", className)}
    >
      <line
        x1={x(0)}
        y1={y(0)}
        x2={x(1)}
        y2={y(1)}
        stroke="currentColor"
        strokeOpacity="0.2"
        strokeWidth="1"
        strokeDasharray="2 2"
      />
      <path
        d={d}
        fill="none"
        stroke="currentColor"
        strokeWidth="1.75"
        strokeLinecap="round"
      />
    </svg>
  );
}

interface RollCurveEditorProps {
  initialMode?: RollCurveMode;
  singleLineEasing: LyricRollEasing;
  singleLineDurationMs: number;
  singleEasing: LyricRollEasing;
  singleDurationMs: number;
  doubleEasing: LyricRollEasing;
  doubleDurationMs: number;
  onCommitSingleLineEasing: (next: LyricRollEasing) => void;
  onCommitSingleLineDurationMs: (next: number) => void;
  onCommitSingleEasing: (next: LyricRollEasing) => void;
  onCommitSingleDurationMs: (next: number) => void;
  onCommitDoubleEasing: (next: LyricRollEasing) => void;
  onCommitDoubleDurationMs: (next: number) => void;
}

const VIEW_SIZE = 220;
const PLOT_PAD = 22;
const PLOT_SIZE = VIEW_SIZE - PLOT_PAD * 2;

export function RollCurveEditor({
  initialMode = "single",
  singleLineEasing,
  singleLineDurationMs,
  singleEasing,
  singleDurationMs,
  doubleEasing,
  doubleDurationMs,
  onCommitSingleLineEasing,
  onCommitSingleLineDurationMs,
  onCommitSingleEasing,
  onCommitSingleDurationMs,
  onCommitDoubleEasing,
  onCommitDoubleDurationMs,
}: RollCurveEditorProps) {
  const svgRef = React.useRef<SVGSVGElement | null>(null);
  const uid = React.useId().replace(/:/g, "");
  const [activeMode, setActiveMode] = React.useState<RollCurveMode>(initialMode);
  const [hoveredHandle, setHoveredHandle] = React.useState<"p1" | "p2" | null>(null);
  const [focusedHandle, setFocusedHandle] = React.useState<"p1" | "p2" | null>(null);

  const easingsByMode: Record<RollCurveMode, LyricRollEasing> = React.useMemo(
    () => ({
      singleLine: normalizeRollEasing(singleLineEasing, 3, DEFAULT_SINGLE_LINE_ROLL_EASING),
      single: normalizeRollEasing(singleEasing, 3, DEFAULT_ROLL_EASING),
      double: normalizeRollEasing(doubleEasing, 3, DEFAULT_ROLL_EASING),
    }),
    [singleLineEasing, singleEasing, doubleEasing]
  );

  const durationsByMode: Record<RollCurveMode, number> = React.useMemo(
    () => ({
      singleLine: clampRollDurationMs(singleLineDurationMs, DEFAULT_SINGLE_LINE_ROLL_DURATION_MS),
      single: clampRollDurationMs(singleDurationMs, DEFAULT_ROLL_DURATION_MS),
      double: clampRollDurationMs(doubleDurationMs, DEFAULT_TRANSLATION_ROLL_DURATION_MS),
    }),
    [singleLineDurationMs, singleDurationMs, doubleDurationMs]
  );

  const defaultEasingsByMode: Record<RollCurveMode, LyricRollEasing> = {
    singleLine: DEFAULT_SINGLE_LINE_ROLL_EASING,
    single: DEFAULT_ROLL_EASING,
    double: DEFAULT_ROLL_EASING,
  };

  const defaultDurationsByMode: Record<RollCurveMode, number> = {
    singleLine: DEFAULT_SINGLE_LINE_ROLL_DURATION_MS,
    single: DEFAULT_ROLL_DURATION_MS,
    double: DEFAULT_TRANSLATION_ROLL_DURATION_MS,
  };

  const activePropEasing = easingsByMode[activeMode];
  const activeDuration = durationsByMode[activeMode];
  const activeDefaultEasing = defaultEasingsByMode[activeMode];
  const activeDefaultDuration = defaultDurationsByMode[activeMode];

  const commitActiveEasing =
    activeMode === "singleLine"
      ? onCommitSingleLineEasing
      : activeMode === "single"
        ? onCommitSingleEasing
        : onCommitDoubleEasing;

  const commitActiveDuration =
    activeMode === "singleLine"
      ? onCommitSingleLineDurationMs
      : activeMode === "single"
        ? onCommitSingleDurationMs
        : onCommitDoubleDurationMs;

  const [draft, setDraft] = React.useState<LyricRollEasing>(activePropEasing);
  const draftRef = React.useRef<LyricRollEasing>(activePropEasing);
  const [dragging, setDragging] = React.useState<"p1" | "p2" | null>(null);

  React.useEffect(() => {
    if (!dragging) {
      setDraft(activePropEasing);
      draftRef.current = activePropEasing;
    }
  }, [activePropEasing, dragging]);

  const [coordDrafts, setCoordDrafts] = React.useState<Record<keyof LyricRollEasing, string>>({
    x1: activePropEasing.x1.toFixed(2),
    y1: activePropEasing.y1.toFixed(2),
    x2: activePropEasing.x2.toFixed(2),
    y2: activePropEasing.y2.toFixed(2),
  });
  const [editingCoord, setEditingCoord] = React.useState<keyof LyricRollEasing | null>(null);

  React.useEffect(() => {
    if (editingCoord) return;
    setCoordDrafts({
      x1: draft.x1.toFixed(2),
      y1: draft.y1.toFixed(2),
      x2: draft.x2.toFixed(2),
      y2: draft.y2.toFixed(2),
    });
  }, [draft, editingCoord]);

  const cssString = React.useMemo(() => formatCssCubicBezier(draft), [draft]);
  const [cssDraft, setCssDraft] = React.useState(cssString);
  const [editingCss, setEditingCss] = React.useState(false);
  const [copied, setCopied] = React.useState(false);

  React.useEffect(() => {
    if (!editingCss) setCssDraft(cssString);
  }, [cssString, editingCss]);

  const previewPairs = [
    { line: t("UI_RollPreviewLine1"), trans: t("UI_RollPreviewTrans1") },
    { line: t("UI_RollPreviewLine2"), trans: t("UI_RollPreviewTrans2") },
    { line: t("UI_RollPreviewLine3"), trans: t("UI_RollPreviewTrans3") },
  ];
  const [lineIndex, setLineIndex] = React.useState(0);
  const [rolling, setRolling] = React.useState(false);
  const [previewProgress, setPreviewProgress] = React.useState<number | null>(null);
  const rafRef = React.useRef<number | null>(null);
  const settleTimerRef = React.useRef<number | null>(null);

  const stopPreview = React.useCallback(() => {
    if (rafRef.current !== null) {
      window.cancelAnimationFrame(rafRef.current);
      rafRef.current = null;
    }
    if (settleTimerRef.current !== null) {
      window.clearTimeout(settleTimerRef.current);
      settleTimerRef.current = null;
    }
  }, []);

  React.useEffect(() => () => stopPreview(), [stopPreview]);

  const triggerReplay = React.useCallback(
    (targetDuration?: number) => {
      stopPreview();
      const runDuration = clampRollDurationMs(
        targetDuration ?? activeDuration,
        activeDefaultDuration
      );
      setRolling(false);
      setPreviewProgress(0);

      rafRef.current = window.requestAnimationFrame(() => {
        setRolling(true);
        const start = window.performance.now();
        const step = (now: number) => {
          const elapsed = now - start;
          const progress = Math.min(1, Math.max(0, elapsed / runDuration));
          setPreviewProgress(progress);
          if (progress < 1) {
            rafRef.current = window.requestAnimationFrame(step);
          } else {
            rafRef.current = null;
          }
        };
        rafRef.current = window.requestAnimationFrame(step);

        settleTimerRef.current = window.setTimeout(() => {
          setRolling(false);
          setLineIndex((prev) => (prev + 1) % previewPairs.length);
          setPreviewProgress(null);
          settleTimerRef.current = null;
        }, runDuration + 40);
      });
    },
    [activeDefaultDuration, activeDuration, previewPairs.length, stopPreview]
  );

  const handleModeChange = React.useCallback(
    (nextMode: RollCurveMode) => {
      if (nextMode === activeMode) return;
      stopPreview();
      setRolling(false);
      setPreviewProgress(null);
      setDragging(null);
      setEditingCoord(null);
      setEditingCss(false);
      setActiveMode(nextMode);
      const nextEasing = easingsByMode[nextMode];
      const nextDur = durationsByMode[nextMode];
      setDraft(nextEasing);
      draftRef.current = nextEasing;
      triggerReplay(nextDur);
    },
    [activeMode, durationsByMode, easingsByMode, stopPreview, triggerReplay]
  );

  const applyAndCommitEasing = React.useCallback(
    (next: LyricRollEasing, shouldReplay = true) => {
      const normalized = normalizeRollEasing(next, 3);
      setDraft(normalized);
      draftRef.current = normalized;
      commitActiveEasing(normalized);
      if (shouldReplay) triggerReplay(activeDuration);
    },
    [activeDuration, commitActiveEasing, triggerReplay]
  );

  const pointerToUnit = React.useCallback((clientX: number, clientY: number) => {
    const svg = svgRef.current;
    if (!svg) return null;
    const rect = svg.getBoundingClientRect();
    if (rect.width <= 0 || rect.height <= 0) return null;
    const svgX = ((clientX - rect.left) / rect.width) * VIEW_SIZE;
    const svgY = ((clientY - rect.top) / rect.height) * VIEW_SIZE;
    const u = clampUnit((svgX - PLOT_PAD) / PLOT_SIZE, 0, 2);
    const v = clampUnit(1 - (svgY - PLOT_PAD) / PLOT_SIZE, 0, 2);
    return { u, v };
  }, []);

  const handleAnchorPointerDown = (
    handle: "p1" | "p2",
    event: React.PointerEvent<SVGGElement>
  ) => {
    event.preventDefault();
    event.currentTarget.setPointerCapture?.(event.pointerId);
    setDragging(handle);
  };

  const handleAnchorPointerMove = (
    handle: "p1" | "p2",
    event: React.PointerEvent<SVGGElement>
  ) => {
    if (dragging !== handle) return;
    const point = pointerToUnit(event.clientX, event.clientY);
    if (!point) return;
    const next: LyricRollEasing =
      handle === "p1"
        ? { ...draftRef.current, x1: point.u, y1: point.v }
        : { ...draftRef.current, x2: point.u, y2: point.v };
    draftRef.current = next;
    setDraft(next);
  };

  const handleAnchorPointerUp = (
    handle: "p1" | "p2",
    event: React.PointerEvent<SVGGElement>
  ) => {
    if (dragging !== handle) return;
    event.currentTarget.releasePointerCapture?.(event.pointerId);
    setDragging(null);
    applyAndCommitEasing(draftRef.current, true);
  };

  const handleAnchorKeyDown = (
    handle: "p1" | "p2",
    event: React.KeyboardEvent<SVGGElement>
  ) => {
    const step = event.shiftKey ? 0.05 : 0.01;
    let dx = 0;
    let dy = 0;
    if (event.key === "ArrowLeft") dx = -step;
    else if (event.key === "ArrowRight") dx = step;
    else if (event.key === "ArrowUp") dy = step;
    else if (event.key === "ArrowDown") dy = -step;
    else return;

    event.preventDefault();
    const current = draftRef.current;
    const next: LyricRollEasing =
      handle === "p1"
        ? {
            ...current,
            x1: clampUnit(current.x1 + dx, current.x1, 2),
            y1: clampUnit(current.y1 + dy, current.y1, 2),
          }
        : {
            ...current,
            x2: clampUnit(current.x2 + dx, current.x2, 2),
            y2: clampUnit(current.y2 + dy, current.y2, 2),
          };
    applyAndCommitEasing(next, true);
  };

  const commitCoordInput = (field: keyof LyricRollEasing) => {
    setEditingCoord(null);
    const parsed = Number(coordDrafts[field]);
    if (!Number.isFinite(parsed)) {
      setCoordDrafts((prev) => ({ ...prev, [field]: draft[field].toFixed(2) }));
      return;
    }
    const clamped = clampUnit(parsed, draft[field], 3);
    const next = { ...draftRef.current, [field]: clamped };
    applyAndCommitEasing(next, true);
  };

  const commitCssInput = () => {
    setEditingCss(false);
    const parsed = parseCssCubicBezier(cssDraft);
    if (!parsed) {
      setCssDraft(cssString);
      return;
    }
    applyAndCommitEasing(parsed, true);
  };

  const handleCopyCss = async () => {
    try {
      await navigator.clipboard?.writeText(cssString);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 1500);
    } catch {
      // Clipboard may be unavailable in test/restricted contexts.
    }
  };

  const toSvgX = (u: number) => PLOT_PAD + u * PLOT_SIZE;
  const toSvgY = (v: number) => PLOT_PAD + (1 - v) * PLOT_SIZE;
  const buildPath = (e: LyricRollEasing) =>
    `M ${toSvgX(0)} ${toSvgY(0)} C ${toSvgX(e.x1)} ${toSvgY(e.y1)}, ${toSvgX(e.x2)} ${toSvgY(e.y2)}, ${toSvgX(1)} ${toSvgY(1)}`;

  const p0x = toSvgX(0);
  const p0y = toSvgY(0);
  const p3x = toSvgX(1);
  const p3y = toSvgY(1);
  const p1x = toSvgX(draft.x1);
  const p1y = toSvgY(draft.y1);
  const p2x = toSvgX(draft.x2);
  const p2y = toSvgY(draft.y2);

  const activeCurvePath = buildPath(draft);
  const inactiveModes = ROLL_MODE_ORDER.filter((mode) => mode !== activeMode);

  const p1Engaged = dragging === "p1" || hoveredHandle === "p1" || focusedHandle === "p1";
  const p2Engaged = dragging === "p2" || hoveredHandle === "p2" || focusedHandle === "p2";
  const dragPoint =
    dragging === "p1"
      ? { x: p1x, y: p1y, u: draft.x1, v: draft.y1 }
      : dragging === "p2"
        ? { x: p2x, y: p2y, u: draft.x2, v: draft.y2 }
        : null;

  const badgeLayout = dragPoint
    ? (() => {
        const w = 64;
        const h = 18;
        const flipLeft = dragPoint.u > 0.62;
        const flipDown = dragPoint.v > 0.84;
        const bx = flipLeft ? dragPoint.x - w - 10 : dragPoint.x + 10;
        const by = flipDown ? dragPoint.y + 10 : dragPoint.y - h - 10;
        return {
          x: Math.min(VIEW_SIZE - w - 4, Math.max(4, bx)),
          y: Math.min(VIEW_SIZE - h - 4, Math.max(4, by)),
          w,
          h,
          text: `${dragPoint.u.toFixed(2)}, ${dragPoint.v.toFixed(2)}`,
        };
      })()
    : null;

  const presetsForMode = React.useMemo(
    () =>
      ROLL_CURVE_PRESETS.map((preset) =>
        preset.id === "default" ? { ...preset, easing: activeDefaultEasing } : preset
      ),
    [activeDefaultEasing]
  );
  const activePreset =
    presetsForMode.find((preset) => isSameRollEasing(preset.easing, draft)) ?? null;
  const isDefault =
    isSameRollEasing(draft, activeDefaultEasing) && activeDuration === activeDefaultDuration;

  const progressDot =
    previewProgress !== null
      ? {
          x: toSvgX(previewProgress),
          y: toSvgY(evaluateCubicBezierY(previewProgress, draft)),
        }
      : null;

  const pair0 = previewPairs[lineIndex % previewPairs.length];
  const pair1 = previewPairs[(lineIndex + 1) % previewPairs.length];
  const pair2 = previewPairs[(lineIndex + 2) % previewPairs.length];

  const shadowFilterId = `roll-handle-shadow-${uid}`;
  const arm1GradId = `roll-arm-p1-${uid}`;
  const arm2GradId = `roll-arm-p2-${uid}`;

  return (
    <div id="rollCurveEditor" className="grid grid-cols-1 gap-4 md:grid-cols-[248px_minmax(0,1fr)]">
      {/* Left column: 3-mode switcher + minimalist monochrome interactive SVG canvas */}
      <div className="flex flex-col gap-2">
        <SegmentedControl
          size="sm"
          trackVariant="seg"
          thumbSurface="active"
          ariaLabel={t("UI_RollModeSwitchAria")}
          value={activeMode}
          onValueChange={(value) => handleModeChange(value as RollCurveMode)}
          className="grid w-full grid-cols-3"
          itemClassName="px-1.5 text-[11px]"
          options={[
            {
              value: "single",
              label: t("UI_RollModeSingle"),
              dataAttributes: { "data-roll-mode": "single" },
            },
            {
              value: "double",
              label: t("UI_RollModeDouble"),
              dataAttributes: { "data-roll-mode": "double" },
            },
            {
              value: "singleLine",
              label: t("UI_RollModeSingleLine"),
              dataAttributes: { "data-roll-mode": "singleLine" },
            },
          ]}
        />

        <div className="relative overflow-hidden rounded-[var(--radius-sm)] border border-border bg-background p-1">
          <svg
            ref={svgRef}
            data-roll-curve-canvas=""
            viewBox={`0 0 ${VIEW_SIZE} ${VIEW_SIZE}`}
            className="block aspect-square w-full touch-none select-none"
          >
            <defs>
              <filter id={shadowFilterId} x="-50%" y="-50%" width="200%" height="200%">
                <feDropShadow
                  dx="0"
                  dy="1"
                  stdDeviation="1.6"
                  floodColor="#000000"
                  floodOpacity="0.32"
                />
              </filter>

              <linearGradient
                id={arm1GradId}
                gradientUnits="userSpaceOnUse"
                x1={p0x}
                y1={p0y}
                x2={p1x}
                y2={p1y}
              >
                <stop
                  offset="0%"
                  stopColor="var(--foreground)"
                  stopOpacity={p1Engaged ? 0.2 : 0.1}
                />
                <stop
                  offset="100%"
                  stopColor="var(--foreground)"
                  stopOpacity={p1Engaged ? 0.85 : 0.48}
                />
              </linearGradient>

              <linearGradient
                id={arm2GradId}
                gradientUnits="userSpaceOnUse"
                x1={p3x}
                y1={p3y}
                x2={p2x}
                y2={p2y}
              >
                <stop
                  offset="0%"
                  stopColor="var(--foreground)"
                  stopOpacity={p2Engaged ? 0.2 : 0.1}
                />
                <stop
                  offset="100%"
                  stopColor="var(--foreground)"
                  stopOpacity={p2Engaged ? 0.85 : 0.48}
                />
              </linearGradient>
            </defs>

            {/* Plot frame */}
            <rect
              x={PLOT_PAD}
              y={PLOT_PAD}
              width={PLOT_SIZE}
              height={PLOT_SIZE}
              rx={4}
              fill="var(--card)"
              fillOpacity="0.45"
              stroke="var(--border)"
              strokeWidth="1"
            />

            {/* 4x4 subtle grid */}
            {[0.25, 0.5, 0.75].map((tick) => (
              <React.Fragment key={tick}>
                <line
                  x1={toSvgX(tick)}
                  y1={PLOT_PAD}
                  x2={toSvgX(tick)}
                  y2={PLOT_PAD + PLOT_SIZE}
                  stroke="var(--border)"
                  strokeOpacity="0.55"
                  strokeWidth="1"
                  strokeDasharray="2 3"
                />
                <line
                  x1={PLOT_PAD}
                  y1={toSvgY(tick)}
                  x2={PLOT_PAD + PLOT_SIZE}
                  y2={toSvgY(tick)}
                  stroke="var(--border)"
                  strokeOpacity="0.55"
                  strokeWidth="1"
                  strokeDasharray="2 3"
                />
              </React.Fragment>
            ))}

            {/* Linear diagonal reference */}
            <line
              x1={p0x}
              y1={p0y}
              x2={p3x}
              y2={p3y}
              stroke="var(--muted-foreground)"
              strokeOpacity="0.18"
              strokeWidth="1"
              strokeDasharray="3 4"
            />

            {/* Inactive reference curves (muted monochrome dashed; click to switch) */}
            {inactiveModes.map((mode) => {
              const pathD = buildPath(easingsByMode[mode]);
              return (
                <g
                  key={mode}
                  data-roll-curve-inactive={mode}
                  className="cursor-pointer"
                  onClick={() => handleModeChange(mode)}
                >
                  <path d={pathD} fill="none" stroke="transparent" strokeWidth="14" />
                  <path
                    d={pathD}
                    fill="none"
                    stroke="var(--muted-foreground)"
                    strokeOpacity="0.28"
                    strokeWidth="1.4"
                    strokeDasharray="3.5 3.5"
                    strokeLinecap="round"
                  />
                </g>
              );
            })}

            {/* Orthogonal projection guides while dragging an anchor */}
            {dragPoint && (
              <g pointerEvents="none">
                <line
                  x1={dragPoint.x}
                  y1={dragPoint.y}
                  x2={dragPoint.x}
                  y2={PLOT_PAD + PLOT_SIZE}
                  stroke="var(--muted-foreground)"
                  strokeOpacity="0.38"
                  strokeWidth="1"
                  strokeDasharray="2 2.5"
                />
                <line
                  x1={PLOT_PAD}
                  y1={dragPoint.y}
                  x2={dragPoint.x}
                  y2={dragPoint.y}
                  stroke="var(--muted-foreground)"
                  strokeOpacity="0.38"
                  strokeWidth="1"
                  strokeDasharray="2 2.5"
                />
                <circle
                  cx={dragPoint.x}
                  cy={PLOT_PAD + PLOT_SIZE}
                  r={2}
                  fill="var(--foreground)"
                  fillOpacity="0.55"
                />
                <circle
                  cx={PLOT_PAD}
                  cy={dragPoint.y}
                  r={2}
                  fill="var(--foreground)"
                  fillOpacity="0.55"
                />
              </g>
            )}

            {/* Monochrome gradient control arms (fine dashed at rest, solid when hovered/dragged) */}
            <line
              x1={p0x}
              y1={p0y}
              x2={p1x}
              y2={p1y}
              stroke={`url(#${arm1GradId})`}
              strokeWidth={p1Engaged ? 1.6 : 1.25}
              strokeDasharray={p1Engaged ? undefined : "3 2.5"}
              strokeLinecap="round"
              pointerEvents="none"
            />
            <line
              x1={p3x}
              y1={p3y}
              x2={p2x}
              y2={p2y}
              stroke={`url(#${arm2GradId})`}
              strokeWidth={p2Engaged ? 1.6 : 1.25}
              strokeDasharray={p2Engaged ? undefined : "3 2.5"}
              strokeLinecap="round"
              pointerEvents="none"
            />

            {/* Highlighted active curve */}
            <path
              data-roll-curve-path=""
              data-roll-curve-active={activeMode}
              d={activeCurvePath}
              fill="none"
              stroke="var(--foreground)"
              strokeWidth="2.5"
              strokeLinecap="round"
            />

            {/* Replay progress indicator */}
            {progressDot && (
              <g pointerEvents="none">
                <line
                  x1={progressDot.x}
                  y1={PLOT_PAD + PLOT_SIZE}
                  x2={progressDot.x}
                  y2={progressDot.y}
                  stroke="var(--foreground)"
                  strokeOpacity="0.22"
                  strokeWidth="1"
                  strokeDasharray="2 2"
                />
                <circle
                  cx={progressDot.x}
                  cy={progressDot.y}
                  r={4.25}
                  fill="var(--foreground)"
                  stroke="var(--background)"
                  strokeWidth="1.75"
                />
              </g>
            )}

            {/* Crisp hollow endpoint vertices (0,0) & (1,1) */}
            <circle
              cx={p0x}
              cy={p0y}
              r={3.25}
              fill="var(--background)"
              stroke="var(--foreground)"
              strokeOpacity="0.6"
              strokeWidth="1.5"
              pointerEvents="none"
            />
            <circle
              cx={p3x}
              cy={p3y}
              r={3.25}
              fill="var(--background)"
              stroke="var(--foreground)"
              strokeOpacity="0.6"
              strokeWidth="1.5"
              pointerEvents="none"
            />

            {/* Draggable Anchor P1 (Minimalist Monochrome Hollow Precision Ring) */}
            <g
              role="slider"
              tabIndex={0}
              data-roll-anchor="p1"
              aria-label={t("UI_RollAnchorStart")}
              aria-valuetext={`${draft.x1.toFixed(2)}, ${draft.y1.toFixed(2)}`}
              className="cursor-grab outline-none active:cursor-grabbing"
              onMouseEnter={() => setHoveredHandle("p1")}
              onMouseLeave={() => setHoveredHandle((prev) => (prev === "p1" ? null : prev))}
              onFocus={() => setFocusedHandle("p1")}
              onBlur={() => setFocusedHandle((prev) => (prev === "p1" ? null : prev))}
              onPointerDown={(event) => handleAnchorPointerDown("p1", event)}
              onPointerMove={(event) => handleAnchorPointerMove("p1", event)}
              onPointerUp={(event) => handleAnchorPointerUp("p1", event)}
              onPointerCancel={(event) => handleAnchorPointerUp("p1", event)}
              onKeyDown={(event) => handleAnchorKeyDown("p1", event)}
            >
              <circle cx={p1x} cy={p1y} r={16} fill="transparent" />
              {p1Engaged && (
                <circle
                  cx={p1x}
                  cy={p1y}
                  r={dragging === "p1" ? 13 : 11}
                  fill="var(--foreground)"
                  fillOpacity={dragging === "p1" ? 0.14 : 0.08}
                />
              )}
              {focusedHandle === "p1" && (
                <circle
                  cx={p1x}
                  cy={p1y}
                  r={10}
                  fill="none"
                  stroke="var(--ring)"
                  strokeWidth="1.25"
                  strokeDasharray="2.5 2"
                />
              )}
              <circle
                cx={p1x}
                cy={p1y}
                r={p1Engaged ? 7.8 : 6.8}
                fill="none"
                stroke="var(--background)"
                strokeWidth="1.5"
                pointerEvents="none"
              />
              <circle
                cx={p1x}
                cy={p1y}
                r={p1Engaged ? 6.25 : 5.25}
                fill="var(--background)"
                stroke="var(--foreground)"
                strokeWidth="2.25"
                filter={`url(#${shadowFilterId})`}
              />
            </g>

            {/* Draggable Anchor P2 (Minimalist Monochrome Hollow Precision Ring) */}
            <g
              role="slider"
              tabIndex={0}
              data-roll-anchor="p2"
              aria-label={t("UI_RollAnchorEnd")}
              aria-valuetext={`${draft.x2.toFixed(2)}, ${draft.y2.toFixed(2)}`}
              className="cursor-grab outline-none active:cursor-grabbing"
              onMouseEnter={() => setHoveredHandle("p2")}
              onMouseLeave={() => setHoveredHandle((prev) => (prev === "p2" ? null : prev))}
              onFocus={() => setFocusedHandle("p2")}
              onBlur={() => setFocusedHandle((prev) => (prev === "p2" ? null : prev))}
              onPointerDown={(event) => handleAnchorPointerDown("p2", event)}
              onPointerMove={(event) => handleAnchorPointerMove("p2", event)}
              onPointerUp={(event) => handleAnchorPointerUp("p2", event)}
              onPointerCancel={(event) => handleAnchorPointerUp("p2", event)}
              onKeyDown={(event) => handleAnchorKeyDown("p2", event)}
            >
              <circle cx={p2x} cy={p2y} r={16} fill="transparent" />
              {p2Engaged && (
                <circle
                  cx={p2x}
                  cy={p2y}
                  r={dragging === "p2" ? 13 : 11}
                  fill="var(--foreground)"
                  fillOpacity={dragging === "p2" ? 0.14 : 0.08}
                />
              )}
              {focusedHandle === "p2" && (
                <circle
                  cx={p2x}
                  cy={p2y}
                  r={10}
                  fill="none"
                  stroke="var(--ring)"
                  strokeWidth="1.25"
                  strokeDasharray="2.5 2"
                />
              )}
              <circle
                cx={p2x}
                cy={p2y}
                r={p2Engaged ? 7.8 : 6.8}
                fill="none"
                stroke="var(--background)"
                strokeWidth="1.5"
                pointerEvents="none"
              />
              <circle
                cx={p2x}
                cy={p2y}
                r={p2Engaged ? 6.25 : 5.25}
                fill="var(--background)"
                stroke="var(--foreground)"
                strokeWidth="2.25"
                filter={`url(#${shadowFilterId})`}
              />
            </g>

            {/* Floating coordinate pill next to dragged handle */}
            {badgeLayout && (
              <g pointerEvents="none">
                <rect
                  x={badgeLayout.x}
                  y={badgeLayout.y}
                  width={badgeLayout.w}
                  height={badgeLayout.h}
                  rx={4}
                  fill="var(--popover)"
                  stroke="var(--border)"
                  strokeWidth="1"
                  filter={`url(#${shadowFilterId})`}
                />
                <text
                  x={badgeLayout.x + badgeLayout.w / 2}
                  y={badgeLayout.y + badgeLayout.h / 2 + 3.2}
                  textAnchor="middle"
                  fontSize="9.5"
                  fontWeight="600"
                  fill="var(--foreground)"
                  fontFamily="ui-monospace, SFMono-Regular, Menlo, monospace"
                >
                  {badgeLayout.text}
                </text>
              </g>
            )}

            {/* Subtle corner labels */}
            <text
              x={PLOT_PAD}
              y={VIEW_SIZE - 6}
              fontSize="9.5"
              fill="var(--muted-foreground)"
              fillOpacity="0.65"
              fontFamily="ui-monospace, SFMono-Regular, Menlo, monospace"
            >
              0,0
            </text>
            <text
              x={PLOT_PAD + PLOT_SIZE}
              y={PLOT_PAD - 7}
              textAnchor="end"
              fontSize="9.5"
              fill="var(--muted-foreground)"
              fillOpacity="0.65"
              fontFamily="ui-monospace, SFMono-Regular, Menlo, monospace"
            >
              1,1
            </text>
          </svg>
        </div>

        <div className="flex items-center justify-between gap-2 px-0.5 text-[11px] text-muted-foreground">
          {dragging ? (
            <span className="font-mono text-foreground tabular-nums">
              {dragging === "p1"
                ? `P1 (${draft.x1.toFixed(2)}, ${draft.y1.toFixed(2)})`
                : `P2 (${draft.x2.toFixed(2)}, ${draft.y2.toFixed(2)})`}
            </span>
          ) : (
            <span>{t("UI_RollCurveCanvasHint")}</span>
          )}
        </div>
      </div>

      {/* Right column: Preview, Presets, Anchor Inputs, Duration & CSS string */}
      <div className="flex min-w-0 flex-col justify-between gap-3">
        {/* Mini Live Roll Preview (matches selected Single-line / 2-line Step / 2-line Pair mode) */}
        <div className="space-y-1.5">
          <div className="flex items-center justify-between gap-2">
            <span className="text-xs font-semibold text-foreground">
              {t("UI_RollCurvePreview")}
            </span>
            <div className="flex items-center gap-1.5">
              <Button
                type="button"
                variant="secondary"
                size="sm"
                data-roll-replay=""
                className="h-7 gap-1.5 rounded-[var(--radius-sm)] border border-input px-2.5 text-xs font-semibold"
                onClick={() => triggerReplay()}
              >
                <Play className="size-3 fill-current" />
                <span>{t("UI_RollCurveReplay")}</span>
              </Button>
              <Button
                type="button"
                variant="ghost"
                size="sm"
                data-roll-reset=""
                disabled={isDefault}
                className="h-7 gap-1 rounded-[var(--radius-sm)] px-2 text-xs text-muted-foreground hover:text-foreground"
                onClick={() => {
                  applyAndCommitEasing(activeDefaultEasing, false);
                  commitActiveDuration(activeDefaultDuration);
                  triggerReplay(activeDefaultDuration);
                }}
              >
                <RotateCcw className="size-3" />
                <span>{t("UI_RollCurveReset")}</span>
              </Button>
            </div>
          </div>

          <div className="flex items-center gap-2.5 rounded-[var(--radius-sm)] border border-border bg-preview-bg px-2.5 py-1.5">
            <span
              aria-hidden="true"
              className="grid size-[34px] shrink-0 place-items-center rounded-[6px] border border-input bg-secondary text-[11px] font-bold tracking-[0.02em] text-foreground"
            >
              TL
            </span>
            <div
              data-roll-preview-viewport={activeMode}
              className="relative h-[40px] min-w-0 flex-1 overflow-hidden"
              style={
                rolling
                  ? (() => {
                      const mask =
                        activeMode === "singleLine"
                          ? "linear-gradient(to bottom, transparent 0, transparent 5px, #000 9px, #000 31px, transparent 35px, transparent 100%)"
                          : "linear-gradient(to bottom, transparent 0, transparent 0.5px, #000 3px, #000 36px, transparent 38.5px, transparent 100%)";
                      return {
                        WebkitMaskImage: mask,
                        maskImage: mask,
                      };
                    })()
                  : undefined
              }
            >
              {activeMode === "singleLine" ? (
                <div
                  data-roll-preview-track="singleLine"
                  className="flex flex-col pt-[9px]"
                  style={{
                    transform: rolling ? "translateY(-24px)" : "translateY(0px)",
                    transition: rolling
                      ? `transform ${activeDuration}ms ${cssString}`
                      : "none",
                  }}
                >
                  <span
                    className="block h-[22px] truncate text-[15px] leading-[22px] font-bold text-foreground"
                    style={{
                      opacity: rolling ? 0 : 0.95,
                      transition: rolling ? `opacity ${activeDuration}ms ease-out` : "none",
                    }}
                  >
                    {pair0.line}
                  </span>
                  <span
                    className="mt-[2px] block h-[22px] truncate text-[15px] leading-[22px] font-bold text-foreground"
                    style={{
                      opacity: rolling ? 0.95 : 0,
                      transition: rolling ? `opacity ${activeDuration}ms ease-out` : "none",
                    }}
                  >
                    {pair1.line}
                  </span>
                </div>
              ) : activeMode === "single" ? (
                <div
                  data-roll-preview-track="single"
                  className="flex flex-col pt-[3px]"
                  style={{
                    transform: rolling ? "translateY(-17px)" : "translateY(0px)",
                    transition: rolling
                      ? `transform ${activeDuration}ms ${cssString}`
                      : "none",
                  }}
                >
                  <span
                    className="block h-[16px] truncate text-xs leading-[16px] font-bold text-foreground"
                    style={{
                      opacity: rolling ? 0 : 0.95,
                      transition: rolling ? `opacity ${activeDuration}ms ease-out` : "none",
                    }}
                  >
                    {pair0.line}
                  </span>
                  <span
                    className="mt-[1px] block h-[16px] origin-left truncate text-xs leading-[16px] font-bold text-foreground"
                    style={{
                      opacity: rolling ? 0.95 : 0.6,
                      transform: rolling ? "scale(1)" : "scale(0.92)",
                      transition: rolling
                        ? `opacity ${activeDuration}ms ease-out, transform ${activeDuration}ms ${cssString}`
                        : "none",
                    }}
                  >
                    {pair1.line}
                  </span>
                  <span
                    className="mt-[1px] block h-[16px] origin-left truncate text-xs leading-[16px] font-bold text-foreground"
                    style={{
                      opacity: rolling ? 0.6 : 0,
                      transform: "scale(0.92)",
                      transition: rolling ? `opacity ${activeDuration}ms ease-out` : "none",
                    }}
                  >
                    {pair2.line}
                  </span>
                </div>
              ) : (
                <div
                  data-roll-preview-track="double"
                  className="flex flex-col pt-[3px]"
                  style={{
                    transform: rolling ? "translateY(-34px)" : "translateY(0px)",
                    transition: rolling
                      ? `transform ${activeDuration}ms ${cssString}`
                      : "none",
                  }}
                >
                  <span className="block h-[16px] truncate text-xs leading-[16px] font-bold text-foreground opacity-95">
                    {pair0.line}
                  </span>
                  <span className="mt-[1px] block h-[16px] truncate text-[11px] leading-[16px] font-medium text-foreground/70">
                    {pair0.trans}
                  </span>
                  <span className="mt-[1px] block h-[16px] truncate text-xs leading-[16px] font-bold text-foreground opacity-95">
                    {pair1.line}
                  </span>
                  <span className="mt-[1px] block h-[16px] truncate text-[11px] leading-[16px] font-medium text-foreground/70">
                    {pair1.trans}
                  </span>
                </div>
              )}
            </div>
          </div>
        </div>

        {/* Presets */}
        <div className="space-y-1.5">
          <span className="block text-xs font-semibold text-foreground">
            {t("UI_RollCurvePresets")}
          </span>
          <div className="flex flex-wrap gap-1.5">
            {presetsForMode.map((preset) => {
              const selected = activePreset?.id === preset.id;
              return (
                <button
                  key={preset.id}
                  type="button"
                  data-roll-preset={preset.id}
                  aria-pressed={selected}
                  onClick={() => applyAndCommitEasing(preset.easing, true)}
                  className={cn(
                    "inline-flex h-8 items-center gap-1.5 rounded-[var(--radius-sm)] border px-2.5 text-xs font-medium transition-[background-color,border-color,color] duration-150 outline-none focus-visible:ring-2 focus-visible:ring-ring",
                    selected
                      ? "border-choice-selected-border bg-choice-selected-bg font-semibold text-foreground"
                      : "border-choice-border bg-choice-bg text-muted-foreground hover:border-choice-hover-border hover:bg-choice-hover-bg hover:text-foreground"
                  )}
                >
                  <RollCurveSparkline easing={preset.easing} className="size-3.5" />
                  <span>{t(preset.labelKey)}</span>
                </button>
              );
            })}
          </div>
        </div>

        {/* Anchor Coordinate Inputs (unified hollow monochrome rings matching canvas handles) */}
        <div className="space-y-1.5">
          <span className="block text-xs font-semibold text-foreground">
            {t("UI_RollAnchorPoints")}
          </span>
          <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
            {(
              [
                {
                  id: "p1",
                  titleKey: "UI_RollAnchorStart",
                  fields: [
                    { key: "x1" as const, label: "X1" },
                    { key: "y1" as const, label: "Y1" },
                  ],
                },
                {
                  id: "p2",
                  titleKey: "UI_RollAnchorEnd",
                  fields: [
                    { key: "x2" as const, label: "X2" },
                    { key: "y2" as const, label: "Y2" },
                  ],
                },
              ] as const
            ).map((group) => (
              <div
                key={group.id}
                className="rounded-[var(--radius-sm)] border border-border bg-background/70 px-2.5 py-2"
              >
                <div className="mb-1.5 flex items-center gap-1.5 text-[11px] font-semibold text-muted-foreground">
                  <span
                    aria-hidden="true"
                    className="size-2 shrink-0 rounded-full border-[1.75px] border-foreground bg-background"
                  />
                  <span>{t(group.titleKey)}</span>
                </div>
                <div className="grid grid-cols-2 gap-1.5">
                  {group.fields.map(({ key, label }) => (
                    <label key={key} className="flex items-center gap-1.5">
                      <span className="w-4 shrink-0 font-mono text-[11px] font-semibold text-muted-foreground">
                        {label}
                      </span>
                      <Input
                        type="number"
                        inputMode="decimal"
                        min={0}
                        max={1}
                        step={0.01}
                        data-roll-coord={key}
                        aria-label={label}
                        value={coordDrafts[key]}
                        onFocus={() => setEditingCoord(key)}
                        onChange={(event) => {
                          const raw = event.target.value;
                          setCoordDrafts((prev) => ({ ...prev, [key]: raw }));
                          const parsed = Number(raw);
                          if (
                            raw.trim() !== "" &&
                            Number.isFinite(parsed) &&
                            parsed >= 0 &&
                            parsed <= 1
                          ) {
                            const next = {
                              ...draftRef.current,
                              [key]: clampUnit(parsed, draft[key], 3),
                            };
                            draftRef.current = next;
                            setDraft(next);
                          }
                        }}
                        onBlur={() => commitCoordInput(key)}
                        onKeyDown={(event) => {
                          if (event.key === "Enter") {
                            event.currentTarget.blur();
                          }
                        }}
                        className="h-8 px-2 text-center font-mono text-xs tabular-nums"
                      />
                    </label>
                  ))}
                </div>
              </div>
            ))}
          </div>
        </div>

        {/* Duration Stepper + CSS Bezier Readout/Paste */}
        <div className="grid grid-cols-1 gap-2.5 sm:grid-cols-[auto_minmax(0,1fr)] sm:items-end">
          <div className="space-y-1">
            <span className="block text-xs font-semibold text-foreground">
              {t("UI_RollAnimationDuration")}
            </span>
            <NumberStepper
              value={activeDuration}
              min={MIN_ROLL_DURATION_MS}
              max={MAX_ROLL_DURATION_MS}
              step={20}
              delta={20}
              unit="ms"
              inputAriaLabel={t("UI_RollAnimationDuration")}
              decreaseLabel={`-20 ms ${t("UI_RollAnimationDuration")}`}
              increaseLabel={`+20 ms ${t("UI_RollAnimationDuration")}`}
              className="w-[144px]"
              onCommit={(next) => {
                const clamped = clampRollDurationMs(next, activeDefaultDuration);
                commitActiveDuration(clamped);
                triggerReplay(clamped);
              }}
            />
          </div>

          <div className="min-w-0 space-y-1">
            <label
              htmlFor="rollCurveCssInput"
              className="block text-xs font-semibold text-foreground"
            >
              {t("UI_RollCurveCssLabel")}
            </label>
            <div className="flex items-center gap-1.5">
              <Input
                id="rollCurveCssInput"
                type="text"
                value={cssDraft}
                onFocus={() => setEditingCss(true)}
                onChange={(event) => setCssDraft(event.target.value)}
                onBlur={commitCssInput}
                onKeyDown={(event) => {
                  if (event.key === "Enter") {
                    event.currentTarget.blur();
                  }
                }}
                className="h-9 min-w-0 flex-1 font-mono text-[11px]"
              />
              <Button
                type="button"
                variant="secondary"
                size="sm"
                className="h-9 shrink-0 gap-1.5 rounded-[var(--radius-sm)] border border-input px-2.5 text-xs font-semibold"
                onClick={handleCopyCss}
              >
                {copied ? <Check className="size-3.5 text-success" /> : <Copy className="size-3.5" />}
                <span>{t(copied ? "UI_RollCurveCopied" : "UI_RollCurveCopy")}</span>
              </Button>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
