import * as React from "react";
import { Link, useParams, useSearch } from "@tanstack/react-router";
import { ArrowRight, MoreHorizontal } from "lucide-react";
import { useClusterGet } from "@/api/generated/clusters/clusters";
import type { MoveDto } from "@/api/generated/model";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { StatusBadge } from "@/components/common/status-badge";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatBytes, formatMoment, formatNumber } from "@/lib/format";
import { actorName } from "@/lib/labels";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { ClusterBackups } from "./cluster-backups";
import { ClusterDialog, ConnectionDialog, DeleteClusterDialog, SitesDialog } from "./cluster-dialog";
import { ClusterSettings } from "./cluster-settings";
import { Bar, ClusterStateBadge, FillBox, MoveStepBadge, Pill, TierBadge, percentOf } from "./cluster-parts";

export const clusterTabs = [
    { id: "overview", label: "Обзор" },
    { id: "settings", label: "Параметры" },
] as const;

export type ClusterTab = (typeof clusterTabs)[number]["id"];

function Section({ title, aside, children }: { title: string; aside?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section className="flex flex-col rounded-xl border bg-card">
            <header className="flex h-12 items-center justify-between border-b px-5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {aside}
            </header>
            {children}
        </section>
    );
}

/** A heading over a table: the table brings its own frame (design rules «Списки и таблицы»). */
function TableSection({ title, aside, children }: { title: string; aside?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-3">
            <header className="flex items-baseline justify-between">
                <h2 className="text-sm font-semibold">{title}</h2>
                {aside}
            </header>
            {children}
        </section>
    );
}

function ClusterLink({ id, here }: { id: string; here: string }) {
    return id === here ? (
        <span className="font-mono text-xs font-medium">{id}</span>
    ) : (
        <Link to="/clusters/$id" params={{ id }} className="font-mono text-xs hover:underline">
            {id}
        </Link>
    );
}

function MoveRow({ move, here }: { move: MoveDto; here: string }) {
    return (
        <TableRow data-move={move.id}>
            <TableCell>
                <Link to="/tenants/$id" params={{ id: move.tenantId }} className="font-mono text-xs hover:underline">
                    {move.tenantId}
                </Link>
            </TableCell>
            <TableCell>
                <span className="flex items-center gap-1.5">
                    <ClusterLink id={move.fromCluster} here={here} />
                    <ArrowRight className="size-3.5 text-muted-foreground" aria-hidden />
                    <ClusterLink id={move.toCluster} here={here} />
                </span>
            </TableCell>
            <TableCell>
                <MoveStepBadge move={move} />
            </TableCell>
            <TableCell className="text-[13px] tabular-nums">{move.tables > 0 ? `${move.copied} / ${move.tables}` : EMPTY}</TableCell>
            <TableCell className="text-[13px]">
                <span className="flex flex-col">
                    <span>{formatMoment(move.startedAt)}</span>
                    <span className="text-xs text-muted-foreground">{actorName(move.startedBy)}</span>
                </span>
            </TableCell>
            <TableCell className="text-[13px]">{formatMoment(move.finishedAt)}</TableCell>
            <TableCell className="max-w-72 text-xs text-destructive">
                {move.error ? (
                    <span className="line-clamp-2" title={move.error}>
                        {move.error}
                    </span>
                ) : (
                    <span className="text-muted-foreground">{move.retries > 0 ? `повторов: ${move.retries}` : EMPTY}</span>
                )}
            </TableCell>
        </TableRow>
    );
}

