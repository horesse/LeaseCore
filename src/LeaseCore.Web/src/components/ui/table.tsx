import * as React from "react";
import { cn } from "@/lib/utils";

// 40 px rows, 13 px text, sticky header (design rules «Списки и таблицы»).

export function Table({ className, ...props }: React.ComponentProps<"table">) {
    return (
        <div className="relative w-full overflow-auto rounded-lg border">
            <table data-slot="table" className={cn("w-full caption-bottom border-collapse text-[13px]", className)} {...props} />
        </div>
    );
}

export function TableHeader({ className, ...props }: React.ComponentProps<"thead">) {
    return <thead className={cn("sticky top-0 bg-zinc-50", className)} {...props} />;
}

export function TableBody({ className, ...props }: React.ComponentProps<"tbody">) {
    return <tbody className={cn("[&_tr:last-child]:border-0", className)} {...props} />;
}

export function TableRow({ className, ...props }: React.ComponentProps<"tr">) {
    return <tr className={cn("h-10 border-b border-zinc-100 data-[state=selected]:bg-zinc-100", className)} {...props} />;
}

export function TableHead({ className, ...props }: React.ComponentProps<"th">) {
    return <th className={cn("h-10 border-b px-2 text-left font-medium text-muted-foreground first:pl-3 last:pr-3", className)} {...props} />;
}

export function TableCell({ className, ...props }: React.ComponentProps<"td">) {
    return <td className={cn("px-2 align-middle first:pl-3 last:pr-3", className)} {...props} />;
}
