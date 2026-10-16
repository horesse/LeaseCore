import type { QuotaUseDto } from "@/api/generated/model";
import { EMPTY, formatNumber } from "@/lib/format";
import { quotaKindNames } from "@/lib/labels";
import { cn } from "@/lib/utils";

const gigabyte = 1024 ** 3;
const bytes = (resource: string) => resource === "storage" || resource === "database";

/** A quota's value in its unit: gigabytes for storage and the database, a count for the rest. */
export function formatQuota(resource: string, value: number | null | undefined): string {
    if (value == null) return EMPTY;
    if (!bytes(resource)) return formatNumber(value);
    const gb = value / gigabyte;
    return `${formatNumber(gb >= 10 ? Math.round(gb) : Math.round(gb * 10) / 10)} ГБ`;
}

/** The limit as it is typed in B2: gigabytes for storage and the database. */
export const toInput = (resource: string, limit: number | null | undefined) =>
    limit == null ? "" : String(bytes(resource) ? Math.round((limit / gigabyte) * 100) / 100 : limit).replace(".", ",");

export const fromInput = (resource: string, value: number) => (bytes(resource) ? Math.round(value * gigabyte) : Math.round(value));

/** M1 «Индикатор квоты»: green, amber from 80%, red at the limit, violet over it on an overage quota. */
export function quotaTone(q: Pick<QuotaUseDto, "percent" | "kind">) {
    const p = q.percent ?? 0;
    if (p > 100 && q.kind === "overage") return "over";
    if (p >= 100) return "full";
    if (p >= 80) return "warn";
    return "ok";
}

const bar: Record<string, string> = {
    ok: "bg-emerald-600",
    warn: "bg-amber-500",
    full: "bg-red-600",
    over: "bg-violet-600",
};

/** One quota of T3: the use of the limit, its bar and what happens over it. */
export function QuotaCard({ quota }: { quota: QuotaUseDto }) {
    const tone = quotaTone(quota);
    return (
        <div className="flex flex-col gap-2 rounded-lg border px-4 py-3" data-quota={quota.resource}>
            <span className="text-[13px] text-muted-foreground">{quota.name}</span>
            <span className="flex items-baseline gap-1.5">
                <span className={cn("text-xl font-semibold tracking-tight", tone === "full" && "text-red-700", tone === "warn" && "text-amber-700")}>
                    {formatQuota(quota.resource, quota.used)}
                </span>
                <span className="text-[13px] text-muted-foreground">из {formatQuota(quota.resource, quota.limit)}</span>
            </span>
            <div
                className="h-1.5 overflow-hidden rounded-full bg-muted"
                role="meter"
                aria-label={quota.name}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={Math.min(100, quota.percent ?? 0)}
            >
                <div className={cn("h-full rounded-full", bar[tone])} style={{ width: `${Math.min(100, quota.percent ?? 0)}%` }} />
            </div>
            <span className="text-xs text-muted-foreground">
                {quota.percent != null ? `${quota.percent}% · ` : "не измерено · "}
                {quotaKindNames[quota.kind] ?? quota.kind}
            </span>
        </div>
    );
}

/** The quotas the plan limits, the measured ones first. */
export function QuotaGrid({ quotas }: { quotas: QuotaUseDto[] }) {
    return (
        <div className="grid grid-cols-4 gap-3 px-5 py-4">
            {quotas.map((q) => (
                <QuotaCard key={q.resource} quota={q} />
            ))}
        </div>
    );
}

/** T3: the company is close to its plan's limits; a bigger plan has more room. */
export function QuotaPressure({ quotas }: { quotas: QuotaUseDto[] }) {
    const tight = quotas.filter((q) => (q.percent ?? 0) >= 80 && q.kind !== "overage");
    if (tight.length === 0) return null;
    return (
        <div
            role="status"
            className="rounded-xl border border-amber-200 bg-amber-50 px-5 py-3.5 text-[13px] text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"
        >
            <span className="font-medium">Арендатор упирается в тариф.</span> {tight.map((q) => `${q.name.toLowerCase()} ${q.percent}%`).join(", ")}. На тарифе
            побольше лимиты выше.
        </div>
    );
}
