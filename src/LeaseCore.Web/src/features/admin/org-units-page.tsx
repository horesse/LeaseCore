import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { OrgUnit } from "@/api/types";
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
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, formatMoment, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { depthOf, useEmployees, useOrgUnitMutations, useOrgUnits, useUnitMoves, type UnitMove } from "./api";
import { UnitPaymentSheet } from "./unit-payment-sheet";

/** ORG-1: the org tree (materialized path). A narrow list: search plus the tree order. */
export function OrgUnitsPage() {
    const search = useSearch({ from: "/admin/org-units" }) as { q?: string };
    const navigate = useNavigate();
    const { has } = useSession();
    const units = useOrgUnits();
    const employees = useEmployees();
    const [creating, setCreating] = React.useState<OrgUnit | "root" | null>(null);
    const [moving, setMoving] = React.useState<OrgUnit | null>(null);
    const [editing, setEditing] = React.useState<OrgUnit | null>(null);
    const [paying, setPaying] = React.useState<OrgUnit | null>(null);
    const moves = useUnitMoves();
    const latest = moves.data?.[0];

    const term = (search.q ?? "").trim().toLowerCase();
    const all = units.data ?? [];
    const rows = all.filter((u) => !term || u.name.toLowerCase().includes(term) || u.code.toLowerCase().includes(term));
    const staff = (u: OrgUnit) => (employees.data ?? []).filter((e) => e.unitId === u.id && !e.dismissedOn).length;
    const canEdit = has(Roles.ReferenceAdmin);

    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Оргструктура" }]} />
            <PageTitle title="Оргструктура">
                {canEdit && all.length > 0 && <Button onClick={() => setCreating(all[0])}>Новое подразделение</Button>}
            </PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <SearchInput
                    aria-label="Поиск подразделения"
                    placeholder="Название или код"
                    className="w-[320px]"
                    value={search.q ?? ""}
                    onChange={(e) => void navigate({ to: ".", search: { q: e.target.value || undefined } as never, replace: true })}
                />
                <ErrorBanner error={units.error} />
                {latest && <MoveStatus move={latest} />}
                {units.isLoading ? (
                    <Skeleton className="h-40" />
                ) : all.length === 0 ? (
                    <EmptyState title="Оргструктура пуста">
                        {canEdit && (
                            <Button variant="outline" size="sm" onClick={() => setCreating("root")}>
                                Создать головную организацию
                            </Button>
                        )}
                    </EmptyState>
                ) : rows.length === 0 ? (
                    <EmptyState title="Ничего не нашлось" />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Подразделение</TableHead>
                                <TableHead className="w-44">Код</TableHead>
                                <TableHead className="w-36">Действует с</TableHead>
                                <TableHead className="w-36">Действует по</TableHead>
                                <TableHead className="w-32 text-right">Сотрудников</TableHead>
                                <TableHead className="w-36">Оплата</TableHead>
                                <TableHead className="w-12">
                                    <span className="sr-only">Действия</span>
                                </TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((u) => (
                                <TableRow key={u.id} className={canEdit ? "cursor-pointer hover:bg-zinc-50" : undefined} onClick={() => canEdit && setEditing(u)}>
                                    <TableCell>
                                        <span style={{ paddingLeft: term ? 0 : depthOf(u) * 20 }} className={u.validTo && u.validTo <= today() ? "font-medium text-muted-foreground" : "font-medium"}>
                                            {u.name}
                                        </span>
                                        {u.validTo && u.validTo <= today() && (
                                            <Badge variant="outline" className="ml-2">
                                                закрыто
                                            </Badge>
                                        )}
                                        {term && depthOf(u) > 0 && <span className="ml-2 text-xs text-muted-foreground">{all.find((p) => p.id === u.parentId)?.name}</span>}
                                    </TableCell>
                                    <TableCell>
                                        <Badge variant="code">{u.code}</Badge>
                                    </TableCell>
                                    <TableCell className="tabular">{formatDate(u.validFrom)}</TableCell>
                                    <TableCell className="tabular">{u.validTo ? formatDate(u.validTo) : EMPTY}</TableCell>
                                    <TableCell className="tabular text-right">{staff(u)}</TableCell>
                                    <TableCell className="text-[13px]">
                                        {u.ownPayment ? <span className="font-medium">● свои</span> : <span className="text-muted-foreground">○ наследует</span>}
                                    </TableCell>
                                    <TableCell className="text-right" onClick={(ev) => ev.stopPropagation()}>
                                        {canEdit && (
                                            <DropdownMenu>
                                                <DropdownMenuTrigger asChild>
                                                    <Button variant="ghost" size="icon" aria-label={`Действия с ${u.name}`}>
                                                        <MoreHorizontal />
                                                    </Button>
                                                </DropdownMenuTrigger>
                                                <DropdownMenuContent align="end">
                                                    <DropdownMenuItem onSelect={() => setEditing(u)}>Изменить</DropdownMenuItem>
                                                    <DropdownMenuItem onSelect={() => setPaying(u)}>Способы оплаты</DropdownMenuItem>
                                                    <DropdownMenuItem onSelect={() => setCreating(u)} disabled={!!u.validTo && u.validTo <= today()}>
                                                        Добавить дочернее
                                                    </DropdownMenuItem>
                                                    {u.parentId !== null && (
                                                        <DropdownMenuItem onSelect={() => setMoving(u)} disabled={latest ? !latest.completedAt : false}>
                                                            Перенести
                                                        </DropdownMenuItem>
                                                    )}
                                                </DropdownMenuContent>
                                            </DropdownMenu>
                                        )}
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
                <p className="text-xs text-muted-foreground">
                    Видимость данных идёт по дереву: сотрудник видит записи своего подразделения и всех дочерних. Способы оплаты тоже: без своих подразделение
                    берёт их у ближайшего вышестоящего.
                </p>
            </div>
            <CreateUnitSheet parent={creating} units={all} onClose={() => setCreating(null)} />
            <MoveUnitSheet unit={moving} units={all} onClose={() => setMoving(null)} />
            <EditUnitSheet unit={editing} units={all} onClose={() => setEditing(null)} />
            <UnitPaymentSheet unit={paying} onClose={() => setPaying(null)} />
        </>
    );
}

function CreateUnitSheet({ parent, units, onClose }: { parent: OrgUnit | "root" | null; units: OrgUnit[]; onClose: () => void }) {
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
            { parentId: form.parentId ? Number(form.parentId) : null, code: form.code.trim(), name: form.name.trim(), validFrom: form.validFrom },
            { onSuccess: (u) => (toast.success(`Подразделение «${u.name}» создано`), onClose()) },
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
function EditUnitSheet({ unit, units, onClose }: { unit: OrgUnit | null; units: OrgUnit[]; onClose: () => void }) {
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
            { id: unit.id, name: form.name.trim(), validFrom: form.validFrom, validTo: form.validTo },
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
        move.mutate({ id: unit.id, parentId: Number(parentId) }, { onSuccess: (m) => (toast.success(`«${m.unitName}» перенесено, пути пересчитываются`), onClose()) });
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
