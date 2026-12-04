import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type PointerEvent as ReactPointerEvent,
} from "react";

export interface DragOverlayGeometry {
  id: string;
  left: number;
  top: number;
  width: number;
  height: number;
}

interface StaticSlot {
  left: number;
  top: number;
  width: number;
  height: number;
  cx: number;
  cy: number;
}

interface PendingDragState {
  id: string;
  pointerId: number;
  startX: number;
  startY: number;
  offsetX: number;
  offsetY: number;
  width: number;
  height: number;
  currentLeft: number;
  currentTop: number;
  activated: boolean;
  container: HTMLElement | null;
  initialScrollLeft: number;
  initialScrollTop: number;
  initialIds: string[];
  slots: StaticSlot[];
}

interface UseSortableFlipOptions<T> {
  items: readonly T[];
  getId: (item: T) => string;
  onCommitOrder: (nextItems: T[], movedItem: T, toIndex: number) => void;
  axis?: "y" | "both";
  enabled?: boolean;
  overlayScale?: number;
}

const ACTIVATION_DISTANCE_PX = 4;
const HYSTERESIS_RATIO = 0.04;
const ITEM_TRANSITION = "transform 200ms cubic-bezier(0.22, 1, 0.36, 1)";

function prefersReducedMotion(): boolean {
  return (
    typeof window !== "undefined" &&
    window.matchMedia?.("(prefers-reduced-motion: reduce)").matches === true
  );
}

