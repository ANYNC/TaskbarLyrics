import * as React from "react";
import { ChevronDown, Play, RotateCcw } from "lucide-react";
import { AppLogo } from "@/components/AppLogo";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Card, CardContent } from "@/components/ui/card";
import { Collapsible, CollapsibleContent, CollapsibleTrigger } from "@/components/ui/collapsible";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Separator } from "@/components/ui/separator";
import { t } from "@/lib/i18n";
import type { LyricRollEasing } from "@/lib/types";
import "./RollCurveEditor.css";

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

export function isSameRollEasing(a: LyricRollEasing, b: LyricRollEasing): boolean {
  return (
    Math.abs(a.x1 - b.x1) < 0.0005 &&
    Math.abs(a.y1 - b.y1) < 0.0005 &&
    Math.abs(a.x2 - b.x2) < 0.0005 &&
    Math.abs(a.y2 - b.y2) < 0.0005
  );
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


const MODE_LABELS: Record<RollCurveMode, string> = {
  single: "UI_RollModeSingle",
  double: "UI_RollModeDouble",
  singleLine: "UI_RollModeSingleLine",
};

const PLOT_PAD = 14;
const ANCHORS = [
  { id: "p1", x: "x1", y: "y1", label: "UI_RollAnchorStart" },
  { id: "p2", x: "x2", y: "y2", label: "UI_RollAnchorEnd" },
] as const;

function RollValue({
  value, label, field, onCommit,
}: {
  value: number;
  label: string;
  field?: keyof LyricRollEasing;
  onCommit: (value: number) => void;
}) {
  const [editing, setEditing] = React.useState<string | null>(null);
  // WebView2 also matches :focus-visible on text fields focused by mouse.
  const [pointerFocus, setPointerFocus] = React.useState(false);
  const cancelled = React.useRef(false);
  const format = (v: number) => field ? v.toFixed(2) : String(v);
  const normalize = (v: number) => field ? clampUnit(v, value, 3) : clampRollDurationMs(v, value);

  return (
    <input
      type="text"
      aria-label={label}
      inputMode={field ? "decimal" : "numeric"}
      data-roll-coord={field}
      data-pointer-focus={pointerFocus || undefined}
      onPointerDown={(event) => {
        if (event.button === 0) setPointerFocus(true);
      }}
      onPointerCancel={() => setPointerFocus(false)}
      spellCheck={false}
      value={editing ?? format(value)}
      onFocus={(event) => {
        cancelled.current = false;
        setEditing(field && value !== Number(format(value)) ? String(value) : format(value));
        event.currentTarget.select();
      }}
      onChange={(event) => setEditing(event.target.value)}
      onBlur={(event) => {
        const raw = event.currentTarget.value.trim();
        setPointerFocus(false);
        setEditing(null);
        if (cancelled.current || !raw || !Number.isFinite(Number(raw))) return;
        const next = normalize(Number(raw));
        if (next !== value) onCommit(next);
      }}
      onKeyDown={(event) => {
        if (event.key === "Enter" || event.key === "Escape") {
          cancelled.current = event.key === "Escape";
          event.currentTarget.blur();
        } else if (event.key === "ArrowUp" || event.key === "ArrowDown") {
          event.preventDefault();
          const step = field ? (event.shiftKey ? 0.05 : 0.01) : 20;
          const delta = event.key === "ArrowUp" ? step : -step;
          setEditing(format(normalize(Number(event.currentTarget.value) + delta)));
        }
      }}
    />
  );
}

function RollDuration({ value, onCommit }: { value: number; onCommit: (next: number) => void }) {
  const [pending, setPending] = React.useState<number | null>(null);
  const duration = pending ?? value;
  const label = t("UI_RollAnimationDuration");

  function finish() {
    setPending(null);
    if (duration !== value) onCommit(duration);
  }

  return (
    <div className="roll-duration">
      <label htmlFor="rollDuration" className="shrink-0 text-[11px] font-medium">
        {label}
      </label>
      <input
        type="range"
        id="rollDuration"
        min={MIN_ROLL_DURATION_MS}
        max={MAX_ROLL_DURATION_MS}
        step={1}
        value={duration}
        aria-valuetext={duration + " ms"}
        style={{ "--roll-fill": ((duration - MIN_ROLL_DURATION_MS) * 100 /
          (MAX_ROLL_DURATION_MS - MIN_ROLL_DURATION_MS)) + "%" } as React.CSSProperties}
        onPointerDown={(event) => event.currentTarget.setPointerCapture?.(event.pointerId)}
        onChange={(event) => setPending(event.currentTarget.valueAsNumber)}
        onPointerUp={finish}
        onPointerCancel={() => setPending(null)}
        onKeyUp={finish}
        onBlur={finish}
      />
      <label className="roll-ms">
        <RollValue value={duration} label={label + " (ms)"} onCommit={onCommit} />
        <span>ms</span>
      </label>
    </div>
  );
}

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
  const [open, setOpen] = React.useState(false);
  const [plot, setPlot] = React.useState({ width: 900, height: 220 });

  React.useLayoutEffect(() => {
    const svg = svgRef.current;
    if (!open || !svg) return;
    const measure = () => {
      const { width, height } = svg.getBoundingClientRect();
      if (width > 2 * PLOT_PAD && height > 2 * PLOT_PAD) setPlot({ width, height });
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(svg);
    return () => observer.disconnect();
  }, [open]);

  // The settings snapshot may arrive after the editor mounts.
  const [selectedMode, setSelectedMode] = React.useState<RollCurveMode | null>(null);
  const activeMode = selectedMode ?? initialMode;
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

  const cssString = React.useMemo(() => formatCssCubicBezier(draft), [draft]);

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
      setSelectedMode(nextMode);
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

    const width = rect.width - 2 * PLOT_PAD;
    const height = rect.height - 2 * PLOT_PAD;
    if (width <= 0 || height <= 0) return null;
    const u = clampUnit((clientX - rect.left - PLOT_PAD) / width, 0);
    const v = clampUnit(1 - (clientY - rect.top - PLOT_PAD) / height, 0);
    return { u, v };
  }, []);

  const handleAnchorPointerDown = (
    handle: "p1" | "p2",
    event: React.PointerEvent<SVGGElement>
  ) => {
    event.currentTarget.focus({ preventScroll: true });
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


  // Map both the live and reference paths through the same rectangular plot.
  const toSvgX = (u: number) => PLOT_PAD + u * (plot.width - 2 * PLOT_PAD);
  const toSvgY = (v: number) => PLOT_PAD + (1 - v) * (plot.height - 2 * PLOT_PAD);
  const buildPath = (e: LyricRollEasing) =>
    `M ${toSvgX(0)} ${toSvgY(0)} C ${toSvgX(e.x1)} ${toSvgY(e.y1)}, ${toSvgX(e.x2)} ${toSvgY(e.y2)}, ${toSvgX(1)} ${toSvgY(1)}`;

  const inactiveModes = ROLL_MODE_ORDER.filter((mode) => mode !== activeMode);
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


  const columns = plot.width > 680 ? 12 : 8;
  const modeOptions = ROLL_MODE_ORDER.map((mode) => ({
    value: mode,
    label: t(MODE_LABELS[mode]),
    dataAttributes: { "data-roll-mode": mode },
  }));

  return (
    <Collapsible open={open} onOpenChange={setOpen}>
      <Card className="roll-card">
        <div className="roll-header">
          <CollapsibleTrigger asChild>
            <button id="rollAnimationToggleButton" type="button" className="roll-heading">
              <span className="ui-card-title block font-bold">{t("UI_RollAnimationTitle")}</span>
              <span className="ui-description mt-1 block text-muted-foreground">
                {t("UI_RollAnimationDescription")}
              </span>
              <ChevronDown aria-hidden className="roll-chevron size-4 text-muted-foreground" />
            </button>
          </CollapsibleTrigger>
          {open ? (
            <SegmentedControl
              size="sm"
              trackVariant="seg"
              thumbSurface="active"
              ariaLabel={t("UI_RollModeSwitchAria")}
              value={activeMode}
              onValueChange={(mode) => handleModeChange(mode as RollCurveMode)}
              className="roll-modes grid grid-cols-3"
              itemClassName="px-1.5 text-[11px]"
              options={modeOptions}
            />
          ) : (
            <div data-roll-summary="" className="roll-summary">
              {modeOptions.map(({ value, label }) => (
                <span key={value}>{label} <span className="font-mono">{durationsByMode[value]}ms</span></span>
              ))}
            </div>
          )}
        </div>
        <CollapsibleContent>
          <Separator />
          <CardContent id="rollCurveEditor" className="grid grid-cols-1 gap-3.5 px-[18px] py-4">
            <div className="roll-listen">
              <div className="flex min-w-0 flex-1 items-center gap-3 px-3.5">
                <AppLogo className="size-[38px]" />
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
                      className="flex flex-col pt-[2px]"
                      style={{
                        transform: rolling ? "translateY(-19px)" : "translateY(0px)",
                        transition: rolling
                          ? `transform ${activeDuration}ms ${cssString}`
                          : "none",
                      }}
                    >
                      <span
                        className="block h-[16px] truncate text-[13px] leading-[16px] font-bold text-foreground"
                        style={{
                          opacity: rolling ? 0 : 0.95,
                          transition: rolling ? `opacity ${activeDuration}ms ease-out` : "none",
                        }}
                      >
                        {pair0.line}
                      </span>
                      <span
                        className="mt-[3px] block h-[16px] origin-left truncate text-[13px] leading-[16px] font-bold text-foreground"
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
                        className="mt-[3px] block h-[16px] origin-left truncate text-[13px] leading-[16px] font-bold text-foreground"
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
                      className="flex flex-col pt-[2px]"
                      style={{
                        transform: rolling ? "translateY(-38px)" : "translateY(0px)",
                        transition: rolling
                          ? `transform ${activeDuration}ms ${cssString}`
                          : "none",
                      }}
                    >
                      <span className="block h-[16px] truncate text-[13px] leading-[16px] font-bold text-foreground opacity-95">
                        {pair0.line}
                      </span>
                      <span className="mt-[3px] block h-[16px] truncate text-[11px] leading-[16px] font-medium text-foreground/70">
                        {pair0.trans}
                      </span>
                      <span className="mt-[3px] block h-[16px] truncate text-[13px] leading-[16px] font-bold text-foreground opacity-95">
                        {pair1.line}
                      </span>
                      <span className="mt-[3px] block h-[16px] truncate text-[11px] leading-[16px] font-medium text-foreground/70">
                        {pair1.trans}
                      </span>
                    </div>
                  )}
                </div>

              </div>
              <button
                type="button"
                data-roll-replay=""
                aria-label={t("UI_RollCurveReplay")}
                title={t("UI_RollCurveReplay")}
                onClick={() => triggerReplay()}
              >
                <Play size={18} strokeWidth={1.5} className="fill-current" />
              </button>
            </div>
            <div className="roll-plot">
              <div className="roll-preset-row flex items-center justify-between">
                <Select
                  value={activePreset?.id ?? "custom"}
                  onValueChange={(id) => {
                    const preset = presetsForMode.find((item) => item.id === id);
                    if (preset) applyAndCommitEasing(preset.easing);
                  }}
                >
                  <SelectTrigger
                    aria-label={t("UI_RollCurvePresets")}
                    size="sm"
                    className="w-auto gap-2 border-none bg-transparent px-2 text-xs font-semibold shadow-none hover:bg-nav-hover data-[size=sm]:h-7"
                  >
                    <SelectValue>{t(activePreset?.labelKey ?? "UI_RollPresetCustom")}</SelectValue>
                  </SelectTrigger>
                  <SelectContent align="start">
                    {presetsForMode.map((preset) => (
                      <SelectItem key={preset.id} value={preset.id} data-roll-preset={preset.id}>
                        {t(preset.labelKey)}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
                <button
                  type="button"
                  className="grid size-7 place-items-center rounded-md text-muted-foreground enabled:hover:bg-nav-hover enabled:hover:text-foreground disabled:opacity-45"
                  data-roll-reset=""
                  disabled={isDefault}
                  aria-label={t("UI_RollCurveReset")}
                  title={t("UI_RollCurveReset")}
                  onClick={() => {
                    applyAndCommitEasing(activeDefaultEasing, false);
                    commitActiveDuration(activeDefaultDuration);
                    triggerReplay(activeDefaultDuration);
                  }}
                >
                  <RotateCcw size={15} />
                </button>
              </div>
              <svg
                ref={svgRef}
                data-roll-curve-canvas=""
                className="roll-canvas"
                aria-label={t("UI_RollCurveCanvasHint")}
                fill="none"
                stroke="currentColor"
              >
                <g opacity="0.1" strokeDasharray="2 4">
                  {Array.from({ length: columns + 1 }, (_, i) => (
                    <line key={i} x1={toSvgX(i / columns)} x2={toSvgX(i / columns)} y1={toSvgY(0)} y2={toSvgY(1)} />
                  ))}
                  {[0, 0.25, 0.5, 0.75, 1].map((n) => (
                    <line key={n} x1={toSvgX(0)} x2={toSvgX(1)} y1={toSvgY(n)} y2={toSvgY(n)} />
                  ))}
                </g>
                <line x1={toSvgX(0)} y1={toSvgY(0)} x2={toSvgX(1)} y2={toSvgY(1)} opacity="0.14" strokeDasharray="3 5" />
                {inactiveModes.map((mode) => {
                  const d = buildPath(easingsByMode[mode]);
                  return (
                    <g key={mode} data-roll-curve-inactive={mode} onClick={() => handleModeChange(mode)}>
                      <title>{t(MODE_LABELS[mode])}</title>
                      <path d={d} stroke="transparent" strokeWidth="14" />
                      <path d={d} strokeDasharray="4 4" strokeLinecap="round" strokeWidth="1.4" />
                    </g>
                  );
                })}
                {ANCHORS.map(({ id, x, y }, i) => (
                  <line
                    key={id}
                    x1={toSvgX(i)} y1={toSvgY(i)}
                    x2={toSvgX(draft[x])} y2={toSvgY(draft[y])}
                    strokeWidth="1.2" strokeDasharray="4 4" opacity="0.42" pointerEvents="none"
                  />
                ))}
                <path
                  data-roll-curve-active={activeMode}
                  data-roll-curve-path=""
                  d={buildPath(draft)}
                  strokeWidth="2.4"
                  strokeLinecap="round"
                />
                {[0, 1].map((n) => (
                  <circle key={n} cx={toSvgX(n)} cy={toSvgY(n)} r="3.5" strokeWidth="1.6" fill="var(--card)" />
                ))}
                {progressDot && (
                  <circle cx={progressDot.x} cy={progressDot.y} r="5" stroke="var(--card)" strokeWidth="1.5" fill="currentColor" />
                )}
                {ANCHORS.map(({ id, x, y, label }) => (
                  <g
                    key={id}
                    transform={`translate(${toSvgX(draft[x])} ${toSvgY(draft[y])})`}
                    tabIndex={0}
                    aria-label={`${t(label)} X ${draft[x]} Y ${draft[y]}`}
                    data-roll-anchor={id}
                    onPointerDown={(event) => handleAnchorPointerDown(id, event)}
                    onPointerMove={(event) => handleAnchorPointerMove(id, event)}
                    onPointerUp={(event) => handleAnchorPointerUp(id, event)}
                    onPointerCancel={() => setDragging(null)}
                    onKeyDown={(event) => handleAnchorKeyDown(id, event)}
                    onFocus={() => setFocusedHandle(id)}
                    onBlur={() => setFocusedHandle(null)}
                    onPointerEnter={() => setHoveredHandle(id)}
                    onPointerLeave={() => setHoveredHandle(null)}
                  >
                    <circle r="13" fill="transparent" stroke="none" />
                    <circle r="6" fill="var(--card)" strokeWidth="2.3" />
                  </g>
                ))}
              </svg>
              <div className="roll-controls">
                <div className="roll-coordinates" role="group" aria-label={t("UI_RollAnchorPoints")}>
                  {ANCHORS.map(({ id, x, y, label }) => (
                    <div key={id} data-engaged={dragging === id || hoveredHandle === id || focusedHandle === id}>
                      <strong>{id.toUpperCase()}</strong>
                      {[x, y].map((field) => {
                        const axis = field[0].toUpperCase();
                        return (
                          <label key={field}>
                            {axis}
                            <RollValue
                              label={t(label) + " " + axis}
                              field={field}
                              value={draft[field]}
                              onCommit={(value) => applyAndCommitEasing({ ...draftRef.current, [field]: value })}
                            />
                          </label>
                        );
                      })}
                    </div>
                  ))}
                </div>
                <RollDuration
                  key={activeMode}
                  value={activeDuration}
                  onCommit={(duration) => {
                    commitActiveDuration(duration);
                    triggerReplay(duration);
                  }}
                />
              </div>
            </div>
          </CardContent>
        </CollapsibleContent>
      </Card>
    </Collapsible>
  );
}
