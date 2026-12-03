import * as React from "react";
import { keepPreviousData } from "@tanstack/react-query";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import { useAccessAssignmentList } from "@/api/generated/access/access";
import type { AssignmentTab } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { SearchInput } from "@/components/common/search-input";
import { formatDate } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { AdminLayout } from "./admin-layout";
import { daysUntil, inDays, untilLabel, useAccessMutations, useOrgUnits, useRoles } from "./api";
import { AssignDialog } from "./assign-dialog";
import { Badge, PrevNext } from "@/components/common/detail-ui";

export interface AssignmentsSearch {
    tab?: AssignmentTab;
    q?: string;
    role?: number;
    unit?: number;
    basis?: string;
    page?: number;
}

const PAGE = 20;

/**
 * Design A7 «Назначения»: who holds which role where and until when, on what basis. «Истекают» are the ones over within
 * two weeks; a closed or expired assignment stays in «Закрытые».
 */
export function AssignmentsPage() {
    const search = useSearch({ from: "/admin/assignments" }) as AssignmentsSearch;
    const navigate = useNavigate();
    const setSearch = (patch: Partial<AssignmentsSearch>) =>
        void navigate({ to: ".", search: ((s: AssignmentsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const [text, setText] = React.useState(search.q ?? "");
    const q = useDebounced(text.trim());
    React.useEffect(() => {
        if ((search.q ?? "") !== q) setSearch({ q: q || undefined });
    }, [q]);
    const [assigning, setAssigning] = React.useState(false);
    const roles = useRoles();
    const units = useOrgUnits();
    const { close } = useAccessMutations();
    const tab = search.tab ?? "Active";
    const page = search.page ?? 1;
    const list = useAccessAssignmentList(
        { tab, search: search.q, roleId: search.role, unitId: search.unit, basis: search.basis, page, pageSize: PAGE },
        { query: { placeholderData: keepPreviousData } },
    );
    const data = list.data;

    return (
        <AdminLayout active="assignments">
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Назначения" }]}
                title="Назначения"
                actions={<Button onClick={() => setAssigning(true)}>Назначить роль</Button>}
            />
            <UnderlineTabs
                label="Назначения"
                items={[
                    { key: "Active" as const, label: "Действуют", count: data?.counts.active },
                    { key: "Expiring" as const, label: "Истекают в 14 дней", count: data?.counts.expiring },
                    { key: "Closed" as const, label: "Закрытые", count: data?.counts.closed },
                ]}
                current={tab}
                onSelect={(t) => setSearch({ tab: t === "Active" ? undefined : t })}
            />
            <div className="flex flex-wrap items-center gap-2.5">
                <SearchInput aria-label="Поиск сотрудника" placeholder="ФИО или табельный номер" className="w-[300px]" value={text} onChange={(e) => setText(e.target.value)} />
                <FilterChip label="Роль" value={roles.data?.find((r) => r.id === search.role)?.name ?? null} onClear={() => setSearch({ role: undefined })}>
                    {(done) =>
                        (roles.data ?? [])
                            .filter((r) => r.code !== "base")
                            .map((r) => (
                                <FilterOption key={r.id} selected={r.id === search.role} onSelect={() => (setSearch({ role: r.id }), done())}>
                                    {r.name}
                                </FilterOption>
                            ))
                    }
                </FilterChip>
                <FilterChip label="Подразделение" value={units.data?.find((u) => u.id === search.unit)?.name ?? null} onClear={() => setSearch({ unit: undefined })}>
                    {(done) => (
                        <div className="max-h-80 overflow-y-auto">
                            {(units.data ?? []).map((u) => (
                                <FilterOption key={u.id} selected={u.id === search.unit} onSelect={() => (setSearch({ unit: u.id }), done())}>
                                    <span style={{ paddingLeft: (u.path.split(".").length - 1) * 12 }}>{u.name}</span>
                                </FilterOption>
                            ))}
                        </div>
                    )}
                </FilterChip>
                <FilterChip label="Основание" value={search.basis ?? null} onClear={() => setSearch({ basis: undefined })}>
                    {(done) => <BasisForm value={search.basis} onApply={(basis) => (setSearch({ basis }), done())} />}
                </FilterChip>
            </div>
            <ErrorBanner error={list.error ?? close.error} />
            {list.isLoading ? (
                <Skeleton className="h-80" />
            ) : data && data.items.length > 0 ? (
                <div className="overflow-hidden rounded-xl border bg-card">
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Сотрудник</TableHead>
                                <TableHead>Роль</TableHead>
                                <TableHead>Где</TableHead>
                                <TableHead>С</TableHead>
                                <TableHead>До</TableHead>
                                <TableHead>Основание</TableHead>
                                <TableHead className="w-12" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {data.items.map((a) => {
                                const left = a.endsOn ? daysUntil(a.endsOn) : null;
                                return (
                                    <TableRow key={a.id}>
                                        <TableCell className="py-2">
                                            <div className="font-medium">{a.employeeName}</div>
                                            <div className="text-xs text-muted-foreground">{a.employeeUnitName}</div>
                                        </TableCell>
                                        <TableCell>
                                            <Link to="/admin/roles/$roleId" params={{ roleId: String(a.roleId) }} className="hover:underline">
                                                {a.roleName}
                                            </Link>
                                        </TableCell>
                                        <TableCell>{a.where}</TableCell>
                                        <TableCell className="tabular-nums">{formatDate(a.startsOn)}</TableCell>
                                        <TableCell className="whitespace-nowrap tabular-nums">
                                            {a.state === "Closed" && a.closedAt ? `закрыто ${formatDate(a.closedAt)}` : untilLabel(a)}
                                            {a.expiresSoon && left !== null && <Badge className="ml-2 border-orange-200 bg-orange-50 text-orange-800">{inDays(left)}</Badge>}
                                        </TableCell>
                                        <TableCell className="text-muted-foreground">{a.basis}</TableCell>
                                        <TableCell>
                                            {a.actions.includes("Close") && (
                                                <DropdownMenu>
                                                    <DropdownMenuTrigger asChild>
                                                        <Button variant="ghost" size="icon" aria-label={`Действия с назначением ${a.employeeName}`}>
                                                            <MoreHorizontal />
                                                        </Button>
                                                    </DropdownMenuTrigger>
                                                    <DropdownMenuContent align="end">
                                                        <DropdownMenuItem
                                                            onSelect={() =>
                                                                a.id && close.mutate({ id: a.id }, { onSuccess: () => toast.success(`${a.employeeName}: «${a.roleName}» закрыто`) })
                                                            }
                                                        >
                                                            Закрыть назначение
                                                        </DropdownMenuItem>
                                                    </DropdownMenuContent>
                                                </DropdownMenu>
                                            )}
                                        </TableCell>
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                </div>
            ) : (
                data && <EmptyState title={search.q || search.role || search.unit || search.basis ? "Ничего не нашлось" : "Назначений нет"} />
            )}
            {data && data.total > PAGE && <PrevNext total={data.total} page={page} size={PAGE} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />}
            <AssignDialog open={assigning} onClose={() => setAssigning(false)} />
        </AdminLayout>
    );
}

function BasisForm({ value, onApply }: { value?: string; onApply: (basis?: string) => void }) {
    const [text, setText] = React.useState(value ?? "");
    return (
        <form
            className="flex items-center gap-2 p-1"
            onSubmit={(e) => {
                e.preventDefault();
                onApply(text.trim() || undefined);
            }}
        >
            <Input aria-label="Основание" autoFocus className="h-8 w-52 text-[13px]" value={text} onChange={(e) => setText(e.target.value)} placeholder="приказ, запрос, замещение" />
            <Button size="sm" type="submit">
                Применить
            </Button>
        </form>
    );
}
