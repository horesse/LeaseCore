import type { ClusterHealthDto, ClusterTier, MoveDto, RestoreDto } from "@/api/generated/model";
import { formatNumber } from "@/lib/format";
import { backupPhases, clusterTierNames } from "@/lib/labels";
import { cn } from "@/lib/utils";

const pill = "inline-flex items-center gap-1.5 rounded-full border px-2 py-0.5 text-xs font-medium whitespace-nowrap";

const tones = {
    green: "border-green-200 bg-green-50 text-green-800",
    amber: "border-amber-200 bg-amber-50 text-amber-800",
    red: "border-red-200 bg-red-50 text-red-800",
    blue: "border-blue-200 bg-blue-50 text-blue-800",
    zinc: "border-zinc-200 bg-zinc-100 text-zinc-700",
} as const;

const dots = { green: "bg-green-600", amber: "bg-amber-600", red: "bg-red-600", blue: "bg-blue-600", zinc: "bg-zinc-500" } as const;

/** A pill in the colours of {@link StatusBadge}. */
export function Pill({ tone, children, title, className }: { tone: keyof typeof tones; children: React.ReactNode; title?: string; className?: string }) {
    return (
        <span title={title} className={cn(pill, tones[tone], className)}>
            <span aria-hidden className={cn("size-1.5 rounded-full", dots[tone])} />
            {children}
        </span>
    );
}

/** The tier of a cluster: shared in grey, the dedicated ones in blue, the company's own server in amber. */
export function TierBadge({ tier }: { tier: ClusterTier }) {
    return (
        <span
            data-tier={tier}
            className={cn(
                "inline-flex items-center rounded-md border px-1.5 py-0.5 text-xs whitespace-nowrap",
                tier === "Shared" ? "border-zinc-200 bg-zinc-100 text-zinc-700" : tier === "Dedicated" ? "border-blue-200 bg-blue-50 text-blue-800" : "border-amber-200 bg-amber-50 text-amber-800",
            )}
        >
            {clusterTierNames[tier]}
        </span>
    );
}

/** What the cluster answered just now: reachable with its latency, not reachable with the reason, or no logical replication. */
export function ClusterStateBadge({ health }: { health: ClusterHealthDto }) {
    if (!health.reachable) {
        return (
            <span className="flex min-w-0 flex-col items-start gap-0.5">
                <Pill tone="red" title={health.error ?? undefined}>
                    Нет связи
                </Pill>
                {health.error && (
                    <span className="max-w-56 truncate text-xs text-muted-foreground" title={health.error}>
                        {health.error}
                    </span>
                )}
            </span>
        );
    }

    if (health.walLevel !== "logical") {
        return (
            <span className="flex flex-col items-start gap-0.5">
                <Pill tone="amber" title={`wal_level = ${health.walLevel ?? "?"}: компанию с этого кластера не перенести`}>
                    Без логической репликации
                </Pill>
                <span className="text-xs text-muted-foreground">доступен · {health.latencyMs} мс</span>
            </span>
        );
    }

    return <Pill tone="green">Доступен · {health.latencyMs} мс</Pill>;
}

/** Green, amber from 80%, red at the limit (M1 «Индикатор квоты»). */
const barTone = (percent: number) => (percent >= 100 ? "bg-red-600" : percent >= 80 ? "bg-amber-500" : "bg-emerald-600");

/** «N / max» with a thin bar under it, for the databases and the sessions of a cluster. */
export function Meter({ value, max, label, unit }: { value: number; max: number | null | undefined; label: string; unit?: string }) {
    const percent = max ? Math.round((value / max) * 100) : 0;
    return (
        <span className="flex w-28 flex-col gap-1">
            <span className="text-[13px] tabular-nums">
                <span className="font-medium">{formatNumber(value)}</span>
                <span className="text-muted-foreground">
                    {" "}
                    / {max ? formatNumber(max) : "—"}
                    {unit && ` ${unit}`}
                </span>
            </span>
            {max ? (
                <span className="h-1.5 overflow-hidden rounded-full bg-muted" role="meter" aria-label={label} aria-valuemin={0} aria-valuemax={max} aria-valuenow={value}>
                    <span className={cn("block h-full rounded-full", barTone(percent))} style={{ width: `${Math.min(100, percent)}%` }} />
                </span>
            ) : null}
        </span>
    );
}

/** A bigger fill box of C2: the figure, «из max», the bar and a line under it. */
export function FillBox({ label, value, max, hint }: { label: string; value: string; max?: string | null; hint?: React.ReactNode }) {
    return (
        <div className="flex flex-col gap-2 rounded-lg border px-4 py-3">
            <span className="text-[13px] text-muted-foreground">{label}</span>
            <span className="flex items-baseline gap-1.5">
                <span className="text-xl font-semibold tracking-tight">{value}</span>
                {max && <span className="text-[13px] text-muted-foreground">из {max}</span>}
            </span>
            {hint}
        </div>
    );
}

/** A bar for {@link FillBox}. */
export function Bar({ percent, label }: { percent: number; label: string }) {
    return (
        <span className="h-1.5 overflow-hidden rounded-full bg-muted" role="meter" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.min(100, percent)}>
            <span className={cn("block h-full rounded-full", barTone(percent))} style={{ width: `${Math.min(100, percent)}%` }} />
        </span>
    );
}

/** The step of a move: blue while it runs, red with an error, green done, grey cancelled. */
export function MoveStepBadge({ move }: { move: Pick<MoveDto, "step" | "stepTitle" | "error"> }) {
    const tone = move.error && move.step !== "Done" && move.step !== "Cancelled" ? "red" : move.step === "Done" ? "green" : move.step === "Cancelled" ? "zinc" : "blue";
    return (
        <Pill tone={tone} title={move.error ?? undefined}>
            {move.stepTitle}
            {tone === "red" && <span className="font-normal opacity-80">· ошибка</span>}
        </Pill>
    );
}

/** The step of a restore, in the colours of {@link MoveStepBadge}. */
export function RestoreStepBadge({ restore }: { restore: Pick<RestoreDto, "step" | "stepTitle" | "error"> }) {
    const tone =
        restore.error && restore.step !== "Done" && restore.step !== "Cancelled" ? "red" : restore.step === "Done" ? "green" : restore.step === "Cancelled" ? "zinc" : "blue";
    return (
        <Pill tone={tone} title={restore.error ?? undefined}>
            {restore.stepTitle}
            {tone === "red" && <span className="font-normal opacity-80">· ошибка</span>}
        </Pill>
    );
}

/** The phase of a full copy of CloudNativePG: green done, red failed, blue running. */
export function BackupPhaseBadge({ phase }: { phase: string }) {
    const known = backupPhases[phase];
    return <Pill tone={known?.tone ?? "zinc"}>{known?.name ?? phase}</Pill>;
}

/** The share of max, 0 when there is no max. */
export const percentOf = (value: number, max: number | null | undefined) => (max ? Math.round((value / max) * 100) : 0);
