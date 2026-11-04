import * as React from "react";
import { Link } from "@tanstack/react-router";
import { CircleCheck, CircleDashed, CircleX, LoaderCircle, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { useClusterCancelMove, useClusterList, useClusterMove, useClusterPurgeMoveSource, useClusterRetryMove } from "@/api/generated/clusters/clusters";
import type { ClusterRowDto, MoveDto, TenantCardDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { formatDate, formatMoment } from "@/lib/format";
import { actorName, clusterTierNames, moveStepState, moveSteps } from "@/lib/labels";
import { cn } from "@/lib/utils";

/** What a move refreshes: the company's card and the list, the clusters and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/tenants", "/api/clusters", "/api/journal", "/api/overview");
}

/** Why the cluster cannot take the company, or null. */
function blocked(c: ClusterRowDto) {
    if (c.databases >= c.maxDatabases) return `нет места: ${c.databases} из ${c.maxDatabases} баз`;
    if (!c.health.reachable) return "нет связи";
    return null;
}

/** W3: moves the company's database to another cluster; the six steps it goes through, before it starts. */
export function MoveDialog({ tenant, open, onOpenChange }: { tenant: TenantCardDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const clusters = useClusterList();
    const move = useClusterMove({ mutation: { onSuccess: refresh } });
    const others = (clusters.data ?? []).filter((c) => c.id !== tenant.cluster);
    const source = clusters.data?.find((c) => c.id === tenant.cluster);
    const [chosen, setChosen] = React.useState<string | null>(null);
    const target = others.find((c) => c.id === chosen && !blocked(c)) ?? null;

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[640px]">
                <DialogHeader>
                    <DialogTitle>Перенести {tenant.name} на другой кластер</DialogTitle>
                    <DialogDescription>
                        Сейчас база <span className="font-mono">{tenant.database}</span> на кластере <span className="font-mono">{tenant.cluster}</span> ({clusterTierNames[tenant.clusterTier].toLowerCase()}). До
                        переключения компания работает как обычно, перенос можно отменить.
                    </DialogDescription>
                </DialogHeader>
                {clusters.isLoading ? (
                    <Skeleton className="h-32 rounded-lg" />
                ) : others.length === 0 ? (
                    <p className="rounded-lg bg-muted px-3 py-2.5 text-[13px]">Других кластеров нет: добавьте его в «Кластерах баз».</p>
                ) : (
                    <div role="radiogroup" aria-label="Кластер" className="flex max-h-64 flex-col overflow-y-auto rounded-lg border">
                        {others.map((c) => {
                            const reason = blocked(c);
                            const checked = target?.id === c.id;
                            return (
                                <button
                                    key={c.id}
                                    type="button"
                                    role="radio"
                                    aria-checked={checked}
                                    disabled={!!reason}
                                    onClick={() => setChosen(c.id)}
                                    className={cn(
                                        "flex items-center gap-3 border-b px-3.5 py-2.5 text-left text-[13px] outline-none last:border-0 hover:bg-accent focus-visible:bg-accent disabled:cursor-not-allowed disabled:opacity-60 disabled:hover:bg-transparent",
                                        checked && "bg-accent",
                                    )}
                                >
                                    <span
                                        aria-hidden
                                        className={cn("flex size-4 shrink-0 items-center justify-center rounded-full border border-zinc-300", checked && "border-primary")}
                                    >
                                        {checked && <span className="size-2 rounded-full bg-primary" />}
                                    </span>
                                    <span className="flex min-w-0 grow flex-col">
                                        <span>
                                            <span className="font-mono font-medium">{c.id}</span> · {c.name}
                                        </span>
                                        <span className="text-xs text-muted-foreground">
                                            {clusterTierNames[c.tier]} · PostgreSQL {c.health.version ?? "?"} · {c.databases} из {c.maxDatabases} баз
                                            {c.location && ` · ${c.location}`}
                                        </span>
                                    </span>
                                    {reason && <span className="shrink-0 text-xs text-destructive">{reason}</span>}
                                </button>
                            );
                        })}
                    </div>
                )}
                {source && source.health.reachable && source.health.walLevel !== "logical" && (
                    <p className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2.5 text-[13px] text-amber-900">
                        На кластере {source.id} wal_level = {source.health.walLevel ?? "?"}: без логической репликации копирование не начнётся.
                    </p>
                )}
                <ol className="flex flex-col gap-1.5 text-[13px]" aria-label="Шаги переноса">
                    {moveSteps.map((s, i) => (
                        <li key={i} className="flex gap-2">
                            <span className="w-4 shrink-0 text-right text-muted-foreground tabular-nums">{i + 1}.</span>
                            <span>{s.title}</span>
                        </li>
                    ))}
                </ol>
                <p className="text-xs text-muted-foreground">Окно только для чтения длится, пока новый кластер догоняет последние изменения: обычно минуты. Сотрудники компании видят предупреждение.</p>
                <ErrorBanner error={move.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        disabled={!target}
                        pending={move.isPending}
                        onClick={() =>
                            target &&
                            move.mutate(
                                { id: tenant.id, data: { cluster: target.id } },
                                {
                                    onSuccess: () => {
                                        toast.success(`${tenant.name}: перенос на ${target.id} начат`);
                                        onOpenChange(false);
                                    },
                                },
                            )
                        }
                    >
                        Перенести
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

const icons = {
    done: <CircleCheck className="size-5 text-green-600" aria-hidden />,
    current: <LoaderCircle className="size-5 animate-spin text-blue-600" aria-hidden />,
    failed: <CircleX className="size-5 text-red-600" aria-hidden />,
    waiting: <CircleDashed className="size-5 text-muted-foreground" aria-hidden />,
};

const stateNames = { done: "Готово", current: "Выполняется", failed: "Ошибка", waiting: "Ждёт" };

/** T3: the running move of the company, step by step, with the error, «Повторить» and «Отменить перенос». */
export function MoveProgress({ tenant, move, canManage }: { tenant: TenantCardDto; move: MoveDto; canManage: boolean }) {
    const refresh = useRefresh();
    const retry = useClusterRetryMove({ mutation: { onSuccess: refresh } });
    const [cancelling, setCancelling] = React.useState(false);

    return (
        <section className="flex flex-col rounded-xl border bg-card" aria-label="Перенос между кластерами">
            <header className="flex h-12 items-center justify-between gap-3 border-b px-5">
                <h2 className="text-sm font-semibold">
                    Перенос <span className="font-mono">{move.fromCluster}</span> → <span className="font-mono">{move.toCluster}</span>
                </h2>
                {canManage && (
                    <Button size="sm" variant="ghost" className="text-destructive" onClick={() => setCancelling(true)}>
                        Отменить перенос
                    </Button>
                )}
            </header>
            <ol className="flex flex-col" aria-label="Шаги переноса">
                {moveSteps.map((s, i) => {
                    const base = moveStepState(s.step, move.step);
                    const state = base === "current" && move.error ? "failed" : base;
                    return (
                        <li key={i} data-state={state} className="flex items-start gap-3 border-b px-5 py-3 last:border-0">
                            {icons[state]}
                            <div className="flex min-w-0 grow flex-col gap-0.5">
                                <span className="text-[13.5px] font-medium">
                                    {i + 1}. {s.title}
                                </span>
                                <span className={cn("text-xs", state === "failed" ? "text-destructive" : "text-muted-foreground")}>
                                    {state === "failed"
                                        ? move.error
                                        : state === "current" && s.step === "Copy" && move.tables > 0
                                          ? `скопировано и следует ${move.copied} из ${move.tables} таблиц`
                                          : stateNames[state]}
                                </span>
                            </div>
                            {state === "failed" && canManage && (
                                <Button
                                    size="sm"
                                    variant="outline"
                                    pending={retry.isPending}
                                    onClick={() => retry.mutate({ id: tenant.id }, { onSuccess: () => toast.success("Шаг переноса запущен снова") })}
                                >
                                    <RotateCw aria-hidden />
                                    Повторить
                                </Button>
                            )}
                        </li>
                    );
                })}
            </ol>
            <div className="flex flex-col gap-2 border-t px-5 py-3">
                <ErrorBanner error={retry.error} />
                <p className="text-xs text-muted-foreground">
                    Начат {formatMoment(move.startedAt)} · {actorName(move.startedBy)}, обновлён {formatMoment(move.updatedAt)}
                    {move.retries > 0 && ` · повторов: ${move.retries}`}.{" "}
                    <Link to="/clusters/$id" params={{ id: move.toCluster }} className="underline">
                        Кластер {move.toCluster}
                    </Link>
                </p>
            </div>
            {cancelling && <CancelMoveDialog tenant={tenant} move={move} open onOpenChange={(open) => !open && setCancelling(false)} />}
        </section>
    );
}

function CancelMoveDialog({ tenant, move, open, onOpenChange }: { tenant: TenantCardDto; move: MoveDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const cancel = useClusterCancelMove({ mutation: { onSuccess: refresh } });
    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Отменить перенос {tenant.name}?</DialogTitle>
                    <DialogDescription>
                        Компания останется на кластере <span className="font-mono">{move.fromCluster}</span>, новая база на <span className="font-mono">{move.toCluster}</span>
                        удалится.
                        {move.step === "Switch" && " Идёт переключение: окно только для чтения закроется, компания продолжит работу на старой базе."}
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={cancel.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Не отменять
                    </Button>
                    <Button
                        variant="destructive"
                        pending={cancel.isPending}
                        onClick={() =>
                            cancel.mutate(
                                { id: tenant.id },
                                {
                                    onSuccess: () => {
                                        toast.success(`${tenant.name}: перенос отменён`);
                                        onOpenChange(false);
                                    },
                                },
                            )
                        }
                    >
                        Отменить перенос
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/**
 * «Удалить старую базу»: the source of a finished move stays read-only on the old cluster until its keeping ends;
 * this drops it now. The company works from the new cluster, nothing of it changes.
 */
export function PurgeMoveSourceDialog({ tenant, move, open, onOpenChange }: { tenant: TenantCardDto; move: MoveDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const purge = useClusterPurgeMoveSource({ mutation: { onSuccess: refresh } });

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Удалить старую базу {tenant.name}?</DialogTitle>
                    <DialogDescription>
                        База <span className="font-mono">{move.database}</span> на кластере <span className="font-mono">{move.fromCluster}</span> осталась после переноса только для
                        чтения{move.keepUntil && <> и сама удалится после {formatDate(move.keepUntil)}</>}. Компания работает с кластера{" "}
                        <span className="font-mono">{move.toCluster}</span>, её это не затронет.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={purge.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        variant="destructive"
                        pending={purge.isPending}
                        onClick={() =>
                            purge.mutate(
                                { id: tenant.id, moveId: move.id },
                                {
                                    onSuccess: () => {
                                        toast.success(`Старая база ${move.database} на ${move.fromCluster} удалена`);
                                        onOpenChange(false);
                                    },
                                },
                            )
                        }
                    >
                        Удалить старую базу
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