export function useSortableFlip<T>({
  items,
  getId,
  onCommitOrder,
  axis = "both",
  enabled = true,
  overlayScale = 1.02,
}: UseSortableFlipOptions<T>) {
  const [activeId, setActiveId] = useState<string | null>(null);
  const [overlay, setOverlay] = useState<DragOverlayGeometry | null>(null);

  const itemRefs = useRef(new Map<string, HTMLElement>());
  const overlayElRef = useRef<HTMLElement | null>(null);
  const activeAnimsRef = useRef(new Map<string, Animation>());
  const previousRectsRef = useRef<Map<string, DOMRect> | null>(null);
  const dragRef = useRef<PendingDragState | null>(null);
  const previewIdsRef = useRef<string[] | null>(null);
  const hasDragTransformsRef = useRef(false);
  const windowListenersCleanupRef = useRef<(() => void) | null>(null);
  const savedBodyStyleRef = useRef<{ userSelect: string; cursor: string } | null>(null);

  const itemsRef = useRef(items);
  itemsRef.current = items;

  const getIdRef = useRef(getId);
  getIdRef.current = getId;

  const onCommitRef = useRef(onCommitOrder);
  onCommitRef.current = onCommitOrder;

  const axisRef = useRef(axis);
  axisRef.current = axis;

  const enabledRef = useRef(enabled);
  enabledRef.current = enabled;

  const overlayScaleRef = useRef(overlayScale);
  overlayScaleRef.current = overlayScale;

  const setItemRef = useCallback((id: string) => {
    return (node: HTMLElement | null) => {
      if (node) {
        itemRefs.current.set(id, node);
      } else {
        itemRefs.current.delete(id);
      }
    };
  }, []);

  const setOverlayRef = useCallback((node: HTMLElement | null) => {
    overlayElRef.current = node;
    const drag = dragRef.current;
    if (node && drag?.activated) {
      node.style.transform = `translate3d(${drag.currentLeft}px, ${drag.currentTop}px, 0) scale(${overlayScaleRef.current})`;
    }
  }, []);

  const clearDragTransformsNow = useCallback(() => {
    hasDragTransformsRef.current = false;
    itemRefs.current.forEach((el) => {
      el.style.transition = "";
      el.style.transform = "";
      el.style.willChange = "";
    });
  }, []);

  const restoreBodyDragStyle = useCallback(() => {
    if (!savedBodyStyleRef.current || typeof document === "undefined") return;
    document.body.style.userSelect = savedBodyStyleRef.current.userSelect;
    document.body.style.cursor = savedBodyStyleRef.current.cursor;
    savedBodyStyleRef.current = null;
  }, []);

  const detachWindowListeners = useCallback(() => {
    windowListenersCleanupRef.current?.();
    windowListenersCleanupRef.current = null;
  }, []);

  const captureRects = useCallback(() => {
    if (prefersReducedMotion()) {
      previousRectsRef.current = null;
      return;
    }
    const map = new Map<string, DOMRect>();
    itemRefs.current.forEach((el, id) => {
      map.set(id, el.getBoundingClientRect());
    });
    previousRectsRef.current = map;
  }, []);

  const orderKey = items.map((item) => getId(item)).join("\u0000");

  // Clear inline drag transforms atomically right after React commits the new DOM order,
  // and run FLIP animations for discrete (keyboard) reorders.
  useLayoutEffect(() => {
    if (!activeId && hasDragTransformsRef.current) {
      clearDragTransformsNow();
    }

    const prevRects = previousRectsRef.current;
    previousRectsRef.current = null;
    if (!prevRects || prefersReducedMotion()) return;

    itemRefs.current.forEach((el, id) => {
      if (typeof el.animate !== "function") return;
      const prev = prevRects.get(id);
      if (!prev) return;

      const running = activeAnimsRef.current.get(id);
      if (running) {
        running.cancel();
        activeAnimsRef.current.delete(id);
      }

      const next = el.getBoundingClientRect();
      const dx = prev.left - next.left;
      const dy = prev.top - next.top;
      if (Math.abs(dx) < 0.5 && Math.abs(dy) < 0.5) return;

      const anim = el.animate(
        [
          { transform: `translate3d(${dx}px, ${dy}px, 0)` },
          { transform: "translate3d(0, 0, 0)" },
        ],
        {
          duration: 210,
          easing: "cubic-bezier(0.22, 1, 0.36, 1)",
        }
      );
      activeAnimsRef.current.set(id, anim);
      const cleanup = () => {
        if (activeAnimsRef.current.get(id) === anim) {
          activeAnimsRef.current.delete(id);
        }
      };
      anim.onfinish = cleanup;
      anim.oncancel = cleanup;
    });
  }, [activeId, orderKey, clearDragTransformsNow]);

  const applyDragTransforms = useCallback((drag: PendingDragState, nextIds: string[]) => {
    const reduced = prefersReducedMotion();
    const indexById = new Map<string, number>();
    for (let i = 0; i < nextIds.length; i++) {
      indexById.set(nextIds[i], i);
    }

    for (let origIdx = 0; origIdx < drag.initialIds.length; origIdx++) {
      const id = drag.initialIds[origIdx];
      const el = itemRefs.current.get(id);
      const origSlot = drag.slots[origIdx];
      const visualIdx = indexById.get(id);
      if (!el || !origSlot || visualIdx === undefined) continue;

      const targetSlot = drag.slots[visualIdx];
      if (!targetSlot) continue;

      const dx = targetSlot.left - origSlot.left;
      const dy = targetSlot.top - origSlot.top;
      el.style.willChange = "transform";
      el.style.transition = reduced ? "none" : ITEM_TRANSITION;
      el.style.transform =
        Math.abs(dx) < 0.5 && Math.abs(dy) < 0.5 ? "" : `translate3d(${dx}px, ${dy}px, 0)`;
    }
  }, []);

  const cancelDrag = useCallback(() => {
    detachWindowListeners();
    restoreBodyDragStyle();
    const hadDrag = dragRef.current !== null || previewIdsRef.current !== null;
    dragRef.current = null;
    previewIdsRef.current = null;
    if (hasDragTransformsRef.current) {
      clearDragTransformsNow();
    }
    if (hadDrag) {
      setActiveId(null);
      setOverlay(null);
    }
  }, [clearDragTransformsNow, detachWindowListeners, restoreBodyDragStyle]);

  // Cancel any active drag immediately when disabled (e.g. Sheet closed)
  useEffect(() => {
    if (!enabled) {
      cancelDrag();
    }
  }, [enabled, cancelDrag]);

  // Cancel active drag if external state replaces the list while dragging
  useEffect(() => {
    if (dragRef.current?.activated) {
      cancelDrag();
    }
  }, [orderKey, cancelDrag]);

  // Guarantee zero leaked window listeners or body styles on unmount
  useEffect(() => {
    return () => {
      detachWindowListeners();
      restoreBodyDragStyle();
      dragRef.current = null;
      previewIdsRef.current = null;
      clearDragTransformsNow();
    };
  }, [clearDragTransformsNow, detachWindowListeners, restoreBodyDragStyle]);

  const computeTargetIndex = useCallback(
    (drag: PendingDragState, currentIds: string[], centerX: number, centerY: number): number => {
      const currentIdx = currentIds.indexOf(drag.id);
      if (currentIdx < 0 || drag.slots.length !== currentIds.length) return -1;

      const measureDistance = (slot: StaticSlot): number => {
        const dy = Math.abs(centerY - slot.cy) / Math.max(slot.height, 1);
        if (axisRef.current === "y") return dy;
        const dx = Math.abs(centerX - slot.cx) / Math.max(slot.width, 1);
        return Math.hypot(dx, dy);
      };

      let bestIdx = currentIdx;
      let bestDist = Infinity;
      for (let i = 0; i < drag.slots.length; i++) {
        const dist = measureDistance(drag.slots[i]);
        if (dist < bestDist) {
          bestDist = dist;
          bestIdx = i;
        }
      }

      if (bestIdx === currentIdx) return currentIdx;
      const currentDist = measureDistance(drag.slots[currentIdx]);
      return bestDist + HYSTERESIS_RATIO < currentDist ? bestIdx : currentIdx;
    },
    []
  );

  const finishDrag = useCallback(() => {
    const drag = dragRef.current;
    detachWindowListeners();
    restoreBodyDragStyle();
    dragRef.current = null;

    if (!drag || !drag.activated) {
      previewIdsRef.current = null;
      return;
    }

    const finalIds = previewIdsRef.current;
    previewIdsRef.current = null;

    const originalIds = itemsRef.current.map((item) => getIdRef.current(item));
    const changed =
      finalIds !== null &&
      finalIds.length === originalIds.length &&
      finalIds.some((id, idx) => id !== originalIds[idx]);

    setActiveId(null);
    setOverlay(null);

    if (!changed || !finalIds) {
      clearDragTransformsNow();
      return;
    }

    const byId = new Map(itemsRef.current.map((item) => [getIdRef.current(item), item]));
    const nextItems = finalIds.map((id) => byId.get(id)).filter((x): x is T => Boolean(x));
    const movedItem = byId.get(drag.id);
    const toIndex = finalIds.indexOf(drag.id);
    if (movedItem && toIndex >= 0) {
      onCommitRef.current(nextItems, movedItem, toIndex);
    } else {
      clearDragTransformsNow();
    }
  }, [clearDragTransformsNow, detachWindowListeners, restoreBodyDragStyle]);

  const handlePointerDown = useCallback(
    (id: string, event: ReactPointerEvent<HTMLElement>) => {
      if (!enabledRef.current || event.button !== 0) return;
      const itemEl = itemRefs.current.get(id);
      if (!itemEl) return;

      cancelDrag();

      const rect = itemEl.getBoundingClientRect();
      const container = itemEl.parentElement;
      dragRef.current = {
        id,
        pointerId: event.pointerId,
        startX: event.clientX,
        startY: event.clientY,
        offsetX: event.clientX - rect.left,
        offsetY: event.clientY - rect.top,
        width: rect.width,
        height: rect.height,
        currentLeft: rect.left,
        currentTop: rect.top,
        activated: false,
        container,
        initialScrollLeft: container?.scrollLeft ?? 0,
        initialScrollTop: container?.scrollTop ?? 0,
        initialIds: [],
        slots: [],
      };

      const onWindowPointerMove = (moveEvent: PointerEvent) => {
        const drag = dragRef.current;
        if (!drag || drag.pointerId !== moveEvent.pointerId) return;
        if (!enabledRef.current) {
          cancelDrag();
          return;
        }

        const movedX = moveEvent.clientX - drag.startX;
        const movedY = moveEvent.clientY - drag.startY;
        const nextLeft =
          axisRef.current === "y" ? drag.startX - drag.offsetX : moveEvent.clientX - drag.offsetX;
        const nextTop = moveEvent.clientY - drag.offsetY;
        drag.currentLeft = nextLeft;
        drag.currentTop = nextTop;

        if (!drag.activated) {
          if (Math.hypot(movedX, movedY) < ACTIVATION_DISTANCE_PX) return;
          drag.activated = true;
          hasDragTransformsRef.current = true;

          // Cancel any running keyboard FLIP animations before snapshotting static slots
          activeAnimsRef.current.forEach((anim) => anim.cancel());
          activeAnimsRef.current.clear();

          const initialIds = itemsRef.current.map((item) => getIdRef.current(item));
          drag.initialIds = initialIds;
          drag.slots = initialIds.map((itemId) => {
            const el = itemRefs.current.get(itemId);
            if (!el) return { left: 0, top: 0, width: 0, height: 0, cx: 0, cy: 0 };
            const r = el.getBoundingClientRect();
            return {
              left: r.left,
              top: r.top,
              width: r.width,
              height: r.height,
              cx: r.left + r.width / 2,
              cy: r.top + r.height / 2,
            };
          });
          drag.initialScrollLeft = drag.container?.scrollLeft ?? 0;
          drag.initialScrollTop = drag.container?.scrollTop ?? 0;
          previewIdsRef.current = initialIds;

          if (typeof document !== "undefined") {
            savedBodyStyleRef.current = {
              userSelect: document.body.style.userSelect,
              cursor: document.body.style.cursor,
            };
            document.body.style.userSelect = "none";
            document.body.style.cursor = "grabbing";
          }

          setActiveId(drag.id);
          setOverlay({
            id: drag.id,
            left: nextLeft,
            top: nextTop,
            width: drag.width,
            height: drag.height,
          });
          applyDragTransforms(drag, initialIds);
        }

        // Update floating overlay position directly on the DOM (zero React re-renders per frame)
        if (overlayElRef.current) {
          overlayElRef.current.style.transform = `translate3d(${nextLeft}px, ${nextTop}px, 0) scale(${overlayScaleRef.current})`;
        }

        const currentIds = previewIdsRef.current;
        if (!currentIds || drag.slots.length !== currentIds.length) return;

        const scrollDx = (drag.container?.scrollLeft ?? 0) - drag.initialScrollLeft;
        const scrollDy = (drag.container?.scrollTop ?? 0) - drag.initialScrollTop;
        const centerX = nextLeft + drag.width / 2 + scrollDx;
        const centerY = nextTop + drag.height / 2 + scrollDy;

        const targetIndex = computeTargetIndex(drag, currentIds, centerX, centerY);
        if (targetIndex < 0) return;

        const fromIdx = currentIds.indexOf(drag.id);
        if (fromIdx < 0 || fromIdx === targetIndex) return;

        const nextIds = [...currentIds];
        const [moved] = nextIds.splice(fromIdx, 1);
        nextIds.splice(targetIndex, 0, moved);
        previewIdsRef.current = nextIds;
        applyDragTransforms(drag, nextIds);
      };

      const onWindowPointerUp = (upEvent: PointerEvent) => {
        const drag = dragRef.current;
        if (!drag || drag.pointerId !== upEvent.pointerId) return;
        finishDrag();
      };

      const onWindowPointerCancel = (cancelEvent: PointerEvent) => {
        const drag = dragRef.current;
        if (!drag || drag.pointerId !== cancelEvent.pointerId) return;
        cancelDrag();
      };

      const onWindowBlur = () => {
        cancelDrag();
      };

      const onVisibilityChange = () => {
        if (document.hidden) {
          cancelDrag();
        }
      };

      const onWindowKeyDown = (keyEvent: KeyboardEvent) => {
        if (keyEvent.key !== "Escape") return;
        if (!dragRef.current?.activated) return;
        keyEvent.preventDefault();
        keyEvent.stopPropagation();
        cancelDrag();
      };

      window.addEventListener("pointermove", onWindowPointerMove);
      window.addEventListener("pointerup", onWindowPointerUp);
      window.addEventListener("pointercancel", onWindowPointerCancel);
      window.addEventListener("blur", onWindowBlur);
      document.addEventListener("visibilitychange", onVisibilityChange);
      window.addEventListener("keydown", onWindowKeyDown, true);

      windowListenersCleanupRef.current = () => {
        window.removeEventListener("pointermove", onWindowPointerMove);
        window.removeEventListener("pointerup", onWindowPointerUp);
        window.removeEventListener("pointercancel", onWindowPointerCancel);
        window.removeEventListener("blur", onWindowBlur);
        document.removeEventListener("visibilitychange", onVisibilityChange);
        window.removeEventListener("keydown", onWindowKeyDown, true);
      };
    },
    [applyDragTransforms, cancelDrag, computeTargetIndex, finishDrag]
  );

  const reorderByIndex = useCallback(
    (fromIndex: number, toIndex: number) => {
      const current = itemsRef.current;
      if (
        fromIndex === toIndex ||
        fromIndex < 0 ||
        toIndex < 0 ||
        fromIndex >= current.length ||
        toIndex >= current.length
      ) {
        return;
      }
      captureRects();
      const next = [...current];
      const [moved] = next.splice(fromIndex, 1);
      next.splice(toIndex, 0, moved);
      onCommitRef.current(next, moved, toIndex);
    },
    [captureRects]
  );

  return {
    displayItems: items,
    activeId: enabled ? activeId : null,
    overlay: enabled ? overlay : null,
    setItemRef,
    setOverlayRef,
    handlePointerDown,
    cancelDrag,
    reorderByIndex,
  };
}
