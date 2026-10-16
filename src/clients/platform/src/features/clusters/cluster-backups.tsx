import * as React from "react";
import { Link } from "@tanstack/react-router";
import { toast } from "sonner";
import { useBackupBackupNow, useBackupCluster } from "@/api/generated/backups/backups";
import type { ClusterBackupsDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatDuration, formatMinsk } from "@/lib/format";
import { actorName, restoreModeNames, retentionName } from "@/lib/labels";
import { BackupPhaseBadge, Pill, RestoreStepBadge } from "./cluster-parts";

/** A full copy or a restore still runs: the box refreshes itself. */
const busy = (data: ClusterBackupsDto | undefined) =>
    !!data && (data.restores.some((r) => r.active) || data.backups.some((b) => b.phase === "pending" || b.phase === "running" || b.phase === "started"));

/** The last full copy failed after the last one that succeeded. */
const failedLater = (data: ClusterBackupsDto) =>
    !!data.lastFailedBackup && (!data.lastBackup || new Date(data.lastFailedBackup).getTime() > new Date(data.lastBackup).getTime());

/** The state of the backups in one pill: in order, needs a look, or none at all. */
export function BackupHealthBadge({ data }: { data: ClusterBackupsDto }) {
    if (!data.configured) return <Pill tone="zinc">Не настроены</Pill>;
    if (!data.lastBackup) return <Pill tone="amber">Полной копии ещё нет</Pill>;
    if (!data.archiving) return <Pill tone="red">WAL не архивируется</Pill>;
    if (failedLater(data)) return <Pill tone="amber">Последняя копия с ошибкой</Pill>;
    return <Pill tone="green">В норме</Pill>;
}

/** «с … до сейчас» while the WAL is archived, else up to the last full copy. */
export function windowText(data: ClusterBackupsDto) {
    if (!data.windowFrom) return "полной копии ещё нет";
    return `с ${formatMinsk(data.windowFrom)} до ${data.archiving ? "сейчас" : formatMinsk(data.windowTo)}`;
}

