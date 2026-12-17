import { useEffect, useState, type ChangeEvent, type KeyboardEvent as ReactKeyboardEvent } from "react";

interface NumberDraftOptions {
  value: number;
  min: number;
  max: number;
  onCommit: (value: number) => void;
  onPreview?: (value: number, restoring: boolean) => void;
  normalize?: (value: number) => number;
  displayValue?: number;
}

// Radix dismisses the parent layer on capture, before the input sees Escape.
export function keepOpenWhileEditingNumber(event: KeyboardEvent) {
  if (event.target instanceof HTMLInputElement && event.target.dataset.numberEditing) {
    event.preventDefault();
  }
}

// Preserve the pre-edit value even when live previews change the controlled value.
export function useNumberDraft({
  value, min, max, onCommit, onPreview, normalize, displayValue = value,
}: NumberDraftOptions) {
  const [edit, setEdit] = useState<{ raw: string; original: number; previewed: boolean } | null>(null);
  const live = !!onPreview;

  useEffect(() => {
    if (!live) setEdit(null);
  }, [value, live]);

  function onChange(event: ChangeEvent<HTMLInputElement>) {
    const { value: raw, valueAsNumber } = event.currentTarget;
    const preview = onPreview && valueAsNumber >= min && valueAsNumber <= max;
    setEdit({
      raw,
      original: edit?.original ?? value,
      previewed: !!preview || !!edit?.previewed,
    });
    if (preview) onPreview(valueAsNumber, false);
  }

  function finish(cancel: boolean) {
    if (!edit) return;
    setEdit(null);
    const parsed = Number(edit.raw);
    if (cancel || !edit.raw.trim() || !Number.isFinite(parsed)) {
      if (edit.previewed) onPreview?.(edit.original, true);
      return;
    }
    const bounded = Math.min(max, Math.max(min, parsed));
    const next = normalize ? normalize(bounded) : bounded;
    if (next !== edit.original) onCommit(next);
    else if (edit.previewed) onPreview?.(edit.original, true);
  }

  function onKeyDown(event: ReactKeyboardEvent<HTMLInputElement>) {
    if (event.nativeEvent.isComposing || !edit) return;
    if (event.key === "Escape" || event.key === "Enter") {
      event.preventDefault();
      event.stopPropagation();
      finish(event.key === "Escape");
    }
  }

  return {
    "data-number-editing": edit ? "true" : undefined,
    value: edit?.raw ?? String(displayValue),
    onChange,
    onBlur: () => finish(false),
    onKeyDown,
  };
}
