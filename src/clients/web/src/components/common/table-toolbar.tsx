import type { ReactNode } from "react";

export function TableToolbar({ children, label = "Фильтры" }: { children: ReactNode; label?: string }) {
    return <div role="group" aria-label={label} className="aegis-table-toolbar flex flex-wrap items-center gap-2 border bg-card px-4 py-2.5">{children}</div>;
}
