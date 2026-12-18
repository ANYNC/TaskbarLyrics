import { useRef } from "react";

// Controlled dialogs can open from multiple buttons without a Radix Trigger.
export function useDialogFocus(onClose?: (event: Event) => void, onOpen?: (event: Event) => void) {
  const opener = useRef<HTMLElement | null>(null);

  return {
    onOpenAutoFocus(event: Event) {
      const active = document.activeElement;
      opener.current = active instanceof HTMLElement && active !== document.body ? active : null;
      onOpen?.(event);
    },
    onCloseAutoFocus(event: Event) {
      const target = opener.current;
      opener.current = null;
      onClose?.(event);
      if (event.defaultPrevented || !target?.isConnected || target.matches(":disabled")) return;
      target.focus({ preventScroll: true });
      if (document.activeElement === target) event.preventDefault();
    },
  };
}
