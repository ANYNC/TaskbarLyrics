import * as React from "react"
import { cn } from "@/lib/utils"
import { Switch as SwitchPrimitive } from "radix-ui"

function Switch({
  className,
  size = "default",
  ...props
}: React.ComponentProps<typeof SwitchPrimitive.Root> & {
  size?: "sm" | "default"
}) {
  return (
    <SwitchPrimitive.Root
      data-slot="switch"
      data-size={size}
      className={cn(
        "peer group/switch inline-flex shrink-0 items-center rounded-full border transition-[background-color,border-color] duration-150 outline-none focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background disabled:cursor-not-allowed disabled:opacity-50",
        "data-[size=default]:h-[23px] data-[size=default]:w-[42px] data-[size=sm]:h-[20px] data-[size=sm]:w-[34px]",
        "data-[state=checked]:border-primary data-[state=checked]:bg-primary data-[state=unchecked]:border-input data-[state=unchecked]:bg-muted",
        className
      )}
      {...props}
    >
      <SwitchPrimitive.Thumb
        data-slot="switch-thumb"
        className={cn(
          "pointer-events-none block rounded-full bg-background shadow-[0_1px_3px_rgba(0,0,0,0.4)] ring-0 transition-transform duration-150",
          "group-data-[size=default]/switch:size-[17px] group-data-[size=default]/switch:data-[state=unchecked]:translate-x-[2px] group-data-[size=default]/switch:data-[state=checked]:translate-x-[21px]",
          "group-data-[size=sm]/switch:size-[14px] group-data-[size=sm]/switch:data-[state=unchecked]:translate-x-[2px] group-data-[size=sm]/switch:data-[state=checked]:translate-x-[16px]"
        )}
      />
    </SwitchPrimitive.Root>
  )
}

export { Switch }
