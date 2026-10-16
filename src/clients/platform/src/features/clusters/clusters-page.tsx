import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { useClusterList } from "@/api/generated/clusters/clusters";
import type { ClusterTier } from "@/api/generated/model";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Kpi } from "@/components/common/kpi";
import { PageTitle } from "@/components/common/page";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatBytes, formatNumber } from "@/lib/format";
import { clusterTierFilters } from "@/lib/labels";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { ClusterDialog } from "./cluster-dialog";
import { ClusterStateBadge, Meter, TierBadge } from "./cluster-parts";

const tiers: ClusterTier[] = ["Shared", "Dedicated", "TenantServer"];

export interface ClustersSearch {
    tier?: ClusterTier;
}

export const isClusterTier = (value: unknown): value is ClusterTier => typeof value === "string" && (tiers as string[]).includes(value);

/** C1: the registry of the database clusters, what each answers now, and where the new companies go. */
export function ClustersPage() {
    const search = useSearch({ from: "/clusters" });
    const navigate = useNavigate({ from: "/clusters" });
    const { manageClusters } = useSession();
    const clusters = useClusterList();
    const [creating, setCreating] = React.useState(false);
    const all = clusters.data ?? [];
    const rows = all.filter((c) => !search.tier || c.tier === search.tier);
    const count = (tier?: ClusterTier) => all.filter((c) => !tier || c.tier === tier).length;
    const byTier = (tier: ClusterTier) => all.filter((c) => c.tier === tier);
    const databases = (tier?: ClusterTier) => all.filter((c) => !tier || c.tier === tier).reduce((n, c) => n + c.databases, 0);
    const size = all.reduce((n, c) => n + c.health.sizeBytes, 0);
    const disk = all.reduce((n, c) => n + (c.diskGb ?? 0), 0);
    const reachable = all.filter((c) => c.health.reachable).length;
    const next = all.find((c) => c.nextForNewTenants);

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Кластеры баз">
                {manageClusters && (
                    <Button onClick={() => setCreating(true)}>
                        <Plus aria-hidden />
                        Новый кластер
                    </Button>
                )}
            </PageTitle>
            <div className="flex flex-col gap-5 px-6">
                <p className="-mt-2 text-[13px] text-muted-foreground">Серверы PostgreSQL, на которых лежат базы компаний. Состояние спрашивается у каждого при открытии страницы.</p>
                <ErrorBanner error={clusters.error} />
                {clusters.isLoading ? (
                    <div className="grid grid-cols-4 gap-4">
                        {[0, 1, 2, 3].map((i) => (
                            <Skeleton key={i} className="h-[104px] rounded-xl" />
                        ))}
                    </div>
                ) : (
                    <div className="grid grid-cols-4 gap-4">
                        <Kpi
                            label="Кластеры"
                            value={all.length}
                            hint={`общих ${byTier("Shared").length}, выделенных ${byTier("Dedicated").length}, у арендаторов ${byTier("TenantServer").length}`}
                        />
                        <Kpi
                            label="Базы арендаторов"
                            value={databases()}
                            hint={`на общих ${databases("Shared")}, выделенных ${databases("Dedicated")}, у арендаторов ${databases("TenantServer")}`}
                        />
                        <Kpi label="Занято на дисках" value={formatBytes(size)} hint={disk > 0 ? `из ${formatNumber(disk)} ГБ по реестру` : "базы компаний, без служебных"} />
                        <Kpi label="На связи" value={`${reachable} из ${all.length}`} hint={reachable < all.length ? "есть кластеры без связи" : "все кластеры ответили"} accent={reachable < all.length} />
                    </div>
                )}
                <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Уровень">
                    {[undefined, ...tiers].map((tier) => {
                        const active = search.tier === tier;
                        return (
                            <button
                                key={tier ?? "all"}
                                type="button"
                                aria-pressed={active}
                                onClick={() => void navigate({ search: { tier } })}
                                className={cn(
                                    "h-8 rounded-full border px-3 text-[13px] outline-none hover:bg-accent focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    active && "border-foreground bg-foreground text-background hover:bg-foreground",
                                )}
                            >
                                {tier ? clusterTierFilters[tier] : "Все"} · {count(tier)}
                            </button>
                        );
                    })}
                </div>
                {clusters.isLoading ? (
                    <Skeleton className="h-64 rounded-lg" />
                ) : rows.length === 0 ? (
                    <EmptyState title={search.tier ? "Таких кластеров нет" : "Кластеров пока нет"} />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Кластер</TableHead>
                                <TableHead>Уровень</TableHead>
                                <TableHead>PostgreSQL</TableHead>
                                <TableHead>Базы</TableHead>
                                <TableHead>Соединения</TableHead>
                                <TableHead className="text-right">Размер</TableHead>
                                <TableHead>Состояние</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((c) => (
                                <TableRow
                                    key={c.id}
                                    data-cluster={c.id}
                                    className="h-16 cursor-pointer hover:bg-accent/60"
                                    onClick={() => void navigate({ to: "/clusters/$id", params: { id: c.id } })}
                                >
                                    <TableCell>
                                        <span className="flex flex-col gap-0.5">
                                            <span className="flex items-center gap-2">
                                                <Link to="/clusters/$id" params={{ id: c.id }} className="font-mono text-[13px] font-medium hover:underline" onClick={(e) => e.stopPropagation()}>
                                                    {c.id}
                                                </Link>
                                                {c.nextForNewTenants && (
                                                    <span className="rounded-full bg-orange-50 px-1.5 py-0.5 text-[11px] font-medium text-orange-700" title="Новая компания будет создана здесь">
                                                        сюда идут новые
                                                    </span>
                                                )}
                                            </span>
                                            <span className="text-xs text-muted-foreground">
                                                {c.name}
                                                {c.location && ` · ${c.location}`}
                                            </span>
                                        </span>
                                    </TableCell>
                                    <TableCell>
                                        <span className="flex flex-col items-start gap-0.5">
                                            <TierBadge tier={c.tier} />
                                            {c.tier === "Shared" && !c.acceptsTenants && <span className="text-xs text-muted-foreground">новых не принимает</span>}
                                        </span>
                                    </TableCell>
                                    <TableCell className="font-mono text-xs">{c.health.version ?? EMPTY}</TableCell>
                                    <TableCell>
                                        <Meter value={c.databases} max={c.maxDatabases} label={`Базы на ${c.id}`} />
                                    </TableCell>
                                    <TableCell>
                                        {c.health.reachable ? <Meter value={c.health.connections} max={c.health.maxConnections} label={`Соединения на ${c.id}`} /> : EMPTY}
                                    </TableCell>
                                    <TableCell className="text-right text-[13px] tabular-nums">
                                        {c.health.reachable ? formatBytes(c.health.sizeBytes) : EMPTY}
                                        {c.diskGb != null && <span className="text-muted-foreground"> / {formatNumber(c.diskGb)} ГБ</span>}
                                    </TableCell>
                                    <TableCell>
                                        <ClusterStateBadge health={c.health} />
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
                {!clusters.isLoading && (
                    <section className="flex flex-col gap-1.5 rounded-xl border bg-card px-5 py-4 text-[13px]">
                        <h2 className="text-sm font-semibold">Куда идут новые базы</h2>
                        <p className="text-muted-foreground">
                            На общий кластер, который принимает компании и где есть место; из таких берётся наименее заполненный по доле баз от предела. Выделенные кластеры и серверы арендаторов держат одну базу:
                            компанию туда переносят с её карточки.
                        </p>
                        <p>
                            {next ? (
                                <>
                                    Сейчас это{" "}
                                    <Link to="/clusters/$id" params={{ id: next.id }} className="font-mono font-medium hover:underline">
                                        {next.id}
                                    </Link>{" "}
                                    ({next.databases} из {next.maxDatabases} баз).
                                </>
                            ) : (
                                <span className="text-destructive">Сейчас некуда: ни один общий кластер не принимает компании или на них нет места. Добавьте кластер или разрешите приём.</span>
                            )}
                        </p>
                    </section>
                )}
            </div>
            {creating && <ClusterDialog open onOpenChange={(open) => !open && setCreating(false)} />}
        </div>
    );
}
