import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal, Search } from "lucide-react";
import type { EmployeeDto as Employee, OrgUnitDto as OrgUnit, UnitMoveDto as UnitMove } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Box, PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { Pagination, paginate } from "@/components/common/pagination";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { Features, Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { FeatureOffBanner } from "@/features/tenant/feature-off";
import { Pill } from "@/features/parties/registers";
import { ancestors, isClosed, isWorking, plural, useEmployees, useOrgUnits, useUnitMoves, within } from "./api";
import { DismissDialog, TransferDialog } from "./employee-dialogs";
import { UnitDialog, type UnitDialogTarget } from "./unit-dialog";
import { UnitHistory } from "./unit-history";
import { UnitPayment } from "./unit-payment";

export type UnitTab = "staff" | "payment" | "history";

export interface StructureSearch {
    unit?: number;
    tab?: UnitTab;
    /** The tree's search: a unit or an employee. */
    q?: string;
    /** «Показать закрытые» units in the tree. */
    closed?: boolean;
    /** «С дочерними отделами» off: the unit's own staff only. */
    own?: boolean;
    /** «Показать уволенных». */
    dismissed?: boolean;
    page?: number;
}

/**
 * Design S1 «Структура»: the tree of units with their headcount on the left, the chosen unit on the right with its
 * staff, where its clients pay (S3) and its history (S4). Units are created and edited in a modal (S6); hiring and the
 * employee card are pages (S5, S2), a transfer and a dismissal are modals (S7, S8).
 */
export function StructurePage() {
    const search = useSearch({ from: "/structure" }) as StructureSearch;
    const navigate = useNavigate();
    const { has, hasFeature, isAdmin } = useSession();
    const canEdit = has(Roles.ReferenceAdmin);
    const units = useOrgUnits();
    const employees = useEmployees();
    const moves = useUnitMoves();
    const [dialog, setDialog] = React.useState<UnitDialogTarget | null>(null);
    const [transferring, setTransferring] = React.useState<Employee | null>(null);
    const [dismissing, setDismissing] = React.useState<Employee | null>(null);
    const paid = hasFeature(Features.OrgStructure);

    const all = units.data ?? [];
    const staff = employees.data ?? [];
    const unit = all.find((u) => u.id === search.unit) ?? all.find((u) => u.parentId === null);
    const tab = search.tab ?? "staff";
    const setSearch = (patch: Partial<StructureSearch>, replace = false) =>
        void navigate({ to: ".", search: ((s: StructureSearch) => ({ ...s, ...patch })) as never, replace });
    const open = (id: number) => setSearch({ unit: id, page: undefined });

    return (
        <div className="flex min-h-[calc(100vh-56px)] flex-col">
            <div className="border-b px-8 pt-6 pb-[18px]">
                <PageHeader
                    crumbs={[{ label: "Структура" }]}
                    title="Структура"
                    actions={
                        canEdit && (
                            <>
                                {paid && (
                                    <Button variant="outline" onClick={() => setDialog({ kind: "new", parent: unit ?? null })}>
                                        Новое подразделение
                                    </Button>
                                )}
                                <Button asChild>
                                    <Link to="/structure/hire" search={{ unit: unit?.id } as never}>
                                        Принять сотрудника
                                    </Link>
                                </Button>
                            </>
                        )
                    }
                />
            </div>
            {!paid && isAdmin && <FeatureOffBanner feature={Features.OrgStructure} className="mx-8 mt-5" />}
            <ErrorBanner error={units.error ?? employees.error} />
            {units.isLoading ? (
                <Skeleton className="m-8 h-60" />
            ) : !unit ? (
                <div className="p-8">
                    <EmptyState title="Структура пуста">
                        {canEdit && (
                            <Button variant="outline" size="sm" onClick={() => setDialog({ kind: "new", parent: null })}>
                                Создать головную организацию
                            </Button>
                        )}
                    </EmptyState>
                </div>
            ) : (
                <div className="flex grow">
                    <UnitTree
                        units={all}
                        employees={staff}
                        current={unit}
                        query={search.q ?? ""}
                        showClosed={!!search.closed}
                        onQuery={(q) => setSearch({ q: q || undefined }, true)}
                        onShowClosed={(closed) => setSearch({ closed: closed || undefined }, true)}
                        onOpen={open}
                    />
                    <main className="flex min-w-0 grow flex-col gap-4 px-7 pt-[22px] pb-7">
                        {moves.data?.[0] && <MoveStatus move={moves.data[0]} />}
                        <UnitHeader
                            unit={unit}
                            units={all}
                            employees={staff}
                            canEdit={canEdit}
                            canAdd={paid}
                            onEdit={() => setDialog({ kind: "edit", unit })}
                            onAdd={() => setDialog({ kind: "new", parent: unit })}
                        />
                        <UnderlineTabs
                            label="Вкладки подразделения"
                            items={[
                                { key: "staff" as const, label: "Сотрудники", count: staff.filter((e) => isWorking(e) && within(e.unitPath, unit.path)).length },
                                { key: "payment" as const, label: "Оплата" },
                                { key: "history" as const, label: "История" },
                            ]}
                            current={tab}
                            onSelect={(t) => setSearch({ tab: t === "staff" ? undefined : t, page: undefined })}
                        />
                        {tab === "staff" ? (
                            <UnitStaff
                                unit={unit}
                                units={all}
                                employees={staff}
                                loading={employees.isLoading}
                                search={search}
                                canEdit={canEdit}
                                onSearch={setSearch}
                                onTransfer={setTransferring}
                                onDismiss={setDismissing}
                            />
                        ) : tab === "payment" ? (
                            <UnitPayment unit={unit} canEdit={canEdit} onOpenUnit={open} />
                        ) : (
                            <UnitHistory unit={unit} employees={staff} />
                        )}
                    </main>
                </div>
            )}
            <UnitDialog target={dialog} units={all} employees={staff} onClose={() => setDialog(null)} onSaved={(u) => open(u.id)} />
            <TransferDialog employee={transferring} units={all} onClose={() => setTransferring(null)} />
            <DismissDialog employee={dismissing} onClose={() => setDismissing(null)} />
        </div>
    );
}

/** The tree with the headcount of every unit; a search shows the units and the employees it finds. */
function UnitTree({
    units,
    employees,
    current,
    query,
    showClosed,
    onQuery,
    onShowClosed,
    onOpen,
}: {
    units: OrgUnit[];
    employees: Employee[];
    current: OrgUnit;
    query: string;
    showClosed: boolean;
    onQuery: (q: string) => void;
    onShowClosed: (show: boolean) => void;
    onOpen: (id: number) => void;
}) {
    const visible = units.filter((u) => showClosed || !isClosed(u) || u.id === current.id);
    const [expanded, setExpanded] = React.useState<Set<number>>(() => new Set([...ancestors(current, units).map((u) => u.id), current.id]));
    React.useEffect(() => setExpanded((e) => new Set([...e, ...ancestors(current, units).map((u) => u.id)])), [current.id]);
    const toggle = (id: number) =>
        setExpanded((e) => {
            const next = new Set(e);
            if (!next.delete(id)) next.add(id);
            return next;
        });

    const working = employees.filter(isWorking);
    const headcount = (u: OrgUnit) => working.filter((e) => within(e.unitPath, u.path)).length;
    const children = (id: number) => visible.filter((u) => u.parentId === id);
    const term = query.trim().toLowerCase();

    const rows: { unit: OrgUnit; depth: number }[] = [];
    const walk = (u: OrgUnit, depth: number) => {
        rows.push({ unit: u, depth });
        if (expanded.has(u.id)) children(u.id).forEach((c) => walk(c, depth + 1));
    };
    visible.filter((u) => u.parentId === null).forEach((r) => walk(r, 0));

    const foundUnits = term ? visible.filter((u) => u.name.toLowerCase().includes(term) || u.code.toLowerCase().includes(term)) : [];
    const foundPeople = term ? working.filter((e) => e.fullName.toLowerCase().includes(term) || e.personnelNumber.toLowerCase().includes(term)).slice(0, 8) : [];

    return (
        <aside aria-label="Дерево подразделений" className="flex w-[300px] shrink-0 flex-col gap-3 border-r px-3 py-4">
            <label className="flex h-[34px] items-center gap-2 rounded-lg border border-input bg-card px-2.5 text-muted-foreground focus-within:ring-[3px] focus-within:ring-ring/50">
                <Search className="size-3.5 shrink-0" aria-hidden />
                <input
                    aria-label="Подразделение или сотрудник"
                    placeholder="Подразделение или сотрудник"
                    className="w-full bg-transparent text-[13px] text-foreground outline-none placeholder:text-muted-foreground"
                    value={query}
                    onChange={(e) => onQuery(e.target.value)}
                />
            </label>
            {term ? (
                <div className="flex flex-col gap-px text-[13px]">
                    {foundUnits.length === 0 && foundPeople.length === 0 && <span className="px-2 py-1.5 text-muted-foreground">Ничего не нашлось</span>}
                    {foundUnits.map((u) => (
                        <TreeRow key={u.id} unit={u} depth={0} selected={u.id === current.id} count={headcount(u)} onOpen={() => onOpen(u.id)}>
                            {u.parentId !== null && <span className="block truncate text-xs font-normal text-muted-foreground">{units.find((p) => p.id === u.parentId)?.name}</span>}
                        </TreeRow>
                    ))}
                    {foundPeople.length > 0 && <span className="mt-2 px-2 text-xs font-medium text-muted-foreground">Сотрудники</span>}
                    {foundPeople.map((e) => (
                        <Link
                            key={e.id}
                            to="/structure/employees/$employeeId"
                            params={{ employeeId: String(e.id) }}
                            className="flex flex-col rounded-[7px] px-2 py-1.5 hover:bg-zinc-200/60 dark:hover:bg-zinc-800"
                        >
                            <span className="truncate">{e.fullName}</span>
                            <span className="truncate text-xs text-muted-foreground">
                                {e.personnelNumber} · {units.find((u) => u.id === e.unitId)?.name}
                            </span>
                        </Link>
                    ))}
                </div>
            ) : (
                <div role="tree" aria-label="Подразделения" className="flex flex-col gap-px">
                    {rows.map(({ unit, depth }) => {
                        const kids = children(unit.id).length > 0;
                        return (
                            <TreeRow
                                key={unit.id}
                                unit={unit}
                                depth={depth}
                                selected={unit.id === current.id}
                                count={headcount(unit)}
                                expanded={kids ? expanded.has(unit.id) : undefined}
                                onToggle={() => toggle(unit.id)}
                                onOpen={() => (unit.id === current.id && kids ? toggle(unit.id) : onOpen(unit.id))}
                            />
                        );
                    })}
                </div>
            )}
            <label className="flex items-center gap-2 px-2 text-[13px] text-zinc-700 dark:text-zinc-300">
                <Checkbox checked={showClosed} onCheckedChange={(v) => onShowClosed(v === true)} />
                Показать закрытые
            </label>
        </aside>
    );
}

function TreeRow({
    unit,
    depth,
    selected,
    count,
    expanded,
    onToggle,
    onOpen,
    children,
}: {
    unit: OrgUnit;
    depth: number;
    selected: boolean;
    count: number;
    expanded?: boolean;
    onToggle?: () => void;
    onOpen: () => void;
    children?: React.ReactNode;
}) {
    return (
        <button
            type="button"
            role="treeitem"
            aria-selected={selected}
            aria-expanded={expanded}
            aria-current={selected ? "page" : undefined}
            onClick={onOpen}
            style={{ paddingLeft: 6 + depth * 16 }}
            className={cn(
                "flex min-h-8 items-center gap-1.5 rounded-[7px] pr-2 text-left text-[13px]",
                selected ? "bg-card font-semibold text-foreground shadow-[0_0_0_1px_var(--border)]" : "text-zinc-700 hover:bg-zinc-200/60 dark:text-zinc-300 dark:hover:bg-zinc-800",
                isClosed(unit) && !selected && "text-zinc-400 dark:text-zinc-500",
            )}
        >
            <span
                aria-hidden
                onClick={(e) => {
                    if (expanded === undefined) return;
                    e.stopPropagation();
                    onToggle?.();
                }}
                className="w-3.5 shrink-0 text-center text-[11px] text-zinc-400"
            >
                {expanded === undefined ? "" : expanded ? "▾" : "▸"}
            </span>
            <span className="min-w-0 grow py-1">
                <span className="block truncate">{unit.name}</span>
                {children}
            </span>
            <span className="tabular text-xs font-normal text-muted-foreground">{count}</span>
        </button>
    );
}

function UnitHeader({
    unit,
    units,
    employees,
    canEdit,
    canAdd,
    onEdit,
    onAdd,
}: {
    unit: OrgUnit;
    units: OrgUnit[];
    employees: Employee[];
    canEdit: boolean;
    canAdd: boolean;
    onEdit: () => void;
    onAdd: () => void;
}) {
    const path = ancestors(unit, units);
    const head = employees.find((e) => e.id === unit.headEmployeeId);
    const departments = units.filter((u) => u.parentId === unit.id && !isClosed(u)).length;
    const facts = [
        `Действует с ${formatDate(unit.validFrom)}${unit.validTo ? ` по ${formatDate(unit.validTo)}` : ""}`,
        head ? `руководитель ${head.fullName}` : "руководитель не назначен",
        departments > 0 ? `${departments} ${plural(departments, "отдел", "отдела", "отделов")}` : null,
    ].filter(Boolean);
    return (
        <div className="flex flex-wrap items-start justify-between gap-4">
            <div className="flex min-w-0 flex-col gap-1">
                {path.length > 0 && <div className="text-xs text-muted-foreground">{path.map((u) => u.name).join(" › ")}</div>}
                <div className="flex items-center gap-2.5">
                    <h2 className="text-xl font-semibold">{unit.name}</h2>
                    <span className="rounded-md border bg-card px-[7px] py-0.5 font-mono text-xs text-muted-foreground uppercase">{unit.code}</span>
                    {isClosed(unit) && <Pill>закрыто</Pill>}
                </div>
                <div className="text-[13px] text-zinc-600 dark:text-zinc-400" data-testid="unit-summary">
                    {facts.join(" · ")}
                </div>
            </div>
            {canEdit && (
                <div className="flex gap-2">
                    <Button variant="outline" onClick={onEdit}>
                        Изменить
                    </Button>
                    <DropdownMenu>
                        <DropdownMenuTrigger asChild>
                            <Button variant="outline" size="icon" className="size-9" aria-label="Ещё: добавить отдел, перенести, закрыть">
                                <MoreHorizontal />
                            </Button>
                        </DropdownMenuTrigger>
                        <DropdownMenuContent align="end">
                            {canAdd && (
                                <DropdownMenuItem disabled={isClosed(unit)} onSelect={onAdd}>
                                    Добавить отдел
                                </DropdownMenuItem>
                            )}
                            {unit.parentId !== null && <DropdownMenuItem onSelect={onEdit}>Перенести или закрыть</DropdownMenuItem>}
                        </DropdownMenuContent>
                    </DropdownMenu>
                </div>
            )}
        </div>
    );
}

function UnitStaff({
    unit,
    units,
    employees,
    loading,
    search,
    canEdit,
    onSearch,
    onTransfer,
    onDismiss,
}: {
    unit: OrgUnit;
    units: OrgUnit[];
    employees: Employee[];
    loading: boolean;
    search: StructureSearch;
    canEdit: boolean;
    onSearch: (patch: Partial<StructureSearch>, replace?: boolean) => void;
    onTransfer: (e: Employee) => void;
    onDismiss: (e: Employee) => void;
}) {
    const withChildren = !search.own;
    const rows = employees
        .filter((e) => (withChildren ? within(e.unitPath, unit.path) : e.unitId === unit.id))
        .filter((e) => search.dismissed || isWorking(e))
        .sort((a, b) => a.personnelNumber.localeCompare(b.personnelNumber));
    const page = search.page ?? 1;
    const department = (e: Employee) => (e.unitId === unit.id ? EMPTY : (units.find((u) => u.id === e.unitId)?.name ?? EMPTY));

    return (
        <div className="flex flex-col gap-3">
            <div className="flex flex-wrap items-center gap-4 text-[13px] text-zinc-700 dark:text-zinc-300">
                <label className="flex items-center gap-2">
                    <Checkbox checked={withChildren} onCheckedChange={(v) => onSearch({ own: v === true ? undefined : true, page: undefined }, true)} />С дочерними отделами
                </label>
                <label className="flex items-center gap-2">
                    <Checkbox checked={!!search.dismissed} onCheckedChange={(v) => onSearch({ dismissed: v === true ? true : undefined, page: undefined }, true)} />
                    Показать уволенных
                </label>
            </div>
            <Box className="overflow-x-auto">
                <Table aria-label="Сотрудники подразделения">
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-[90px]">Таб. №</TableHead>
                            <TableHead>ФИО</TableHead>
                            <TableHead>Должность</TableHead>
                            <TableHead>Отдел</TableHead>
                            <TableHead className="w-[140px]">В подразделении с</TableHead>
                            <TableHead className="w-11">
                                <span className="sr-only">Действия</span>
                            </TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {loading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={6}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : paginate(rows, page).map((e) => (
                                  <TableRow key={e.id} className={cn(!isWorking(e) && "text-muted-foreground")}>
                                      <TableCell className="font-mono text-xs text-zinc-600 dark:text-zinc-400">{e.personnelNumber}</TableCell>
                                      <TableCell>
                                          <Link to="/structure/employees/$employeeId" params={{ employeeId: String(e.id) }} className="font-medium hover:underline">
                                              {e.fullName}
                                          </Link>
                                          {!isWorking(e) && <Pill className="ml-2">уволен(а) {formatDate(e.dismissedOn)}</Pill>}
                                      </TableCell>
                                      <TableCell>{e.position}</TableCell>
                                      <TableCell className="text-zinc-600 dark:text-zinc-400">{department(e)}</TableCell>
                                      <TableCell className="tabular">{formatDate(e.unitSince)}</TableCell>
                                      <TableCell className="text-right">
                                          <DropdownMenu>
                                              <DropdownMenuTrigger asChild>
                                                  <Button variant="ghost" size="icon" className="size-7" aria-label={`Действия с ${e.personnelNumber}: изменить, перевести, уволить`}>
                                                      <MoreHorizontal />
                                                  </Button>
                                              </DropdownMenuTrigger>
                                              <DropdownMenuContent align="end">
                                                  <DropdownMenuItem asChild>
                                                      <Link to="/structure/employees/$employeeId" params={{ employeeId: String(e.id) }}>
                                                          {canEdit ? "Изменить" : "Открыть"}
                                                      </Link>
                                                  </DropdownMenuItem>
                                                  {canEdit && isWorking(e) && (
                                                      <>
                                                          <DropdownMenuItem onSelect={() => onTransfer(e)}>Перевести</DropdownMenuItem>
                                                          <DropdownMenuItem className="text-destructive" onSelect={() => onDismiss(e)}>
                                                              Уволить
                                                          </DropdownMenuItem>
                                                      </>
                                                  )}
                                              </DropdownMenuContent>
                                          </DropdownMenu>
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {!loading && rows.length === 0 && <EmptyState title="В подразделении никто не работает" />}
            </Box>
            <Pagination total={rows.length} page={page} onPage={(p) => onSearch({ page: p > 1 ? p : undefined })} />
        </div>
    );
}

/** ORG-11: the last move: running while the records of every module follow the tree, then how many moved. */
function MoveStatus({ move }: { move: UnitMove }) {
    const running = !move.completedAt;
    if (!running && move.completedAt && Date.now() - new Date(move.completedAt).getTime() > 24 * 3600 * 1000) return null;
    return (
        <div
            role="status"
            data-testid="unit-move-status"
            className={cn(
                "rounded-[10px] px-3.5 py-2.5 text-[13px]",
                running ? "border border-orange-200 bg-orange-50 text-orange-800 dark:border-orange-900 dark:bg-orange-950 dark:text-orange-200" : "bg-zinc-100 text-zinc-700 dark:bg-zinc-800 dark:text-zinc-300",
            )}
        >
            {running ? (
                <>Перенос «{move.unitName}»: пересчитываем пути у записей всех разделов. До окончания сотрудники подразделения видят данные как раньше.</>
            ) : (
                <>
                    «{move.unitName}» перенесено {formatMoment(move.completedAt)}, записей пересчитано: {move.records ?? 0}.
                </>
            )}
        </div>
    );
}
