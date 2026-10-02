import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal, Plus } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { auditSearch } from "@/api/generated/audit/audit";
import { useEmployeeList } from "@/api/generated/employees/employees";
import type { EmployeeDto as Employee, OrgUnitDto as OrgUnit, UnitMoveDto as UnitMove } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs } from "@/components/common/page";
import { SearchInput } from "@/components/common/search-input";
import { formatDate, formatMoment, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { AuditTable } from "@/features/audit/audit-table";
import { depthOf, useOrgUnitMutations, useOrgUnits, useUnitMoves } from "./api";
import { UnitPaymentTab } from "./unit-payment-tab";

type UnitTab = "staff" | "payment" | "history";

const tabs: { id: UnitTab; label: string }[] = [
    { id: "staff", label: "Сотрудники" },
    { id: "payment", label: "Оплата" },
    { id: "history", label: "История" },
];

const isClosed = (u: OrgUnit) => !!u.validTo && u.validTo <= today();

/**
 * ORG-1: the org tree (design «Оргструктура», boards O1 and O2): the tree on the left, the chosen unit on the right with
 * its employees, payment methods (ORG-16) and history. The unit itself is edited in a side panel.
 */
export function OrgUnitsPage() {
    const search = useSearch({ from: "/admin/org-units" }) as { q?: string; unit?: number; tab?: UnitTab };
    const navigate = useNavigate();
    const { has } = useSession();
    const units = useOrgUnits();
    const employees = useEmployeeList();
    const [creating, setCreating] = React.useState<OrgUnit | "root" | null>(null);
    const [moving, setMoving] = React.useState<OrgUnit | null>(null);
    const [editing, setEditing] = React.useState<OrgUnit | null>(null);
    const moves = useUnitMoves();
    const latest = moves.data?.[0];
    const canEdit = has(Roles.ReferenceAdmin);

    const all = units.data ?? [];
    const unit = all.find((u) => u.id === search.unit) ?? all[0];
    const tab = search.tab ?? "staff";
    const open = (id: number, next?: UnitTab) => void navigate({ to: ".", search: { ...search, unit: id, tab: next ?? search.tab } as never });
    const staff = (u: OrgUnit) => (employees.data ?? []).filter((e) => e.unitId === u.id && !e.dismissedOn);

    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Оргструктура" }, ...(unit ? [{ label: unit.name }] : [])]} />
            <ErrorBanner error={units.error} />
            {units.isLoading ? (
                <Skeleton className="m-6 h-40" />
            ) : all.length === 0 ? (
                <div className="p-6">
                    <EmptyState title="Оргструктура пуста">
                        {canEdit && (
                            <Button variant="outline" size="sm" onClick={() => setCreating("root")}>
                                Создать головную организацию
                            </Button>
                        )}
                    </EmptyState>
                </div>
            ) : (
                <div className="flex min-h-[calc(100vh-56px)]">
                    <UnitTree units={all} current={unit} query={search.q ?? ""} onQuery={(q) => void navigate({ to: ".", search: { ...search, q: q || undefined } as never, replace: true })} onOpen={open}>
                        {canEdit && (
                            <Button variant="dashed" size="sm" className="mt-3 w-full" onClick={() => setCreating(unit)}>
                                <Plus />
                                Новое подразделение
                            </Button>
                        )}
                    </UnitTree>
                    {unit && (
                        <div className="flex min-w-0 grow flex-col gap-4 px-7 py-5">
                            {latest && <MoveStatus move={latest} />}
                            <div className="flex items-end justify-between gap-4">
                                <div className="flex min-w-0 flex-col gap-1">
                                    <div className="flex items-center gap-2">
                                        <h1 className="text-[22px] font-semibold tracking-tight">{unit.name}</h1>
                                        {isClosed(unit) && <Badge variant="outline">закрыто</Badge>}
                                    </div>
                                    <span className="text-[13px] text-muted-foreground" data-testid="unit-summary">
                                        <span className="font-mono">{unit.path}</span>
                                        {unit.parentId !== null && ` · входит в «${all.find((p) => p.id === unit.parentId)?.name}»`}
                                        {` · действует с ${formatDate(unit.validFrom)}, ${unit.validTo ? `по ${formatDate(unit.validTo)}` : "бессрочно"}`}
                                        {` · сотрудников: ${staff(unit).length}`}
                                    </span>
                                </div>
                                {canEdit && (
                                    <div className="flex shrink-0 gap-2">
                                        <Button variant="outline" onClick={() => setEditing(unit)}>
                                            Изменить
                                        </Button>
                                        <DropdownMenu>
                                            <DropdownMenuTrigger asChild>
                                                <Button variant="outline" size="icon" className="size-9" aria-label={`Действия с ${unit.name}`}>
                                                    <MoreHorizontal />
                                                </Button>
                                            </DropdownMenuTrigger>
                                            <DropdownMenuContent align="end">
                                                <DropdownMenuItem onSelect={() => setCreating(unit)} disabled={isClosed(unit)}>
                                                    Добавить дочернее
                                                </DropdownMenuItem>
                                                {unit.parentId !== null && (
                                                    <DropdownMenuItem onSelect={() => setMoving(unit)} disabled={latest ? !latest.completedAt : false}>
                                                        Перенести
                                                    </DropdownMenuItem>
                                                )}
                                            </DropdownMenuContent>
                                        </DropdownMenu>
                                    </div>
                                )}
                            </div>
                            <div role="tablist" aria-label="Разделы подразделения" className="flex gap-1 border-b">
                                {tabs.map((t) => (
                                    <button
                                        key={t.id}
                                        type="button"
                                        role="tab"
                                        aria-selected={tab === t.id}
                                        onClick={() => open(unit.id, t.id)}
                                        className={cn(
                                            "-mb-px border-b-2 border-transparent px-3 pb-2.5 text-sm text-muted-foreground hover:text-foreground",
                                            tab === t.id && "border-foreground font-medium text-foreground",
                                        )}
                                    >
                                        {t.label}
                                    </button>
                                ))}
                            </div>
                            {tab === "staff" ? (
                                <UnitStaff unit={unit} employees={staff(unit)} loading={employees.isLoading} />
                            ) : tab === "payment" ? (
                                <UnitPaymentTab unit={unit} canEdit={canEdit} onOpenUnit={(id) => open(id, "payment")} />
                            ) : (
                                <UnitHistory unitId={unit.id} />
                            )}
                        </div>
                    )}
                </div>
            )}
            <CreateUnitSheet parent={creating} units={all} onClose={() => setCreating(null)} onCreated={(u) => open(u.id, "staff")} />
            <MoveUnitSheet unit={moving} units={all} onClose={() => setMoving(null)} />
            <EditUnitSheet unit={editing} units={all} onClose={() => setEditing(null)} onMove={(u) => (setEditing(null), setMoving(u))} />
        </>
    );
}

