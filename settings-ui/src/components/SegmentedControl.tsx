import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from "react";
import { cn } from "@/lib/utils";

export interface SegmentedOption {
  value: string;
  label: string;
  icon?: ReactNode;
  ariaLabel?: string;
  dataAttributes?: Record<string, string>;
}

interface SegmentedControlProps {
  value: string;
  options: readonly SegmentedOption[];
  onValueChange: (value: string, source: "pointer" | "keyboard") => void;
  ariaLabel: string;
  disabled?: boolean;
  /** Size variant: "default" for primary controls, "sm" for compact inline switches. */
  size?: "default" | "sm";
  /** Track background style: "muted" (default) or "seg" (compact recessed track inside cards). */
  trackVariant?: "muted" | "seg";
  /** Surface color of the sliding thumb: "card" (default), "background", or "active". */
  thumbSurface?: "card" | "background" | "active";
  className?: string;
  itemClassName?: string;
}

export function SegmentedControl({
  value,
  options,
  onValueChange,
  ariaLabel,
  disabled = false,
  size = "default",
  trackVariant = "muted",
  thumbSurface = "card",
  className,
  itemClassName,
}: SegmentedControlProps) {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const buttonRefs = useRef<Array<HTMLButtonElement | null>>([]);
  const hasAnimatedRef = useRef(false);
  const [indicator, setIndicator] = useState<{ left: number; width: number; ready: boolean }>({
    left: 0,
    width: 0,
    ready: false,
  });

  const isSm = size === "sm";
  const trackPadding = isSm ? 2 : 3;

  const activeIndex = Math.max(
    0,
    options.findIndex((opt) => opt.value === value)
  );

  const measure = useCallback(() => {
    const activeBtn = buttonRefs.current[activeIndex];
    if (!activeBtn) return;
    const left = activeBtn.offsetLeft;
    const width = activeBtn.offsetWidth;
    if (width <= 0) return;
    setIndicator((prev) => {
      if (prev.ready && prev.left === left && prev.width === width) return prev;
      return { left, width, ready: true };
    });
  }, [activeIndex]);

  useLayoutEffect(() => {
    measure();
    if (!hasAnimatedRef.current) {
      const id = requestAnimationFrame(() => {
        hasAnimatedRef.current = true;
      });
      return () => cancelAnimationFrame(id);
    }
  }, [measure, options.length]);

  useEffect(() => {
    const container = containerRef.current;
    if (!container || typeof ResizeObserver === "undefined") return;
    const observer = new ResizeObserver(measure);
    observer.observe(container);
    return () => observer.disconnect();
  }, [measure]);

  const handleKeyDown = (event: React.KeyboardEvent, idx: number) => {
    if (disabled) return;
    if (!["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End"].includes(event.key)) {
      return;
    }
    event.preventDefault();
    const len = options.length;
    const nextIdx =
      event.key === "Home"
        ? 0
        : event.key === "End"
          ? len - 1
          : (idx + (event.key === "ArrowRight" || event.key === "ArrowDown" ? 1 : -1) + len) % len;
    buttonRefs.current[nextIdx]?.focus({ preventScroll: true });
    if (options[nextIdx].value !== value) {
      onValueChange(options[nextIdx].value, "keyboard");
    }
  };

  const thumbBgClass =
    thumbSurface === "background"
      ? "bg-background"
      : thumbSurface === "active"
        ? "border border-input bg-seg-active"
        : "bg-card";

  return (
    <div
      ref={containerRef}
      role="radiogroup"
      aria-label={ariaLabel}
      className={cn(
        "relative inline-flex rounded-[var(--radius-sm)] border",
        isSm ? "gap-0.5 p-0.5" : "gap-[3px] p-[3px]",
        trackVariant === "seg" ? "border-border bg-seg-track" : "border-input bg-muted",
        className
      )}
    >
      {/* Smooth sliding thumb */}
      {indicator.ready && (
        <span
          aria-hidden="true"
          style={{
            width: `${indicator.width}px`,
            transform: `translateX(${indicator.left - trackPadding}px)`,
          }}
          className={cn(
            "pointer-events-none absolute rounded-[calc(var(--radius-sm)-2px)] shadow-[0_1px_2px_rgba(0,0,0,0.28)]",
            isSm ? "top-0.5 bottom-0.5 left-0.5" : "top-[3px] bottom-[3px] left-[3px]",
            thumbBgClass,
            hasAnimatedRef.current &&
              "transition-[transform,width] duration-200 ease-[cubic-bezier(0.22,1,0.36,1)]"
          )}
        />
      )}

      {options.map((opt, idx) => {
        const active = opt.value === value;
        return (
          <button
            key={opt.value}
            ref={(el) => {
              buttonRefs.current[idx] = el;
            }}
            type="button"
            role="radio"
            aria-checked={active}
            aria-label={opt.ariaLabel}
            tabIndex={active ? 0 : -1}
            disabled={disabled}
            onClick={(event) => onValueChange(opt.value, event.detail ? "pointer" : "keyboard")}
            onKeyDown={(e) => handleKeyDown(e, idx)}
            {...(opt.dataAttributes ?? {})}
            className={cn(
              "relative z-10 inline-flex items-center justify-center rounded-[calc(var(--radius-sm)-2px)] font-semibold whitespace-nowrap transition-colors duration-150 outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
              isSm ? "min-h-[26px] gap-1 px-2 text-xs" : "min-h-[30px] gap-1.5 px-3 text-[12px]",
              active
                ? cn("text-foreground", !indicator.ready && cn(thumbBgClass, "shadow-[0_1px_2px_rgba(0,0,0,0.28)]"))
                : "text-muted-foreground hover:text-foreground",
              itemClassName
            )}
          >
            {opt.icon}
            <span>{opt.label}</span>
          </button>
        );
      })}
    </div>
  );
}
