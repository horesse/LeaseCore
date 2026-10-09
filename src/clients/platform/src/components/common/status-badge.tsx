import type { TenantStatus } from "@/api/generated/model";
import { statusNames, statusTones, type StatusTone } from "@/lib/labels";
import { cn } from "@/lib/utils";

const tones: Record<StatusTone, string> = {
    green: "border-green-200 bg-green-50 text-green-800",
    amber: "border-amber-200 bg-amber-50 text-amber-800",
    red: "border-red-200 bg-red-50 text-red-800",
    blue: "border-blue-200 bg-blue-50 text-blue-800",
    zinc: "border-zinc-200 bg-zinc-100 text-zinc-700",
};

const dots: Record<StatusTone, string> = {
    green: "bg-green-600",
    amber: "bg-amber-600",
    red: "bg-red-600",
    blue: "bg-blue-600",
    zinc: "bg-zinc-500",
};

/** The status of a company as a pill with its colour (M1); <c>extra</c> adds «· 18 дн.» or «· ошибка». */
export function StatusBadge({ status, extra, className }: { status: TenantStatus; extra?: string | null; className?: string }) {
    const tone = statusTones[status];
    return (
        <span
            data-status={status}
            className={cn("inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-xs font-medium whitespace-nowrap", tones[tone], className)}
        >
            <span aria-hidden className={cn("size-1.5 rounded-full", dots[tone])} />
            {statusNames[status]}
            {extra && <span className="font-normal opacity-80">· {extra}</span>}
        </span>
    );
}

/** Two letters of the company's name on a square, as the list and the card show it. */
export function TenantMark({ name, className }: { name: string; className?: string }) {
    const letters = name
        .replace(/[«»"']/g, "")
        .split(/[\s-]+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]?.toUpperCase())
        .join("");
    return (
        <span aria-hidden className={cn("flex size-8 shrink-0 items-center justify-center rounded-md bg-zinc-900 text-xs font-semibold text-zinc-50", className)}>
            {letters}
        </span>
    );
}