/** The tree in ltree order; a search shows the matches flat, each with its parent. Closed units are grey. */
function UnitTree({
    units,
    current,
    query,
    onQuery,
    onOpen,
    children,
}: {
    units: OrgUnit[];
    current: OrgUnit | undefined;
    query: string;
    onQuery: (q: string) => void;
    onOpen: (id: number) => void;
    children?: React.ReactNode;
}) {
    const term = query.trim().toLowerCase();
    const rows = units.filter((u) => !term || u.name.toLowerCase().includes(term) || u.code.toLowerCase().includes(term));
    return (
        <nav aria-label="Дерево подразделений" className="flex w-[280px] shrink-0 flex-col gap-0.5 border-r px-3 py-4 text-[13px]">
            <SearchInput aria-label="Поиск подразделения" placeholder="Название или код" className="mb-2 w-full" value={query} onChange={(e) => onQuery(e.target.value)} />
            {rows.length === 0 && <span className="px-2 py-1.5 text-muted-foreground">Ничего не нашлось</span>}
            {rows.map((u) => (
                <button
                    key={u.id}
                    type="button"
                    aria-current={u.id === current?.id ? "page" : undefined}
                    onClick={() => onOpen(u.id)}
                    style={{ paddingLeft: 8 + (term ? 0 : depthOf(u) * 16) }}
                    className={cn(
                        "flex items-center gap-1.5 rounded-md py-1.5 pr-2 text-left",
                        u.id === current?.id ? "bg-zinc-200 font-medium" : "hover:bg-zinc-100",
                        isClosed(u) ? "text-zinc-400" : u.id !== current?.id && "text-zinc-700",
                    )}
                >
                    <span className="flex min-w-0 flex-col">
                        <span className="truncate">{u.name}</span>
                        {term && depthOf(u) > 0 && <span className="truncate text-xs font-normal text-muted-foreground">{units.find((p) => p.id === u.parentId)?.name}</span>}
                    </span>
                    <span className={cn("ml-auto", u.ownPayment ? "text-foreground" : "text-zinc-400")} title={u.ownPayment ? "Свои способы оплаты" : "Способы оплаты вышестоящего"}>
                        {u.ownPayment ? "●" : "○"}
                    </span>
                </button>
            ))}
            <p className="mx-2 mt-3 text-xs leading-relaxed text-muted-foreground">● свои способы оплаты, ○ наследует от вышестоящего. Закрытые подразделения серым.</p>
            {children}
        </nav>
    );
}

