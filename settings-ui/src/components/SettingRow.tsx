import type { ReactNode } from "react";
import { cn } from "@/lib/utils";

export function SettingRow({
  id,
  wideControl = false,
  children,
}: {
  id?: string;
  wideControl?: boolean;
  children: ReactNode;
}) {
  return (
    <div
      id={id}
      className={cn(
        "grid min-h-[58px] items-center gap-6 border-b border-border px-[18px] py-2.5 last:border-b-0",
        wideControl
          ? "grid-cols-1 gap-y-2 @min-[520px]:grid-cols-[minmax(0,1fr)_300px]"
          : "grid-cols-[minmax(0,1fr)_auto]"
      )}
    >
      {children}
    </div>
  );
}
