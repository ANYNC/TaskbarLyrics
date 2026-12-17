import { useCallback, useEffect, useRef, useState, type CSSProperties } from "react";
import { keepOpenWhileEditingNumber, useNumberDraft } from "@/hooks/useNumberDraft";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { t } from "@/lib/i18n";
import { cn } from "@/lib/utils";

const PRESET_COLORS = [
  "#FFFFFF",
  "#A1A1AA",
  "#18181B",
  "#EF4444",
  "#F97316",
  "#EAB308",
  "#22C55E",
  "#06B6D4",
  "#3B82F6",
  "#A855F7",
];

export function fromArgb(color: unknown): string {
  if (typeof color !== "string") return "#FFFFFF";
  const normalized = color.trim().toUpperCase();
  if (/^#[0-9A-F]{8}$/.test(normalized)) return `#${normalized.slice(3)}`;
  return /^#[0-9A-F]{6}$/.test(normalized) ? normalized : "#FFFFFF";
}

export function toArgb(color: string): string {
  const normalized = fromArgb(color);
  return `#FF${normalized.slice(1)}`;
}

function hexToRgb(hex: string) {
  const value = hex.replace("#", "");
  return {
    r: parseInt(value.slice(0, 2), 16),
    g: parseInt(value.slice(2, 4), 16),
    b: parseInt(value.slice(4, 6), 16),
  };
}

function rgbToHex({ r, g, b }: { r: number; g: number; b: number }): string {
  return `#${[r, g, b]
    .map((v) => Math.max(0, Math.min(255, Math.round(v))).toString(16).padStart(2, "0"))
    .join("")}`.toUpperCase();
}

function rgbToHsv({ r, g, b }: { r: number; g: number; b: number }) {
  const rn = r / 255;
  const gn = g / 255;
  const bn = b / 255;
  const max = Math.max(rn, gn, bn);
  const min = Math.min(rn, gn, bn);
  const delta = max - min;
  let h = 0;
  if (delta) {
    h =
      max === rn
        ? 60 * (((gn - bn) / delta) % 6)
        : max === gn
          ? 60 * ((bn - rn) / delta + 2)
          : 60 * ((rn - gn) / delta + 4);
  }
  return { h: (h + 360) % 360, s: max ? delta / max : 0, v: max };
}

function hsvToRgb({ h, s, v }: { h: number; s: number; v: number }) {
  const c = v * s;
  const x = c * (1 - Math.abs(((h / 60) % 2) - 1));
  const m = v - c;
  const [r, g, b] =
    h < 60
      ? [c, x, 0]
      : h < 120
        ? [x, c, 0]
        : h < 180
          ? [0, c, x]
          : h < 240
            ? [0, x, c]
            : h < 300
              ? [x, 0, c]
              : [c, 0, x];
  return { r: (r + m) * 255, g: (g + m) * 255, b: (b + m) * 255 };
}

interface ColorPickerPopoverProps {
  color: string;
  onApply: (hex: string) => void;
  disabled?: boolean;
  displayLabel?: string;
  swatchStyle?: CSSProperties;
  triggerClassName?: string;
}

export function ColorPickerPopover({
  color,
  onApply,
  disabled = false,
  displayLabel,
  swatchStyle,
  triggerClassName,
}: ColorPickerPopoverProps) {
  const [open, setOpen] = useState(false);
  const [hsv, setHsv] = useState(() => rgbToHsv(hexToRgb(fromArgb(color))));
  const [hexInput, setHexInput] = useState(() => fromArgb(color));
  const [hexValid, setHexValid] = useState(true);

  const areaRef = useRef<HTMLDivElement | null>(null);
  const draggingRef = useRef(false);

  const syncFromHex = useCallback((hex: string) => {
    const clean = fromArgb(hex);
    setHsv(rgbToHsv(hexToRgb(clean)));
    setHexInput(clean);
    setHexValid(true);
  }, []);

  useEffect(() => {
    if (disabled && open) {
      setOpen(false);
    }
  }, [disabled, open]);

  useEffect(() => {
    if (open) {
      syncFromHex(color);
    }
  }, [open, color, syncFromHex]);

  const updateHsv = useCallback((next: { h: number; s: number; v: number }) => {
    setHsv(next);
    const nextHex = rgbToHex(hsvToRgb(next));
    setHexInput(nextHex);
    setHexValid(true);
  }, []);

  const updateFromPointer = useCallback(
    (clientX: number, clientY: number) => {
      const rect = areaRef.current?.getBoundingClientRect();
      if (!rect || rect.width <= 0 || rect.height <= 0) return;
      const s = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width));
      const v = 1 - Math.max(0, Math.min(1, (clientY - rect.top) / rect.height));
      updateHsv({ h: hsv.h, s, v });
    },
    [hsv.h, updateHsv]
  );

  const setHue = (h: number) => updateHsv({ ...hsv, h });
  const hueInput = useNumberDraft({
    value: hsv.h,
    displayValue: Math.round(hsv.h),
    min: 0,
    max: 360,
    onPreview: setHue,
    onCommit: setHue,
  });
  const currentHex = rgbToHex(hsvToRgb(hsv));
  const normalizedColor = fromArgb(color);
  const triggerText = displayLabel ?? normalizedColor;

  return (
    <Popover open={!disabled && open} onOpenChange={(next) => !disabled && setOpen(next)}>
      <PopoverTrigger asChild>
        <Button
          type="button"
          variant="outline"
          size="sm"
          disabled={disabled}
          aria-label={t("UI_OpenCustomColorPicker")}
          className={cn(
            "h-9 w-full justify-start gap-2 rounded-[var(--radius-sm)] border-input bg-secondary px-2.5 text-[12px] font-medium text-foreground shadow-none hover:bg-surface-hover disabled:border-border disabled:bg-muted disabled:text-muted-foreground disabled:opacity-60",
            triggerClassName
          )}
        >
          <span
            className="size-4 shrink-0 rounded-[4px] border border-white/25 shadow-[inset_0_0_0_1px_rgba(0,0,0,0.18)]"
            style={swatchStyle ?? { backgroundColor: normalizedColor }}
          />
          <span className={cn("truncate", !displayLabel && "font-mono uppercase")}>
            {triggerText}
          </span>
        </Button>
      </PopoverTrigger>

      <PopoverContent
        align="end"
        onEscapeKeyDown={keepOpenWhileEditingNumber}
        className="flex w-[272px] flex-col gap-3 p-3.5"
        aria-label={t("UI_ChooseCustomColor")}
      >
        {/* 2D Saturation / Brightness Canvas */}
        <div
          ref={areaRef}
          onPointerDown={(e) => {
            draggingRef.current = true;
            e.currentTarget.setPointerCapture(e.pointerId);
            updateFromPointer(e.clientX, e.clientY);
          }}
          onPointerMove={(e) => {
            if (draggingRef.current) updateFromPointer(e.clientX, e.clientY);
          }}
          onPointerUp={(e) => {
            draggingRef.current = false;
            if (e.currentTarget.hasPointerCapture(e.pointerId)) {
              e.currentTarget.releasePointerCapture(e.pointerId);
            }
          }}
          className="relative h-36 w-full cursor-crosshair touch-none overflow-hidden rounded-[var(--radius-sm)]"
          style={{
            backgroundColor: `hsl(${Math.round(hsv.h)} 100% 50%)`,
            backgroundImage:
              "linear-gradient(to top, #000, transparent), linear-gradient(to right, #fff, transparent)",
          }}
        >
          <div
            aria-hidden="true"
            className="pointer-events-none absolute inset-0 rounded-[var(--radius-sm)] ring-1 ring-inset ring-border"
          />
          <span
            className="pointer-events-none absolute size-3.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-white shadow-[0_0_0_1px_rgba(0,0,0,0.45)]"
            style={{
              left: `${hsv.s * 100}%`,
              top: `${(1 - hsv.v) * 100}%`,
              backgroundColor: currentHex,
            }}
          />
        </div>

        {/* Accessible Saturation & Brightness sliders */}
        <div className="grid grid-cols-2 gap-2" aria-label={t("UI_ColorSaturationAndBrightness")}>
          <label className="flex flex-col gap-1 text-[11px] text-muted-foreground">
            <span>{t("UI_Saturation")}</span>
            <input
              type="range"
              min={0}
              max={100}
              step={1}
              value={Math.round(hsv.s * 100)}
              onChange={(e) => updateHsv({ ...hsv, s: Number(e.target.value) / 100 })}
              aria-label={t("UI_ColorSaturation")}
              className="h-2 w-full cursor-pointer accent-primary"
            />
          </label>
          <label className="flex flex-col gap-1 text-[11px] text-muted-foreground">
            <span>{t("UI_Brightness_4")}</span>
            <input
              type="range"
              min={0}
              max={100}
              step={1}
              value={Math.round(hsv.v * 100)}
              onChange={(e) => updateHsv({ ...hsv, v: Number(e.target.value) / 100 })}
              aria-label={t("UI_ColorBrightness")}
              className="h-2 w-full cursor-pointer accent-primary"
            />
          </label>
        </div>

        {/* Hue Rainbow Slider + Degree Input */}
        <div className="flex items-center gap-2">
          <input
            type="range"
            min={0}
            max={360}
            step={1}
            value={Math.round(hsv.h)}
            onChange={(e) => updateHsv({ ...hsv, h: Number(e.target.value) })}
            aria-label={t("UI_HueSlider")}
            className="h-2.5 flex-1 cursor-pointer appearance-none rounded-full"
            style={{
              background:
                "linear-gradient(to right, #ff0000 0%, #ffff00 17%, #00ff00 33%, #00ffff 50%, #0000ff 67%, #ff00ff 83%, #ff0000 100%)",
            }}
          />
          <label className="inline-flex h-7 items-center rounded-[var(--radius-sm)] border border-border bg-muted/30 px-1.5 text-xs">
            <input
              type="number"
              min={0}
              max={360}
              step={1}
              {...hueInput}
              aria-label={t("UI_HueValue")}
              className="w-9 bg-transparent text-right font-mono text-xs outline-none"
            />
            <span className="ml-0.5 text-muted-foreground">°</span>
          </label>
        </div>

        {/* Preset Swatches */}
        <div className="grid grid-cols-10 gap-1.5" aria-label={t("UI_PresetColors")}>
          {PRESET_COLORS.map((preset) => (
            <button
              key={preset}
              type="button"
              onClick={() => syncFromHex(preset)}
              aria-label={`${t("UI_Select_16")} ${preset}`}
              className={cn(
                "size-5 rounded-full border border-border/80 transition-transform hover:scale-110 focus-visible:ring-2 focus-visible:ring-ring",
                currentHex === preset && "ring-2 ring-primary ring-offset-1 ring-offset-popover"
              )}
              style={{ backgroundColor: preset }}
            />
          ))}
        </div>

        {/* Hex Draft Input */}
        <div className="flex flex-col gap-1">
          <div className="flex items-center gap-2">
            <span
              className="size-8 shrink-0 rounded-[var(--radius-sm)] border border-border shadow-2xs"
              style={{ backgroundColor: currentHex }}
            />
            <Input
              value={hexInput}
              maxLength={7}
              spellCheck={false}
              aria-label={t("UI_HexColorValue")}
              aria-invalid={!hexValid}
              onChange={(e) => {
                const val = e.target.value;
                setHexInput(val);
                const valid = /^#[0-9a-f]{6}$/i.test(val);
                setHexValid(valid);
                if (valid) {
                  setHsv(rgbToHsv(hexToRgb(val)));
                }
              }}
              className={cn(
                "h-8 font-mono text-xs uppercase",
                !hexValid && "border-destructive focus-visible:ring-destructive"
              )}
            />
          </div>
          {!hexValid ? (
            <small className="text-[11px] text-destructive">
              {t("UI_EnterAColorSuchAsFFFFFF")}
            </small>
          ) : null}
        </div>

        {/* Actions */}
        <div className="flex items-center justify-end gap-1.5 pt-1">
          <Button type="button" variant="ghost" size="sm" onClick={() => setOpen(false)}>
            {t("UI_Cancel")}
          </Button>
          <Button
            type="button"
            size="sm"
            onClick={() => {
              if (!/^#[0-9a-f]{6}$/i.test(hexInput)) {
                setHexValid(false);
                return;
              }
              onApply(hexInput.toUpperCase());
              setOpen(false);
            }}
          >
            {t("UI_Apply")}
          </Button>
        </div>
      </PopoverContent>
    </Popover>
  );
}