function UnitStaff({ unit, employees, loading }: { unit: OrgUnit; employees: Employee[]; loading: boolean }) {
    if (loading) return <Skeleton className="h-40" />;
    return (
        <div className="flex flex-col gap-2">
            {employees.length === 0 ? (
                <EmptyState title="В подразделении никто не работает" />
            ) : (
                <Table aria-label="Сотрудники подразделения">
                    <TableHeader>
                        <TableRow>
                            <TableHead>Сотрудник</TableHead>
                            <TableHead>Должность</TableHead>
                            <TableHead className="w-36">Принят</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {[...employees]
                            .sort((a, b) => a.personnelNumber.localeCompare(b.personnelNumber))
                            .map((e) => (
                                <TableRow key={e.id}>
                                    <TableCell>
                                        <span className="font-mono text-muted-foreground">{e.personnelNumber}</span> – {e.fullName}
                                    </TableCell>
                                    <TableCell>{e.position}</TableCell>
                                    <TableCell className="tabular">{formatDate(e.hiredOn)}</TableCell>
                                </TableRow>
                            ))}
                    </TableBody>
                </Table>
            )}
            <p className="text-xs text-muted-foreground">
                Принять, перевести и уволить сотрудника можно в разделе{" "}
                <Link to="/admin/employees" search={{ unit: unit.code } as never} className="underline-offset-4 hover:underline">
                    «Сотрудники»
                </Link>
                . Видимость данных идёт по дереву: сотрудник видит записи своего подразделения и всех дочерних.
            </p>
        </div>
    );
}

/** CMN-3: changes of the unit and of its payment settings, newest first. */
function UnitHistory({ unitId }: { unitId: number }) {
    const history = useQuery({
        queryKey: [...apiKey("/api/audit"), "org-unit", unitId],
        queryFn: async ({ signal }) => {
            const [unit, payment] = await Promise.all(
                ["parties.OrgUnit", "parties.UnitPaymentSettings"].map((entity) => auditSearch({ entity, entityId: unitId, pageSize: 100 }, { signal })),
            );
            return [...unit.items, ...payment.items].sort((a, b) => (a.occurredAt < b.occurredAt ? 1 : -1));
        },
    });
    if (history.isLoading) return <Skeleton className="h-40" />;
    if (history.error) return <ErrorBanner error={history.error} />;
    return history.data?.length ? <AuditTable entries={history.data} showObject={false} /> : <EmptyState title="Изменений пока нет" />;
}

