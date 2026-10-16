import * as React from "react";
import { Link } from "@tanstack/react-router";
import { CircleCheck, CircleDashed, CircleX, LoaderCircle, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { useBackupCancelRestore, useBackupRestore, useBackupRetryRestore, useBackupTenant } from "@/api/generated/backups/backups";
import type { ClusterBackupsDto, ClusterTier, RestoreDto, RestoreMode, TenantCardDto } from "@/api/generated/model";
import { ApiError } from "@/api/client";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { BackupHealthBadge, windowText } from "@/features/clusters/cluster-backups";
import { RestoreStepBadge } from "@/features/clusters/cluster-parts";
import { formatDuration, formatMinsk, minskInstant, minskParts } from "@/lib/format";
import { actorName, restoreModeNames, restoreStepState, restoreSteps, retentionName } from "@/lib/labels";
import { cn } from "@/lib/utils";

/** What a restore refreshes: the company's card and backups, the clusters and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/tenants", "/api/clusters", "/api/journal", "/api/overview");
}

/** What the tier promises (T5 «Размещение базы данных»): how much can be lost and how fast the company is back. */
const promises: Record<ClusterTier, { rpo: string; rto: string }> = {
    Shared: { rpo: "≤ 5 мин", rto: "≤ 1 ч" },
    Dedicated: { rpo: "≈ 0", rto: "минуты" },
    TenantServer: { rpo: "у арендатора", rto: "у арендатора" },
};

const span = (from: string, to: string | null) => (to ? new Date(to).getTime() - new Date(from).getTime() : null);

/** The restore can still be stopped: before the switch freezes the current database. */
const cancellable = (r: RestoreDto) => r.active && (r.step === "Recover" || r.step === "Schema");

/** The company can be restored now, or why not. */
function restoreBlocked(tenant: TenantCardDto, data: ClusterBackupsDto | undefined): string | null {
    if (tenant.status === "Provisioning" || tenant.status === "Deleted") return "Восстановить можно только подготовленного арендатора.";
    if (tenant.move?.active) return "Арендатор переносится на другой кластер: восстановите его после переноса.";
    if (!data) return "Состояние копий ещё загружается.";
    if (!data.configured) return data.error ?? "У кластера нет резервных копий.";
    if (!data.windowFrom) return "Полной копии кластера ещё нет: восстанавливать не из чего.";
    if (data.restores.some((r) => r.active)) return "Арендатор уже восстанавливается.";
    return null;
}

/** T5 «Резервные копии и восстановление»: the window a restore reaches, the copies of the cluster and the company's restores. */
export function TenantBackups({ tenant, canManage }: { tenant: TenantCardDto; canManage: boolean }) {
    const backups = useBackupTenant(tenant.id, { query: { refetchInterval: (q) => (q.state.data?.restores.some((r) => r.active) ? 5000 : false) } });
    const [restoring, setRestoring] = React.useState(false);
    const data = backups.data;
    const blocked = restoreBlocked(tenant, data);
    const promise = promises[tenant.clusterTier];
    const lastDone = data?.restores.find((r) => r.step === "Done" && r.finishedAt);

    return (
        <section className="flex flex-col rounded-xl border bg-card" aria-label="Резервные копии и восстановление">
            <header className="flex h-12 items-center justify-between gap-3 border-b px-5">
                <h2 className="text-sm font-semibold">Резервные копии и восстановление</h2>
                {data && <BackupHealthBadge data={data} />}
            </header>
            {backups.error ? (
                <div className="px-5 py-4">
                    <ErrorBanner error={backups.error} />
                </div>
            ) : !data ? (
                <div className="px-5 py-4">
                    <Skeleton className="h-32 rounded-lg" />
                </div>
            ) : (
                <div className="flex flex-col gap-4 px-5 py-4">
                    {data.configured ? (
                        <>
                            <div className="grid grid-cols-2 gap-2.5">
                                <div className="flex flex-col gap-0.5 rounded-lg border px-3 py-2.5">
                                    <span className="text-xs text-muted-foreground">RPO · сколько можно потерять</span>
                                    <span className="text-lg font-semibold">{promise.rpo}</span>
                                    <span className={cn("text-xs", data.archiving ? "text-muted-foreground" : "text-destructive")}>
                                        {data.archiving ? "журнал WAL архивируется непрерывно" : `журнал WAL не архивируется${data.archivingError ? `: ${data.archivingError}` : ""}`}
                                    </span>
                                </div>
                                <div className="flex flex-col gap-0.5 rounded-lg border px-3 py-2.5">
                                    <span className="text-xs text-muted-foreground">RTO · за сколько поднимем</span>
                                    <span className="text-lg font-semibold">{promise.rto}</span>
                                    <span className="text-xs text-muted-foreground">
                                        {lastDone ? `последнее восстановление: ${formatDuration(span(lastDone.startedAt, lastDone.finishedAt))}` : "восстановлений ещё не было"}
                                    </span>
                                </div>
                            </div>
                            <dl className="grid grid-cols-[150px_1fr] gap-x-3 gap-y-2.5 text-[13px]">
                                <dt className="text-muted-foreground">Точка восстановления</dt>
                                <dd className="min-w-0">{data.windowFrom ? `любая ${windowText(data)}` : windowText(data)}</dd>
                                <dt className="text-muted-foreground">Полная копия</dt>
                                <dd className="min-w-0">
                                    {formatMinsk(data.lastBackup)} ·{" "}
                                    <Link to="/clusters/$id" params={{ id: data.cluster }} className="font-mono text-xs hover:underline">
                                        {data.cluster}
                                    </Link>
                                </dd>
                                <dt className="text-muted-foreground">Журнал WAL</dt>
                                <dd className={cn("min-w-0", !data.archiving && "text-destructive")}>
                                    {data.archiving ? "непрерывно" : "не архивируется"}
                                    {data.destination && data.archiving && " в S3"}
                                    {data.retention && `, хранение ${retentionName(data.retention)}`}
                                </dd>
                            </dl>
                        </>
                    ) : (
                        <p className="rounded-lg bg-muted px-3 py-2.5 text-[13px] text-muted-foreground">{data.error ?? "Резервных копий у кластера нет."}</p>
                    )}
                    {canManage && (
                        <div className="flex flex-col gap-1.5">
                            <div>
                                <Button size="sm" disabled={!!blocked} title={blocked ?? undefined} onClick={() => setRestoring(true)}>
                                    Восстановить на момент времени
                                </Button>
                            </div>
                            {data.configured && blocked && <span className="text-xs text-muted-foreground">{blocked}</span>}
                        </div>
                    )}
                    {data.configured && (
                        <p className="text-xs text-muted-foreground">
                            Копия рядом не трогает текущую базу: её можно прочитать и сверить. Заменой арендатор переключается на копию, прежняя база хранится
                            только для чтения.
                        </p>
                    )}
                </div>
            )}
            {data && data.restores.length > 0 && (
                <ol className="flex flex-col border-t" aria-label="Восстановления арендатора">
                    {data.restores.map((r) => (r.active ? <ActiveRestore key={r.id} tenant={tenant} restore={r} canManage={canManage} /> : <PastRestore key={r.id} restore={r} />))}
                </ol>
            )}
            {restoring && data && <RestoreDialog tenant={tenant} backups={data} open onOpenChange={(open) => !open && setRestoring(false)} />}
        </section>
    );
}

function RestoreHead({ restore: r }: { restore: RestoreDto }) {
    return (
        <span className="flex flex-wrap items-center gap-2">
            <span className="text-[13.5px] font-medium">На {formatMinsk(r.at)}</span>
            <span className="text-[13px] text-muted-foreground">· {r.mode === "Beside" ? "копия рядом" : "с заменой текущей"}</span>
            <RestoreStepBadge restore={r} />
        </span>
    );
}

function RestoreMeta({ restore: r }: { restore: RestoreDto }) {
    return (
        <span className="text-xs text-muted-foreground">
            {r.reason} · {actorName(r.startedBy)}, {formatMinsk(r.startedAt)}
            {r.retries > 0 && ` · повторов: ${r.retries}`}
        </span>
    );
}

/** A finished or cancelled restore: what it left and until when. */
function PastRestore({ restore: r }: { restore: RestoreDto }) {
    const leftover = r.mode === "Beside" ? r.copyDatabase : r.database;
    return (
        <li data-restore={r.id} className="flex flex-col gap-1 border-b px-5 py-3 last:border-0">
            <RestoreHead restore={r} />
            {r.step === "Done" && leftover && (
                <span className="text-xs">
                    {r.mode === "Beside" ? "Копия " : "Прежняя база "}
                    <span className="font-mono">{leftover}</span>
                    {r.purgedAt
                        ? ` удалена ${formatMinsk(r.purgedAt)}`
                        : r.keepUntil
                          ? ` только для чтения до ${minskParts(r.keepUntil).date}`
                          : " только для чтения"}
                </span>
            )}
            <RestoreMeta restore={r} />
        </li>
    );
}

const icons = {
    done: <CircleCheck className="size-4 text-green-600" aria-hidden />,
    current: <LoaderCircle className="size-4 animate-spin text-blue-600" aria-hidden />,
    failed: <CircleX className="size-4 text-red-600" aria-hidden />,
    waiting: <CircleDashed className="size-4 text-muted-foreground" aria-hidden />,
};

/** The running restore of the company, step by step, with the error, «Повторить» and «Отменить». */
function ActiveRestore({ tenant, restore: r, canManage }: { tenant: TenantCardDto; restore: RestoreDto; canManage: boolean }) {
    const refresh = useRefresh();
    const retry = useBackupRetryRestore({ mutation: { onSuccess: refresh } });
    const [cancelling, setCancelling] = React.useState(false);

    return (
        <li data-restore={r.id} data-active className="flex flex-col gap-2.5 border-b bg-muted/40 px-5 py-3.5 last:border-0">
            <RestoreHead restore={r} />
            <ol className="flex flex-col gap-1.5" aria-label="Шаги восстановления">
                {restoreSteps(r.mode).map((s, i) => {
                    const base = restoreStepState(s.step, r.step);
                    const state = base === "current" && r.error ? "failed" : base;
                    return (
                        <li key={i} data-state={state} className="flex items-start gap-2 text-[13px]">
                            <span className="mt-0.5">{icons[state]}</span>
                            <span className="flex min-w-0 flex-col">
                                <span className={cn(state === "waiting" && "text-muted-foreground")}>{s.title}</span>
                                {state === "failed" && <span className="text-xs text-destructive">{r.error}</span>}
                                {state === "current" && r.progress && <span className="text-xs text-muted-foreground">{r.progress}</span>}
                            </span>
                        </li>
                    );
                })}
            </ol>
            {r.copyDatabase && (
                <span className="text-xs text-muted-foreground">
                    Копия <span className="font-mono">{r.copyDatabase}</span> на кластере <span className="font-mono">{r.cluster}</span>
                </span>
            )}
            <RestoreMeta restore={r} />
            <ErrorBanner error={retry.error} />
            {canManage && (r.error || cancellable(r)) && (
                <div className="flex gap-2">
                    {r.error && (
                        <Button
                            size="sm"
                            variant="outline"
                            pending={retry.isPending}
                            onClick={() => retry.mutate({ id: tenant.id }, { onSuccess: () => toast.success("Шаг восстановления запущен снова") })}
                        >
                            <RotateCw aria-hidden />
                            Повторить
                        </Button>
                    )}
                    {cancellable(r) && (
                        <Button size="sm" variant="ghost" className="text-destructive" onClick={() => setCancelling(true)}>
                            Отменить восстановление
                        </Button>
                    )}
                </div>
            )}
            {cancelling && <CancelRestoreDialog tenant={tenant} restore={r} open onOpenChange={(open) => !open && setCancelling(false)} />}
        </li>
    );
}

function CancelRestoreDialog({ tenant, restore, open, onOpenChange }: { tenant: TenantCardDto; restore: RestoreDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh();
    const cancel = useBackupCancelRestore({ mutation: { onSuccess: refresh } });
    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Отменить восстановление {tenant.name}?</DialogTitle>
                    <DialogDescription>
                        Арендатор останется на базе <span className="font-mono">{restore.database}</span> как есть
                        {restore.copyDatabase && (
                            <>
                                , поднятая копия <span className="font-mono">{restore.copyDatabase}</span> удалится
                            </>
                        )}
                        .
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
                                        toast.success(`${tenant.name}: восстановление отменено`);
                                        onOpenChange(false);
                                    },
                                },
                            )
                        }
                    >
                        Отменить восстановление
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The last completed full copy at or before the moment: the restore starts from it and replays the WAL after it. */
function baseBackup(backups: ClusterBackupsDto, at: number) {
    let best: number | null = null;
    for (const b of backups.backups) {
        const end = b.stoppedAt ?? b.startedAt;
        if (b.phase !== "completed" || !end) continue;
        const t = new Date(end).getTime();
        if (t <= at && (best === null || t > best)) best = t;
    }
    return best;
}

