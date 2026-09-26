import * as React from "react";

/** An empty list says why it is empty and offers an action. */
export function EmptyState({ title, children }: { title: string; children?: React.ReactNode }) {
    return (
        <div className="flex flex-col items-center gap-2 rounded-lg border border-dashed px-6 py-10 text-center">
            <p className="text-sm font-medium">{title}</p>
            {children && <div className="flex flex-col items-center gap-3 text-[13px] text-muted-foreground">{children}</div>}
        </div>
    );
}
