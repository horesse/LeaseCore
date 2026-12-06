import type { ComponentProps } from "react";
import { cn } from "@/lib/utils";

export function Label({ className, ...props }: ComponentProps<"label">) {
    return <label className={cn("text-[13px] leading-5 font-medium text-zinc-700", className)} {...props} />;
}
