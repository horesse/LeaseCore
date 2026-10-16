import * as React from "react";

/** A figure of a KPI strip: its label, the value and a line under it (T1, C1). */
export function Kpi({ label, value, hint, accent }: { label: string; value: React.ReactNode; hint?: React.ReactNode; accent?: boolean }) {
    return (
        <div className="flex flex-col gap-1 rounded-xl border bg-card px-5 py-4">
            <span className="text-[13px] text-muted-foreground">{label}</span>
            <span className={accent ? "text-[26px] font-semibold tracking-tight text-attention" : "text-[26px] font-semibold tracking-tight"}>{value}</span>
            {hint && <span className="text-xs text-muted-foreground">{hint}</span>}
        </div>
    );
}
