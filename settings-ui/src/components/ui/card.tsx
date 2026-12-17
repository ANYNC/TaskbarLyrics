import * as React from "react"
import { cn } from "@/lib/utils"

function Card({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card"
      className={cn(
        "flex flex-col gap-0 overflow-hidden rounded-[var(--radius)] border border-border bg-card py-0 text-card-foreground",
        className
      )}
      {...props}
    />
  )
}

function CardHeader({
  className,
  divided = false,
  layout = "stack",
  ...props
}: React.ComponentProps<"div"> & {
  divided?: boolean
  layout?: "stack" | "row"
}) {
  return (
    <div
      data-slot="card-header"
      className={cn(
        "@container/card-header items-start px-[18px] pt-3.5 pb-[13px]",
        layout === "row"
          ? "flex justify-between gap-[18px]"
          : "grid auto-rows-min grid-rows-[auto_auto] gap-1 has-data-[slot=card-action]:grid-cols-[1fr_auto]",
        divided && "border-b border-border",
        className
      )}
      {...props}
    />
  )
}

function CardTitle({ className, compact = false, ...props }: React.ComponentProps<"div"> & {
  compact?: boolean
}) {
  return (
    <div
      data-slot="card-title"
      className={cn(compact ? "ui-compact-title" : "ui-card-title", "font-bold text-foreground", className)}
      {...props}
    />
  )
}

function CardDescription({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-description"
      className={cn("ui-description text-muted-foreground", className)}
      {...props}
    />
  )
}

function CardAction({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-action"
      className={cn(
        "col-start-2 row-span-2 row-start-1 self-start justify-self-end",
        className
      )}
      {...props}
    />
  )
}

function CardContent({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-content"
      className={cn("px-[18px] py-[14px]", className)}
      {...props}
    />
  )
}

function CardFooter({ className, ...props }: React.ComponentProps<"div">) {
  return (
    <div
      data-slot="card-footer"
      className={cn("flex items-center px-[18px] py-3 [.border-t]:pt-3", className)}
      {...props}
    />
  )
}

export {
  Card,
  CardHeader,
  CardFooter,
  CardTitle,
  CardAction,
  CardDescription,
  CardContent,
}
