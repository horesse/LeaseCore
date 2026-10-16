import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Plus } from "lucide-react";
import { useTenantList } from "@/api/generated/tenants/tenants";
import { usePlanList } from "@/api/generated/plans/plans";
import type { TenantRowDto, TenantStatus } from "@/api/generated/model";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { SearchInput } from "@/components/common/search-input";
import { StatusBadge, TenantMark } from "@/components/common/status-badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney } from "@/lib/format";
import { statusNames } from "@/lib/labels";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";

const filters: TenantStatus[] = ["Active", "Trial", "Grace", "Suspended", "Provisioning", "Disabled"];
const provisioningSteps = ["Database", "Organization", "LeaseCore"];

/** «шаг 2 из 3» or «ошибка» for a company being prepared. */
export function provisioningExtra(row: Pick<TenantRowDto, "provisioning" | "provisioningError">) {
    if (row.provisioningError) return "ошибка";
    if (!row.provisioning) return null;
    return `шаг ${provisioningSteps.indexOf(row.provisioning) + 1} из ${provisioningSteps.length}`;
}

/** T2: every company with its status, plan and monthly amount; chips filter by status, the header search by name. */
export function TenantsPage() {
    const search = useSearch({ from: "/tenants" });
    const navigate = useNavigate({ from: "/tenants" });
    const { manageTenants } = useSession();
    const plans = usePlanList();
    // The status filters on the page, so every chip shows its count.
    const tenants = useTenantList({ q: search.q, plan: search.plan });
    const rows = (tenants.data ?? []).filter((t) => !search.status || t.status === search.status);
    const count = (status?: TenantStatus) => (tenants.data ?? []).filter((t) => !status || t.status === status).length;

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Арендаторы">
                {manageTenants && (
                    <Button asChild>
                        <Link to="/tenants/new">
                            <Plus aria-hidden />
                            Новый арендатор
                        </Link>
                    </Button>
                )}
            </PageTitle>
            <div className="flex flex-col gap-4 px-6">
                <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Статус">
                    {[undefined, ...filters].map((status) => {
                        const n = count(status);
                        if (status && n === 0 && search.status !== status) return null;
                        const active = search.status === status;
                        return (
                            <button
                                key={status ?? "all"}
                                type="button"
                                aria-pressed={active}
                                onClick={() => void navigate({ search: (s) => ({ ...s, status }) })}
                                className={cn(
                                    "h-8 rounded-full border px-3 text-[13px] outline-none hover:bg-accent focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                    active && "border-foreground bg-foreground text-background hover:bg-foreground",
                                )}
                            >
                                {status ? statusNames[status] : "Все"} · {n}
                            </button>
                        );
                    })}
                    <span className="grow" />
                    <NativeSelect
                        dense
                        aria-label="Тариф"
                        className="w-48"
                        value={search.plan ?? ""}
                        onChange={(e) => void navigate({ search: (s) => ({ ...s, plan: e.target.value || undefined }) })}
                    >
                        <option value="">Все тарифы</option>
                        {plans.data?.map((p) => (
                            <option key={p.code} value={p.code}>
                                {p.name}
                            </option>
                        ))}
                    </NativeSelect>
                    <SearchInput
                        aria-label="Код или название"
                        placeholder="Код или название"
                        className="w-64"
                        defaultValue={search.q}
                        key={search.q}
                        onKeyDown={(e) => {
                            if (e.key === "Enter") void navigate({ search: (s) => ({ ...s, q: e.currentTarget.value.trim() || undefined }) });
                        }}
                    />
                </div>
                <ErrorBanner error={tenants.error} />
                {tenants.isLoading ? (
                    <Skeleton className="h-64 rounded-lg" />
                ) : rows.length === 0 ? (
                    <EmptyState title={search.q || search.status || search.plan ? "Под фильтр никто не подходит" : "Арендаторов пока нет"}>
                        {manageTenants && !search.q && (
                            <Button asChild variant="outline">
                                <Link to="/tenants/new">Создать первого</Link>
                            </Button>
                        )}
                    </EmptyState>
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Арендатор</TableHead>
                                <TableHead>Статус</TableHead>
                                <TableHead>Тариф</TableHead>
                                <TableHead>Кластер</TableHead>
                                <TableHead className="text-right">Функции</TableHead>
                                <TableHead className="text-right">BYN/мес</TableHead>
                                <TableHead>Создан</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((t) => (
                                <TableRow key={t.id} className="h-14 cursor-pointer hover:bg-accent/60" onClick={() => void navigate({ to: "/tenants/$id", params: { id: t.id } })}>
                                    <TableCell>
                                        <span className="flex items-center gap-3">
                                            <TenantMark name={t.name} />
                                            <span className="flex flex-col">
                                                <Link to="/tenants/$id" params={{ id: t.id }} className="font-medium hover:underline" onClick={(e) => e.stopPropagation()}>
                                                    {t.name}
                                                </Link>
                                                <span className="font-mono text-xs text-muted-foreground">{t.id}</span>
                                            </span>
                                        </span>
                                    </TableCell>
                                    <TableCell>
                                        <span className="flex flex-wrap items-center gap-1.5">
                                            <StatusBadge status={t.status} extra={provisioningExtra(t)} />
                                            {t.maintenance && (
                                                <span
                                                    title={t.maintenance}
                                                    className="inline-flex items-center rounded-full border border-amber-200 bg-amber-50 px-2 py-0.5 text-xs font-medium whitespace-nowrap text-amber-800"
                                                >
                                                    Обслуживание
                                                </span>
                                            )}
                                        </span>
                                    </TableCell>
                                    <TableCell>{t.planName}</TableCell>
                                    <TableCell>
                                        <Link
                                            to="/clusters/$id"
                                            params={{ id: t.cluster }}
                                            className="font-mono text-xs text-muted-foreground hover:text-foreground hover:underline"
                                            onClick={(e) => e.stopPropagation()}
                                        >
                                            {t.cluster}
                                        </Link>
                                    </TableCell>
                                    <TableCell className="text-right tabular-nums">{t.features.length}</TableCell>
                                    <TableCell className="text-right font-mono text-xs">{formatMoney(t.monthlyAmount)}</TableCell>
                                    <TableCell className="text-muted-foreground">{formatDate(t.createdAt)}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
                {rows.length > 0 && <p className="text-xs text-muted-foreground">Показано {rows.length} из {tenants.data?.length ?? 0}</p>}
            </div>
        </div>
    );
}