const modes: { mode: RestoreMode; hint: (copy: string) => React.ReactNode }[] = [
    {
        mode: "Beside",
        hint: (copy) => (
            <>
                Поднимем <span className="font-mono">{copy}</span> на том же кластере только для чтения. Текущая база работает дальше.
            </>
        ),
    },
    {
        mode: "Replace",
        hint: () => "Арендатор уходит в режим только чтения на время переключения, изменения после выбранного момента пропадут. Текущую базу сохраним на 7 дней только для чтения.",
    },
];

/** W7: restores the company's database as it was at a moment in Minsk, beside the current one or instead of it. */
export function RestoreDialog({
    tenant,
    backups,
    open,
    onOpenChange,
}: {
    tenant: TenantCardDto;
    backups: ClusterBackupsDto;
    open: boolean;
    onOpenChange: (open: boolean) => void;
}) {
    const refresh = useRefresh();
    const restore = useBackupRestore({ mutation: { onSuccess: refresh } });
    const [initial] = React.useState(() => minskParts(new Date(Date.now() - 10 * 60 * 1000)));
    const [date, setDate] = React.useState(initial.date);
    const [time, setTime] = React.useState(initial.time);
    const [mode, setMode] = React.useState<RestoreMode>("Beside");
    const [reason, setReason] = React.useState("");
    const [tried, setTried] = React.useState(false);

    const at = minskInstant(date, time);
    const atMs = at ? new Date(at).getTime() : null;
    const from = backups.windowFrom ? new Date(backups.windowFrom).getTime() : null;
    const to = backups.archiving ? Date.now() : backups.windowTo ? new Date(backups.windowTo).getTime() : null;
    const momentError =
        at === null
            ? "Дата как ДД.ММ.ГГГГ, время как ЧЧ:ММ."
            : from === null
              ? "Полной копии кластера ещё нет: восстанавливать не из чего."
              : atMs! < from
                ? `Раньше ${formatMinsk(backups.windowFrom)} копий нет.`
                : to !== null && atMs! > to
                  ? backups.archiving
                      ? "Момент ещё не наступил."
                      : `Позже ${formatMinsk(backups.windowTo)} восстанавливать не из чего: журнал WAL не архивируется.`
                  : null;
    const base = atMs !== null && !momentError ? baseBackup(backups, atMs) : null;
    const parts = at ? minskParts(at) : null;
    const copy = parts ? `${tenant.database.slice(0, 40)}_${parts.month}${parts.day}_${parts.time.replace(":", "")}` : `${tenant.database}_ММДД_ЧЧММ`;
    const fieldErrors = restore.error instanceof ApiError ? restore.error.fieldErrors : {};
    const reasonError = (tried && !reason.trim() ? "Укажите причину: она попадёт в журнал." : null) ?? fieldErrors.reason?.join(" ") ?? null;

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[640px]">
                <DialogHeader>
                    <DialogTitle>Восстановить базу {tenant.name} на момент времени</DialogTitle>
                    <DialogDescription>
                        Восстановим базу <span className="font-mono">{tenant.database}</span> из полной копии и журнала WAL на выбранный момент. Файлы, поиск и
                        права не откатываются.
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="restore-form"
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        setTried(true);
                        if (!at || momentError || !reason.trim()) return;
                        restore.mutate(
                            { id: tenant.id, data: { at, mode, reason: reason.trim() } },
                            {
                                onSuccess: () => {
                                    toast.success(`${tenant.name}: восстановление на ${formatMinsk(at)} начато`);
                                    onOpenChange(false);
                                },
                            },
                        );
                    }}
                >
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Дата" htmlFor="restore-date">
                            <Input id="restore-date" value={date} onChange={(e) => setDate(e.target.value)} placeholder="ДД.ММ.ГГГГ" inputMode="numeric" aria-invalid={!!momentError} />
                        </Field>
                        <Field label="Время, Минск" htmlFor="restore-time">
                            <Input id="restore-time" value={time} onChange={(e) => setTime(e.target.value)} placeholder="ЧЧ:ММ" inputMode="numeric" aria-invalid={!!momentError} />
                        </Field>
                    </div>
                    <p className={cn("-mt-1 text-xs", momentError ? "text-destructive" : "text-muted-foreground")} role={momentError ? "alert" : undefined}>
                        {momentError ? `${momentError} ` : ""}Доступно {windowText(backups)}.
                        {base !== null && atMs !== null && (
                            <>
                                {" "}
                                Ближайшая полная копия {formatMinsk(new Date(base).toISOString())}, дальше доиграем {formatDuration(atMs - base)} журнала.
                            </>
                        )}
                    </p>
                    <div role="radiogroup" aria-label="Как восстановить" className="flex flex-col gap-2">
                        {modes.map((m) => (
                            <button
                                key={m.mode}
                                type="button"
                                role="radio"
                                aria-checked={mode === m.mode}
                                onClick={() => setMode(m.mode)}
                                className={cn(
                                    "flex items-start gap-2.5 rounded-lg border bg-card px-3.5 py-3 text-left text-[13px] outline-none hover:border-zinc-400 focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    mode === m.mode && "border-orange-600 ring-1 ring-orange-600",
                                )}
                            >
                                <span
                                    aria-hidden
                                    className={cn("mt-0.5 flex size-4 shrink-0 items-center justify-center rounded-full border border-zinc-300", mode === m.mode && "border-primary")}
                                >
                                    {mode === m.mode && <span className="size-2 rounded-full bg-primary" />}
                                </span>
                                <span className="flex flex-col gap-0.5">
                                    <span className="font-semibold">{restoreModeNames[m.mode]}</span>
                                    <span className="text-xs text-muted-foreground">{m.hint(copy)}</span>
                                </span>
                            </button>
                        ))}
                    </div>
                    {mode === "Replace" && (
                        <p className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2.5 text-[13px] text-amber-900">
                            Всё, что сотрудники {tenant.name} внесли после {at && !momentError ? formatMinsk(at) : "выбранного момента"}, пропадёт из рабочей базы.
                            На время переключения арендатор только для чтения, процессы LeaseCore перезапустятся. Прежняя база{" "}
                            <span className="font-mono">{tenant.database}</span> хранится 7 дней только для чтения.
                        </p>
                    )}
                    <Field label="Причина для журнала" htmlFor="restore-reason" error={reasonError}>
                        <Input
                            id="restore-reason"
                            value={reason}
                            onChange={(e) => setReason(e.target.value)}
                            maxLength={500}
                            placeholder="Обращение 497: удалены графики по 12 договорам"
                            aria-invalid={!!reasonError}
                        />
                    </Field>
                    <ErrorBanner error={restore.error} />
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="restore-form" disabled={!!momentError} pending={restore.isPending} variant={mode === "Replace" ? "destructive" : "default"}>
                        Поднять копию
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