/** C2: a cluster's record and state, the companies' databases on it and the moves to and from it. */
export function ClusterPage() {
    const { id } = useParams({ from: "/clusters/$id" });
    const { tab = "overview" } = useSearch({ from: "/clusters/$id" });
    const { manageClusters } = useSession();
    const card = useClusterGet(id, { query: { refetchInterval: (q) => (q.state.data?.moves.some((m) => m.active) ? 5000 : false) } });
    const [dialog, setDialog] = React.useState<"edit" | "connection" | "sites" | "delete" | null>(null);
    const close = (open: boolean) => !open && setDialog(null);
    const data = card.data;

    if (card.error) {
        return (
            <div className="flex flex-col">
                <Breadcrumbs items={[{ label: "Кластеры баз", to: "/clusters" }, { label: id }]} />
                <div className="p-6">
                    <ErrorBanner error={card.error} />
                </div>
            </div>
        );
    }

    if (!data) {
        return (
            <div className="flex flex-col gap-4 p-6">
                <Skeleton className="h-20 rounded-xl" />
                <Skeleton className="h-64 rounded-xl" />
            </div>
        );
    }

    const c = data.cluster;
    const h = c.health;
    const diskBytes = c.diskGb != null ? c.diskGb * 1024 ** 3 : null;

    return (
        <div className="flex flex-col pb-8">
            <Breadcrumbs items={[{ label: "Кластеры баз", to: "/clusters" }, { label: c.id }]} />
            <div className="flex items-start gap-4 px-6 pt-5 pb-4">
                <div className="flex min-w-0 grow flex-col gap-1">
                    <div className="flex items-center gap-3">
                        <h1 className="truncate text-[22px] font-semibold tracking-tight">{c.name}</h1>
                        <ClusterStateBadge health={h} />
                    </div>
                    <p className="flex flex-wrap items-center gap-2 text-[13px] text-muted-foreground">
                        <span className="font-mono">{c.id}</span>·
                        <TierBadge tier={c.tier} />·<span>PostgreSQL {h.version ?? EMPTY}</span>
                        {c.location && <>· <span>{c.location}</span></>}
                        {c.nextForNewTenants && (
                            <span className="rounded-full bg-orange-50 px-1.5 py-0.5 text-[11px] font-medium text-orange-700">сюда идут новые</span>
                        )}
                        {c.tier === "Shared" && !c.acceptsTenants && <span>· новых компаний не принимает</span>}
                    </p>
                    <p className="text-[13px] text-muted-foreground">
                        Подключение: {c.connection ? <span className="font-mono text-foreground">{c.connection}</span> : "из конфигурации"} · Пул:{" "}
                        {c.pooler ? (
                            <>
                                <span className="font-mono text-foreground">{c.pooler}</span>
                                {!c.poolerRegistered && " (из конфигурации)"}
                            </>
                        ) : (
                            "нет, компании подключаются к серверу напрямую"
                        )}
                    </p>
                    <p className="text-[13px] text-muted-foreground">
                        Файлы: <Site value={c.storage} registered={c.storageRegistered} /> · Поиск: <Site value={c.search} registered={c.searchRegistered} />
                    </p>
                    {c.note && <p className="text-[13px]">{c.note}</p>}
                </div>
                {manageClusters && (
                    <div className="flex items-center gap-2">
                        <Button variant="outline" onClick={() => setDialog("edit")}>
                            Изменить
                        </Button>
                        <DropdownMenu>
                            <DropdownMenuTrigger asChild>
                                <Button variant="outline" size="icon" aria-label="Ещё действия">
                                    <MoreHorizontal aria-hidden />
                                </Button>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align="end" className="w-56">
                                <DropdownMenuItem onSelect={() => setDialog("connection")}>Подключение и пул</DropdownMenuItem>
                                <DropdownMenuItem onSelect={() => setDialog("sites")}>Места файлов и поиска</DropdownMenuItem>
                                <DropdownMenuSeparator />
                                <DropdownMenuItem onSelect={() => setDialog("delete")} className="text-destructive">
                                    Удалить кластер
                                </DropdownMenuItem>
                            </DropdownMenuContent>
                        </DropdownMenu>
                    </div>
                )}
            </div>
            <nav className="flex gap-1 border-b px-6" aria-label="Разделы кластера">
                {clusterTabs.map((x) => (
                    <Link
                        key={x.id}
                        to="/clusters/$id"
                        params={{ id }}
                        search={{ tab: x.id === "overview" ? undefined : x.id }}
                        aria-current={tab === x.id ? "page" : undefined}
                        className={cn(
                            "-mb-px flex items-center gap-1.5 border-b-2 border-transparent px-2.5 pt-1 pb-2.5 text-sm text-muted-foreground hover:text-foreground",
                            tab === x.id && "border-foreground font-medium text-foreground",
                        )}
                    >
                        {x.label}
                    </Link>
                ))}
            </nav>
            <div className="flex flex-col gap-4 px-6 pt-5">
                {tab === "settings" && <ClusterSettings clusterId={c.id} canManage={manageClusters} />}
                {tab === "overview" && (
                    <>
                        <Section title="Заполненность">
                            <div className="grid grid-cols-3 gap-3 px-5 py-4">
                                <FillBox
                                    label="Базы"
                                    value={formatNumber(c.databases)}
                                    max={formatNumber(c.maxDatabases)}
                                    hint={<Bar percent={percentOf(c.databases, c.maxDatabases)} label="Базы" />}
                                />
                                <FillBox
                                    label="Соединения"
                                    value={h.reachable ? formatNumber(h.connections) : EMPTY}
                                    max={h.reachable ? formatNumber(h.maxConnections) : null}
                                    hint={
                                        h.reachable ? (
                                            <Bar percent={percentOf(h.connections, h.maxConnections)} label="Соединения" />
                                        ) : (
                                            <span className="text-xs text-muted-foreground">кластер не ответил</span>
                                        )
                                    }
                                />
                                <FillBox
                                    label="Диск под базы компаний"
                                    value={h.reachable ? formatBytes(h.sizeBytes) : EMPTY}
                                    max={c.diskGb != null ? `${formatNumber(c.diskGb)} ГБ` : null}
                                    hint={
                                        diskBytes && h.reachable ? (
                                            <Bar percent={percentOf(h.sizeBytes, diskBytes)} label="Диск" />
                                        ) : (
                                            <span className="text-xs text-muted-foreground">{c.diskGb == null ? "объём диска в реестре не указан" : "кластер не ответил"}</span>
                                        )
                                    }
                                />
                            </div>
                            {h.reachable && h.walLevel !== "logical" && (
                                <p className="border-t px-5 py-3 text-[13px] text-amber-800">
                                    wal_level = {h.walLevel ?? "?"}: логическая репликация выключена, компании с этого кластера не перенести.
                                </p>
                            )}
                            {!h.reachable && h.error && <p className="border-t px-5 py-3 text-[13px] text-destructive">Нет связи: {h.error}</p>}
                        </Section>
                        <TableSection title="Базы на кластере" aside={<span className="text-xs text-muted-foreground">{c.databases} из {c.maxDatabases}</span>}>
                            {data.databases.length === 0 ? (
                                <EmptyState title="Баз компаний на кластере нет" />
                            ) : (
                                <Table>
                                    <TableHeader>
                                        <TableRow>
                                            <TableHead>База</TableHead>
                                            <TableHead>Арендатор</TableHead>
                                            <TableHead className="text-right">Размер</TableHead>
                                            <TableHead className="text-right">Соединения</TableHead>
                                            <TableHead>Статус</TableHead>
                                        </TableRow>
                                    </TableHeader>
                                    <TableBody>
                                        {data.databases.map((d) => (
                                            <TableRow key={d.tenantId} data-database={d.database}>
                                                <TableCell>
                                                    <span className="flex items-center gap-2">
                                                        <span className="font-mono text-xs">{d.database}</span>
                                                        {d.readOnly && <Pill tone="amber">Только чтение</Pill>}
                                                    </span>
                                                </TableCell>
                                                <TableCell>
                                                    <Link to="/tenants/$id" params={{ id: d.tenantId }} className="font-medium hover:underline">
                                                        {d.tenantName}
                                                    </Link>
                                                </TableCell>
                                                <TableCell className="text-right text-[13px] tabular-nums">{formatBytes(d.sizeBytes)}</TableCell>
                                                <TableCell className="text-right text-[13px] tabular-nums">{formatNumber(d.connections)}</TableCell>
                                                <TableCell>
                                                    <span className="flex flex-col items-start gap-0.5">
                                                        <StatusBadge status={d.status} />
                                                        {d.maintenance && (
                                                            <span className="max-w-64 truncate text-xs text-amber-800" title={d.maintenance}>
                                                                Обслуживание: {d.maintenance}
                                                            </span>
                                                        )}
                                                    </span>
                                                </TableCell>
                                            </TableRow>
                                        ))}
                                    </TableBody>
                                </Table>
                            )}
                        </TableSection>
                        <TableSection title="Переносы" aside={<span className="text-xs text-muted-foreground">последние 20, на кластер и с него</span>}>
                            {data.moves.length === 0 ? (
                                <EmptyState title="Компании на этот кластер и с него не переносились" />
                            ) : (
                                <Table>
                                    <TableHeader>
                                        <TableRow>
                                            <TableHead>Арендатор</TableHead>
                                            <TableHead>Откуда → куда</TableHead>
                                            <TableHead>Шаг</TableHead>
                                            <TableHead>Таблицы</TableHead>
                                            <TableHead>Начат</TableHead>
                                            <TableHead>Закончен</TableHead>
                                            <TableHead>Ошибка</TableHead>
                                        </TableRow>
                                    </TableHeader>
                                    <TableBody>
                                        {data.moves.map((m) => (
                                            <MoveRow key={m.id} move={m} here={c.id} />
                                        ))}
                                    </TableBody>
                                </Table>
                            )}
                        </TableSection>
                        <ClusterBackups clusterId={c.id} canManage={manageClusters} />
                    </>
                )}
            </div>
            {dialog === "edit" && <ClusterDialog cluster={c} open onOpenChange={close} />}
            {dialog === "connection" && <ConnectionDialog cluster={c} open onOpenChange={close} />}
            {dialog === "sites" && <SitesDialog cluster={c} open onOpenChange={close} />}
            {dialog === "delete" && <DeleteClusterDialog cluster={c} open onOpenChange={close} />}
        </div>
    );
}

/** Where the companies' files or search on the cluster are: its own place, the configuration's, or the shared one. */
function Site({ value, registered }: { value?: string | null; registered: boolean }) {
    if (!value) return <>общие стенда</>;
    return (
        <>
            <span className="font-mono text-foreground">{value}</span>
            {!registered && " (из конфигурации)"}
        </>
    );
}
