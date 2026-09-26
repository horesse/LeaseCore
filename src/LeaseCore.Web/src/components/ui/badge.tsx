import * as React from "react";
import { cva, type VariantProps } from "class-variance-authority";
import { cn } from "@/lib/utils";

const badgeVariants = cva("inline-flex items-center gap-1 rounded-full px-2 py-0.5 text-xs font-medium whitespace-nowrap", {
    variants: {
        variant: {
            default: "bg-primary text-primary-foreground",
            secondary: "bg-secondary text-secondary-foreground",
            outline: "border text-foreground",
            success: "bg-green-50 text-green-800 border border-green-200",
            warning: "bg-amber-50 text-amber-800 border border-amber-200",
            draft: "bg-yellow-100 text-yellow-800",
            code: "rounded border px-1.5 font-mono font-normal text-muted-foreground",
        },
    },
    defaultVariants: { variant: "secondary" },
});

export function Badge({ className, variant, ...props }: React.ComponentProps<"span"> & VariantProps<typeof badgeVariants>) {
    return <span data-slot="badge" className={cn(badgeVariants({ variant }), className)} {...props} />;
}
