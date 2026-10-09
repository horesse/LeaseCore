import * as React from "react";
import { Search } from "lucide-react";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";

/** Search by code or name: only in narrow lists (reference data, characteristics, products, org units). */
export function SearchInput({ className, ...props }: React.ComponentProps<typeof Input>) {
    return (
        <div className={cn("relative flex", className)}>
            <Search className="pointer-events-none absolute top-2.5 left-2.5 size-4 text-muted-foreground" aria-hidden />
            <Input type="search" className="pl-8.5" {...props} />
        </div>
    );
}
