import { useId, type ReactNode } from "react";
import { Card, CardHeader } from "@/components/ui/card";

export function SettingsGroup({ title, children }: { title: string; children: ReactNode }) {
  const titleId = useId();
  return (
    <Card role="region" aria-labelledby={titleId} className="min-w-0">
      <CardHeader divided layout="row" className="pt-3 pb-[11px]">
        <h2 id={titleId} className="ui-card-title m-0 font-bold">
          {title}
        </h2>
      </CardHeader>
      {children}
    </Card>
  );
}
