import * as React from "react";
import { cn } from "@/lib/utils";

export function Textarea({ className, ...props }: React.ComponentProps<"textarea">) {
    return (
        <textarea
            data-slot="textarea"
            className={cn(
                "flex min-h-16 w-full rounded-md border border-input bg-background px-3 py-2 text-sm outline-none placeholder:text-muted-foreground",
                "focus-visible:border-zinc-500 focus-visible:ring-[3px] focus-visible:ring-ring/35 disabled:opacity-50 aria-invalid:border-destructive",
                className,
            )}
            {...props}
        />
    );
}
