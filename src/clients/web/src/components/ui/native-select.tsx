import * as React from "react";
import { ChevronDown } from "lucide-react";
import { cn } from "@/lib/utils";

/**
 * shadcn NativeSelect: a real &lt;select&gt;, keyboard- and test-friendly.
 * «dense» is the 32 px variant for filters in table headers and toolbars.
 */
export function NativeSelect({ className, dense = false, ...props }: React.ComponentProps<"select"> & { dense?: boolean }) {
    return (
        <div className={cn("relative w-full", className)}>
            <select
                data-slot="native-select"
                className={cn(
                    "w-full appearance-none rounded-md border border-input bg-background pr-8 pl-2.5 outline-none focus-visible:border-zinc-500 focus-visible:ring-[3px] focus-visible:ring-ring/35 disabled:opacity-50 aria-invalid:border-destructive",
                    dense ? "h-8 text-[13px]" : "h-9 text-sm",
                )}
                {...props}
            />
            <ChevronDown className={cn("pointer-events-none absolute right-2.5 size-4", "text-muted-foreground", dense ? "top-2" : "top-2.5")} aria-hidden />
        </div>
    );
}
