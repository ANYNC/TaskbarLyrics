import { useId, type ReactNode } from "react";
import { Card, CardHeader } from "@/components/ui/card";

export function SettingsGroup({ title, children }: { title: string; children: ReactNode }) {
  const titleId = useId();
  return (
    <Card role="region" aria-labelledby={titleId} className="min-w-0">
      <CardHeader divided layout="row" className="py-3">
        <h2 id={titleId} className="m-0 text-[14px] leading-snug font-bold">
          {title}
        </h2>
      </CardHeader>
      {children}
    </Card>
  );
}
