import { useCallback, useEffect, useLayoutEffect, useRef, useState, type ReactNode } from "react";
import { cn } from "@/lib/utils";

export interface SegmentedOption {
  value: string;
  label: string;
  icon?: ReactNode;
  ariaLabel?: string;
}

interface SegmentedControlProps {
  value: string;
  options: readonly SegmentedOption[];
  onValueChange: (value: string) => void;
  ariaLabel: string;
  disabled?: boolean;
  /** Surface color of the sliding thumb: "card" (default for display controls) or "background" (theme switcher). */
  thumbSurface?: "card" | "background";
  className?: string;
  itemClassName?: string;
}

export function SegmentedControl({
  value,
  options,
  onValueChange,
  ariaLabel,
  disabled = false,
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
      onValueChange(options[nextIdx].value);
    }
  };

  return (
    <div
      ref={containerRef}
      role="radiogroup"
      aria-label={ariaLabel}
      className={cn(
        "relative inline-flex gap-[3px] rounded-[var(--radius-sm)] border border-input bg-muted p-[3px]",
        className
      )}
    >
      {/* Smooth sliding thumb */}
      {indicator.ready && (
        <span
          aria-hidden="true"
          style={{
            width: `${indicator.width}px`,
            transform: `translateX(${indicator.left - 3}px)`,
          }}
          className={cn(
            "pointer-events-none absolute top-[3px] bottom-[3px] left-[3px] rounded-[calc(var(--radius-sm)-2px)] shadow-[0_1px_2px_rgba(0,0,0,0.28)]",
            thumbSurface === "background" ? "bg-background" : "bg-card",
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
            onClick={() => onValueChange(opt.value)}
            onKeyDown={(e) => handleKeyDown(e, idx)}
            className={cn(
              "relative z-10 inline-flex min-h-[30px] items-center justify-center gap-1.5 rounded-[calc(var(--radius-sm)-2px)] px-3 text-[12px] font-semibold whitespace-nowrap transition-colors duration-150 outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring",
              active
                ? cn(
                    "text-foreground",
                    !indicator.ready &&
                      (thumbSurface === "background"
                        ? "bg-background shadow-[0_1px_2px_rgba(0,0,0,0.28)]"
                        : "bg-card shadow-[0_1px_2px_rgba(0,0,0,0.28)]")
                  )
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