function CreateUnitSheet({ parent, units, onClose, onCreated }: { parent: OrgUnit | "root" | null; units: OrgUnit[]; onClose: () => void; onCreated: (unit: OrgUnit) => void }) {
    const { create } = useOrgUnitMutations();
    const [form, setForm] = React.useState({ parentId: "", code: "", name: "", validFrom: today() as string | null });
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (parent) {
            setForm({ parentId: parent === "root" ? "" : String(parent.id), code: "", name: "", validFrom: today() });
            create.reset();
        }
    }, [parent]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!form.validFrom) return;
        create.mutate(
            { data: { parentId: form.parentId ? Number(form.parentId) : null, code: form.code.trim(), name: form.name.trim(), validFrom: form.validFrom } },
            { onSuccess: (u) => (toast.success(`Подразделение «${u.name}» создано`), onClose(), onCreated(u)) },
        );
    };

    return (
        <Sheet open={parent !== null} onOpenChange={(open) => !open && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>{parent === "root" ? "Головная организация" : "Новое подразделение"}</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={create.error instanceof ApiError && create.error.status === 400 ? null : create.error} />
                        <Field label="Название" htmlFor="unit-name" error={errors.name}>
                            <Input id="unit-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                        <Field label="Код" htmlFor="unit-code" hint="Латиница и цифры, становится частью пути в дереве" error={errors.code}>
                            <Input id="unit-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                        </Field>
                        {parent !== "root" && (
                            <Field label="Родительское подразделение" htmlFor="unit-parent">
                                <NativeSelect id="unit-parent" value={form.parentId} onChange={(e) => setForm({ ...form, parentId: e.target.value })}>
                                    {units.map((u) => (
                                        <option key={u.id} value={u.id}>
                                            {"  ".repeat(depthOf(u))}
                                            {u.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                        )}
                        <Field label="Действует с" htmlFor="unit-from" error={form.validFrom ? errors.validFrom : "Введите дату в формате ДД.ММ.ГГГГ"}>
                            <DateInput id="unit-from" value={form.validFrom} onValueChange={(v) => setForm({ ...form, validFrom: v })} />
                        </Field>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={create.isPending} disabled={!form.validFrom}>
                            Создать
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

/** Вне ТЗ: name and the period. A unit closes after its children and once its employees are transferred or dismissed. */
function EditUnitSheet({ unit, units, onClose, onMove }: { unit: OrgUnit | null; units: OrgUnit[]; onClose: () => void; onMove: (unit: OrgUnit) => void }) {
    const { update } = useOrgUnitMutations();
    const [form, setForm] = React.useState({ name: "", validFrom: today() as string | null, validTo: null as string | null });
    const errors = update.error instanceof ApiError ? update.error.fieldErrors : {};
    const parent = units.find((u) => u.id === unit?.parentId);

    React.useEffect(() => {
        if (unit) {
            setForm({ name: unit.name, validFrom: unit.validFrom, validTo: unit.validTo });
            update.reset();
        }
    }, [unit]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!unit || !form.validFrom) return;
        update.mutate(
            { id: unit.id, data: { name: form.name.trim(), validFrom: form.validFrom, validTo: form.validTo } },
            { onSuccess: (u) => (toast.success(`Подразделение «${u.name}» сохранено`), onClose()) },
        );
    };

    return (
        <Sheet open={unit !== null} onOpenChange={(open) => !open && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Изменить «{unit?.name}»</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={update.error instanceof ApiError && update.error.status === 400 ? null : update.error} />
                        <Field label="Название" htmlFor="edit-unit-name" error={errors.name}>
                            <Input id="edit-unit-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                        <Field label="Код" htmlFor="edit-unit-code" hint="Код входит в путь всех записей подразделения и не меняется">
                            <Input id="edit-unit-code" className="font-mono" value={unit?.code ?? ""} disabled />
                        </Field>
                        {parent && unit && (
                            <Field label="Входит в" hint="Перенос меняет путь у записей всех разделов фоновой задачей">
                                <div className="flex h-9 items-center justify-between rounded-md border bg-zinc-50 px-2.5 text-sm">
                                    {parent.name}
                                    <Button variant="link" size="xs" className="px-0" onClick={() => onMove(unit)}>
                                        Перенести…
                                    </Button>
                                </div>
                            </Field>
                        )}
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Действует с" htmlFor="edit-unit-from" error={form.validFrom ? errors.validFrom : "Введите дату в формате ДД.ММ.ГГГГ"}>
                                <DateInput id="edit-unit-from" value={form.validFrom} onValueChange={(v) => setForm({ ...form, validFrom: v })} />
                            </Field>
                            <Field
                                label="Действует по"
                                htmlFor="edit-unit-to"
                                error={errors.validTo}
                                hint={unit?.parentId === null ? "Головная организация действует бессрочно" : "Пусто, если бессрочно. С этой даты подразделение закрыто"}
                            >
                                <DateInput id="edit-unit-to" value={form.validTo} disabled={unit?.parentId === null} onValueChange={(v) => setForm({ ...form, validTo: v })} />
                            </Field>
                        </div>
                        {parent && (
                            <p className="text-xs text-muted-foreground">
                                Период не выходит за рамки «{parent.name}» ({formatDate(parent.validFrom)} – {parent.validTo ? formatDate(parent.validTo) : "бессрочно"}). Закрыть
                                подразделение можно после дочерних и когда в нём никто не работает.
                            </p>
                        )}
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={update.isPending} disabled={!form.validFrom}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

/** ORG-11: the last move: running while the records of every module follow the tree, then how many moved. */
function MoveStatus({ move }: { move: UnitMove }) {
    const running = !move.completedAt;
    return (
        <div
            role="status"
            data-testid="unit-move-status"
            className={running ? "rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900" : "rounded-md border bg-zinc-50 px-3 py-2 text-sm text-zinc-700"}
        >
            {running ? (
                <>
                    Перенос «{move.unitName}»: пересчитываем пути у записей всех разделов. До окончания сотрудники подразделения видят данные как раньше.
                </>
            ) : (
                <>
                    «{move.unitName}» перенесено {formatMoment(move.completedAt)}: <span className="font-mono text-xs">{move.fromPath}</span> →{" "}
                    <span className="font-mono text-xs">{move.toPath}</span>, записей пересчитано: {move.records ?? 0}.
                </>
            )}
        </div>
    );
}

function MoveUnitSheet({ unit, units, onClose }: { unit: OrgUnit | null; units: OrgUnit[]; onClose: () => void }) {
    const { move } = useOrgUnitMutations();
    const [parentId, setParentId] = React.useState("");
    // Not into itself or its own subtree, and not where it already is.
    const targets = unit ? units.filter((u) => u.id !== unit.id && u.id !== unit.parentId && !u.path.startsWith(`${unit.path}.`) && !u.validTo) : [];

    React.useEffect(() => {
        if (unit) {
            setParentId(String(targets[0]?.id ?? ""));
            move.reset();
        }
    }, [unit]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!unit || !parentId) return;
        move.mutate({ id: unit.id, data: { parentId: Number(parentId) } }, { onSuccess: (m) => (toast.success(`«${m.unitName}» перенесено, пути пересчитываются`), onClose()) });
    };

    return (
        <Sheet open={unit !== null} onOpenChange={(open) => !open && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Перенести «{unit?.name}»</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={move.error} />
                        <Field
                            label="Новое родительское подразделение"
                            htmlFor="move-parent"
                            hint="Дочерние подразделения переносятся вместе с ним. Записи всех разделов получат новый путь фоновой задачей."
                        >
                            <NativeSelect id="move-parent" value={parentId} onChange={(e) => setParentId(e.target.value)}>
                                {targets.map((u) => (
                                    <option key={u.id} value={u.id}>
                                        {"  ".repeat(depthOf(u))}
                                        {u.name}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={move.isPending} disabled={!parentId}>
                            Перенести
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}
