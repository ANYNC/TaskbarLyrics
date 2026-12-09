import { useCallback, useEffect, useState } from "react";
import { t } from "@/lib/i18n";

const SPECIAL_KEYS: Record<string, string> = {
  ArrowLeft: "Left", ArrowUp: "Up", ArrowRight: "Right", ArrowDown: "Down",
  Home: "Home", End: "End", PageUp: "PageUp", PageDown: "PageDown",
  Insert: "Insert", Delete: "Delete", " ": "Space",
};

function parseKey(key: string): string | undefined {
  if (Object.prototype.hasOwnProperty.call(SPECIAL_KEYS, key)) return SPECIAL_KEYS[key];
  return /^(?:[a-z0-9]|F(?:[1-9]|1\d|2[0-4]))$/i.test(key) ? key.toUpperCase() : undefined;
}

export function normalizeTypedHotkey(value: string): string | null {
  if (!value.trim()) return "";
  const parts = value.split("+").map((part) => part.trim().toLowerCase());
  const rawKey = parts.pop();
  if (!rawKey || !parts.length || parts.some((part) => !["ctrl", "control", "alt", "shift"].includes(part))) return null;
  const key = Object.values(SPECIAL_KEYS).find((special) => special.toLowerCase() === rawKey) ?? parseKey(rawKey);
  if (!key) return null;
  return [
    ...(parts.includes("ctrl") || parts.includes("control") ? ["Ctrl"] : []),
    ...(parts.includes("alt") ? ["Alt"] : []),
    ...(parts.includes("shift") ? ["Shift"] : []), key,
  ].join("+");
}

export function useHotkeyRecorder(onCommit: (key: string, binding: string) => void) {
  const [recordingKey, setRecordingKey] = useState<string | null>(null);
  const [recordingHint, setRecordingHint] = useState<string | null>(null);

  const cancelRecording = useCallback(() => {
    setRecordingKey(null);
    setRecordingHint(null);
  }, []);

  const toggleRecording = (key: string) => {
    setRecordingKey((previous) => previous === key ? null : key);
    setRecordingHint(null);
  };

  useEffect(() => {
    if (!recordingKey) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      event.preventDefault();
      event.stopPropagation();
      if (event.key === "Escape") {
        cancelRecording();
        return;
      }
      const modifiers = [event.ctrlKey && "Ctrl", event.altKey && "Alt", event.shiftKey && "Shift"].filter(Boolean);
      if (!modifiers.length && !event.metaKey && ["Backspace", "Delete"].includes(event.key)) {
        cancelRecording();
        onCommit(recordingKey, "");
        return;
      }
      const key = parseKey(event.key);
      if (!key || !modifiers.length || event.metaKey) {
        if (!["Control", "Alt", "Shift", "Meta"].includes(event.key)) setRecordingHint(t("UI_UseCtrlAltOrShift"));
        return;
      }
      cancelRecording();
      onCommit(recordingKey, [...modifiers, key].join("+"));
    };

    window.addEventListener("keydown", handleKeyDown, true);
    window.addEventListener("blur", cancelRecording);
    return () => {
      window.removeEventListener("keydown", handleKeyDown, true);
      window.removeEventListener("blur", cancelRecording);
    };
  }, [cancelRecording, onCommit, recordingKey]);

  return { recordingKey, recordingHint, toggleRecording, cancelRecording };
}