function Rows({ rows }: { rows: [string, React.ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[180px_1fr] gap-x-4 gap-y-2.5 px-5 py-4 text-[13px]">
            {rows.map(([label, value]) => (
                <React.Fragment key={label}>
                    <dt className="text-muted-foreground">{label}</dt>
                    <dd className="min-w-0 break-words">{value ?? EMPTY}</dd>
                </React.Fragment>
            ))}
        </dl>
    );
}

const duration = (from: string | null, to: string | null) => (from && to ? formatDuration(new Date(to).getTime() - new Date(from).getTime()) : EMPTY);

/** C2 «Резервные копии»: what CloudNativePG keeps of the cluster, the last full copies and the restores of companies on it. */
export function ClusterBackups({ clusterId, canManage }: { clusterId: string; canManage: boolean }) {
    const invalidate = useInvalidate();
    const backups = useBackupCluster(clusterId, { query: { refetchInterval: (q) => (busy(q.state.data) ? 5000 : false) } });
    const backupNow = useBackupBackupNow({ mutation: { onSuccess: () => invalidate(`/api/clusters/${clusterId}`, "/api/journal") } });
    const data = backups.data;

    return (
        <>
            <section className="flex flex-col rounded-xl border bg-card" aria-label="Резервные копии">
                <header className="flex h-12 items-center justify-between gap-3 border-b px-5">
                    <span className="flex items-center gap-3">
                        <h2 className="text-sm font-semibold">Резервные копии</h2>
                        {data && <BackupHealthBadge data={data} />}
                    </span>
                    {canManage && data?.configured && (
                        <Button
                            size="sm"
                            variant="outline"
                            pending={backupNow.isPending}
                            onClick={() => backupNow.mutate({ id: clusterId }, { onSuccess: (b) => toast.success(`Полная копия ${b.name} запущена`) })}
                        >
                            Снять копию сейчас
                        </Button>
                    )}
                </header>
                {backups.error ? (
                    <div className="px-5 py-4">
                        <ErrorBanner error={backups.error} />
                    </div>
                ) : !data ? (
                    <div className="px-5 py-4">
                        <Skeleton className="h-32 rounded-lg" />
                    </div>
                ) : !data.configured ? (
                    <p className="px-5 py-4 text-[13px] text-muted-foreground">{data.error ?? "Резервных копий у кластера нет."}</p>
                ) : (
                    <Rows
                        rows={[
                            ["Окно восстановления", windowText(data)],
                            [
                                "Последняя полная копия",
                                <span className="flex flex-col gap-0.5">
                                    <span>{formatMinsk(data.lastBackup)}</span>
                                    {failedLater(data) && (
                                        <span className="text-xs text-destructive">после неё копия {formatMinsk(data.lastFailedBackup)} не удалась</span>
                                    )}
                                </span>,
                            ],
                            [
                                "Журнал WAL",
                                data.archiving ? (
                                    "архивируется непрерывно"
                                ) : (
                                    <span className="text-destructive">не архивируется{data.archivingError && `: ${data.archivingError}`}</span>
                                ),
                            ],
                            ["Хранение", retentionName(data.retention)],
                            [
                                "Расписание",
                                data.schedule ? (
                                    <span>
                                        <span className="font-mono text-xs">{data.schedule}</span>
                                        {data.nextBackup && <span className="text-muted-foreground"> · следующая {formatMinsk(data.nextBackup)}</span>}
                                    </span>
                                ) : (
                                    "только вручную"
                                ),
                            ],
                            ["Куда", data.destination && <span className="font-mono text-xs">{data.destination}</span>],
                            [
                                "PostgreSQL",
                                <span>
                                    {data.image ? <span className="font-mono text-xs">{data.image}</span> : EMPTY}
                                    {data.instances != null && (
                                        <span className="text-muted-foreground">
                                            {" "}
                                            · узлов {data.instances}, готовы {data.readyInstances ?? 0}
                                        </span>
                                    )}
                                </span>,
                            ],
                        ]}
                    />
                )}
                {backupNow.error && (
                    <div className="border-t px-5 py-3">
                        <ErrorBanner error={backupNow.error} />
                    </div>
                )}
            </section>
            {data?.configured && (
                <section className="flex flex-col gap-3">
                    <header className="flex items-baseline justify-between">
                        <h2 className="text-sm font-semibold">Полные копии</h2>
                        <span className="text-xs text-muted-foreground">последние, новые сверху</span>
                    </header>
                    {data.backups.length === 0 ? (
                        <EmptyState title="Полных копий ещё не было" />
                    ) : (
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead>Копия</TableHead>
                                    <TableHead>Вид</TableHead>
                                    <TableHead>Состояние</TableHead>
                                    <TableHead>Начата</TableHead>
                                    <TableHead>Длительность</TableHead>
                                    <TableHead>Ошибка</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {data.backups.map((b) => (
                                    <TableRow key={b.name} data-backup={b.name}>
                                        <TableCell className="font-mono text-xs">{b.name}</TableCell>
                                        <TableCell className="text-[13px]">{b.scheduled ? "по расписанию" : "вручную"}</TableCell>
                                        <TableCell>
                                            <BackupPhaseBadge phase={b.phase} />
                                        </TableCell>
                                        <TableCell className="text-[13px]">{formatMinsk(b.startedAt)}</TableCell>
                                        <TableCell className="text-[13px] tabular-nums">{duration(b.startedAt, b.stoppedAt)}</TableCell>
                                        <TableCell className="max-w-72 text-xs text-destructive">
                                            {b.error ? (
                                                <span className="line-clamp-2" title={b.error}>
                                                    {b.error}
                                                </span>
                                            ) : (
                                                <span className="text-muted-foreground">{EMPTY}</span>
                                            )}
                                        </TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                    )}
                </section>
            )}
            {data && (data.configured || data.restores.length > 0) && (
                <section className="flex flex-col gap-3">
                    <header className="flex items-baseline justify-between">
                        <h2 className="text-sm font-semibold">Восстановления</h2>
                        <span className="text-xs text-muted-foreground">последние 20 на кластере</span>
                    </header>
                    {data.restores.length === 0 ? (
                        <EmptyState title="Базы компаний на этом кластере не восстанавливались" />
                    ) : (
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead>Арендатор</TableHead>
                                    <TableHead>На момент</TableHead>
                                    <TableHead>Как</TableHead>
                                    <TableHead>Шаг</TableHead>
                                    <TableHead>Копия</TableHead>
                                    <TableHead>Начато</TableHead>
                                    <TableHead>Ошибка</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {data.restores.map((r) => (
                                    <TableRow key={r.id} data-restore={r.id}>
                                        <TableCell>
                                            <Link to="/tenants/$id" params={{ id: r.tenantId }} className="font-mono text-xs hover:underline">
                                                {r.tenantId}
                                            </Link>
                                        </TableCell>
                                        <TableCell className="text-[13px]">{formatMinsk(r.at)}</TableCell>
                                        <TableCell className="text-[13px]">{restoreModeNames[r.mode]}</TableCell>
                                        <TableCell>
                                            <RestoreStepBadge restore={r} />
                                        </TableCell>
                                        <TableCell className="font-mono text-xs">{r.copyDatabase || EMPTY}</TableCell>
                                        <TableCell className="text-[13px]">
                                            <span className="flex flex-col">
                                                <span>{formatMinsk(r.startedAt)}</span>
                                                <span className="text-xs text-muted-foreground">{actorName(r.startedBy)}</span>
                                            </span>
                                        </TableCell>
                                        <TableCell className="max-w-72 text-xs text-destructive">
                                            {r.error ? (
                                                <span className="line-clamp-2" title={r.error}>
                                                    {r.error}
                                                </span>
                                            ) : (
                                                <span className="line-clamp-2 text-muted-foreground" title={r.progress ?? undefined}>
                                                    {r.active && r.progress ? r.progress : r.retries > 0 ? `повторов: ${r.retries}` : EMPTY}
                                                </span>
                                            )}
                                        </TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                    )}
                </section>
            )}
        </>
    );
}
