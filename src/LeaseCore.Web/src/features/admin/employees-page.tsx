import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { Employee, OrgUnit, Person } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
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
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { useEntries } from "@/features/reference/api";
import { useParties } from "@/features/parties/api";
import { depthOf, useAssignments, useEmployeeMutations, useEmployees, useOrgUnits, type HireEmployee } from "./api";

interface EmployeesSearch {
    q?: string;
    unit?: string;
    dismissed?: boolean;
    page?: number;
}

/** PER-2 employees and ORG-2 transfers: hire, transfer and dismiss; assignments keep their history. */
export function EmployeesPage() {
    const search = useSearch({ from: "/admin/employees" }) as EmployeesSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Roles.ReferenceAdmin);
    const employees = useEmployees();
    const units = useOrgUnits();
    const [hiring, setHiring] = React.useState(false);
    const [opened, setOpened] = React.useState<Employee | null>(null);
    const [transferring, setTransferring] = React.useState<Employee | null>(null);
    const [dismissing, setDismissing] = React.useState<Employee | null>(null);

    const setSearch = (patch: Partial<EmployeesSearch>) =>
        void navigate({ to: ".", search: ((s: EmployeesSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;
    const unit = units.data?.find((u) => u.code === search.unit);

    const term = (search.q ?? "").trim().toLowerCase();
    const rows = (employees.data ?? [])
        .filter((e) => search.dismissed || !e.dismissedOn)
        .filter((e) => !unit || e.unitPath === unit.path || e.unitPath.startsWith(`${unit.path}.`))
        .filter((e) => !term || e.fullName.toLowerCase().includes(term) || e.personnelNumber.toLowerCase().includes(term))
        .sort((a, b) => a.personnelNumber.localeCompare(b.personnelNumber));
    const page = search.page ?? 1;

    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Сотрудники" }]} />
            <PageTitle title="Сотрудники">{canEdit && <Button onClick={() => setHiring(true)}>Принять сотрудника</Button>}</PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <div className="flex items-center gap-2">
                    <SearchInput aria-label="Поиск сотрудника" placeholder="ФИО или табельный" className="w-[320px]" value={search.q ?? ""} onChange={(e) => setSearch({ q: e.target.value || undefined })} />
                    <NativeSelect aria-label="Подразделение" className="w-[260px]" value={search.unit ?? ""} onChange={(e) => setSearch({ unit: e.target.value || undefined })}>
                        <option value="">Все подразделения</option>
                        {(units.data ?? []).map((u) => (
                            <option key={u.id} value={u.code}>
                                {"  ".repeat(depthOf(u))}
                                {u.name}
                            </option>
                        ))}
                    </NativeSelect>
                    <label className="ml-2 flex items-center gap-2 text-[13px]">
                        <Checkbox checked={!!search.dismissed} onCheckedChange={(v) => setSearch({ dismissed: v === true ? true : undefined })} />
                        Показывать уволенных
                    </label>
                </div>
                <ErrorBanner error={employees.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-28">Табельный</TableHead>
                            <TableHead>ФИО</TableHead>
                            <TableHead>Должность</TableHead>
                            <TableHead className="w-56">Подразделение</TableHead>
                            <TableHead className="w-32">Принят</TableHead>
                            <TableHead className="w-32">Уволен</TableHead>
                            <TableHead className="w-12">
                                <span className="sr-only">Действия</span>
                            </TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {employees.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={7}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : paginate(rows, page).map((e) => (
                                  <TableRow key={e.id} className="cursor-pointer hover:bg-zinc-50" onClick={() => setOpened(e)}>
                                      <TableCell className="tabular font-mono text-xs">{e.personnelNumber}</TableCell>
                                      <TableCell className="font-medium">{e.fullName}</TableCell>
                                      <TableCell className="text-zinc-700">{e.position}</TableCell>
                                      <TableCell className="text-zinc-700">{unitName(e.unitId)}</TableCell>
                                      <TableCell className="tabular">{formatDate(e.hiredOn)}</TableCell>
                                      <TableCell className="tabular">{e.dismissedOn ? <Badge variant="outline">{formatDate(e.dismissedOn)}</Badge> : EMPTY}</TableCell>
                                      <TableCell className="text-right" onClick={(ev) => ev.stopPropagation()}>
                                          {canEdit && !e.dismissedOn && (
                                              <DropdownMenu>
                                                  <DropdownMenuTrigger asChild>
                                                      <Button variant="ghost" size="icon" aria-label={`Действия с ${e.personnelNumber}`}>
                                                          <MoreHorizontal />
                                                      </Button>
                                                  </DropdownMenuTrigger>
                                                  <DropdownMenuContent align="end">
                                                      <DropdownMenuItem onSelect={() => setTransferring(e)}>Перевести</DropdownMenuItem>
                                                      <DropdownMenuItem className="text-destructive" onSelect={() => setDismissing(e)}>
                                                          Уволить
                                                      </DropdownMenuItem>
                                                  </DropdownMenuContent>
                                              </DropdownMenu>
                                          )}
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {!employees.isLoading && rows.length === 0 && <EmptyState title={term || unit ? "Ничего не нашлось" : "Сотрудников пока нет"} />}
                <Pagination total={rows.length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <HireSheet open={hiring} units={units.data ?? []} onClose={() => setHiring(false)} />
            <EmployeeSheet employee={opened} unitName={unitName} onClose={() => setOpened(null)} />
            <TransferSheet employee={transferring} units={units.data ?? []} onClose={() => setTransferring(null)} />
            <DismissDialog employee={dismissing} onClose={() => setDismissing(null)} />
        </>
    );
}

const emptyPerson: Person = { lastName: "", firstName: "", middleName: null, birthDate: "", documentType: "passport", documentNumber: "" };

function HireSheet({ open, units, onClose }: { open: boolean; units: OrgUnit[]; onClose: () => void }) {
    const { hire } = useEmployeeMutations();
    const documents = useEntries("document-types");
    const [existing, setExisting] = React.useState(false);
    const [form, setForm] = React.useState<HireEmployee>({ partyId: null, person: emptyPerson, personnelNumber: "", accountSubject: "", position: "", unitId: null, from: today() });
    const [find, setFind] = React.useState("");
    const term = useDebounced(find.trim());
    const candidates = useParties({ q: term || undefined, kind: "Individual" });
    const errors = hire.error instanceof ApiError ? hire.error.fieldErrors : {};
    const person = form.person ?? emptyPerson;
    const setPerson = (patch: Partial<Person>) => setForm({ ...form, person: { ...person, ...patch } });

    React.useEffect(() => {
        if (open) {
            setExisting(false);
            setFind("");
            setForm({ partyId: null, person: emptyPerson, personnelNumber: "", accountSubject: "", position: "", unitId: units[0]?.id ?? null, from: today() });
            hire.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        const body: HireEmployee = existing
            ? { ...form, person: null }
            : { ...form, partyId: null, person: { ...person, middleName: person.middleName || null } };
        hire.mutate(body, { onSuccess: (x) => (toast.success(`${x.fullName} принят(а), табельный ${x.personnelNumber}`), onClose()) });
    };

    return (
        <Sheet open={open} onOpenChange={(o) => !o && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Принять сотрудника</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={hire.error instanceof ApiError && hire.error.status === 400 ? null : hire.error} />
                        <div role="radiogroup" aria-label="Лицо" className="flex w-fit gap-1 rounded-lg bg-zinc-100 p-1">
                            {[false, true].map((v) => (
                                <button
                                    key={String(v)}
                                    type="button"
                                    role="radio"
                                    aria-checked={existing === v}
                                    onClick={() => setExisting(v)}
                                    className={existing === v ? "h-8 rounded-md bg-background px-3 text-[13px] font-medium shadow-sm" : "h-8 rounded-md px-3 text-[13px] text-muted-foreground"}
                                >
                                    {v ? "Существующее лицо" : "Новое физлицо"}
                                </button>
                            ))}
                        </div>
                        {existing ? (
                            <Field label="Физлицо" htmlFor="hire-party" hint="Клиент или контакт партнёра тоже может стать сотрудником" error={errors.person}>
                                <Input aria-label="Найти физлицо" placeholder="Фамилия" value={find} onChange={(e) => setFind(e.target.value)} />
                                <NativeSelect id="hire-party" value={form.partyId ?? ""} onChange={(e) => setForm({ ...form, partyId: e.target.value ? Number(e.target.value) : null })}>
                                    <option value="">Выберите лицо</option>
                                    {(candidates.data?.items ?? []).map((p) => (
                                        <option key={p.id} value={p.id}>
                                            {p.displayName}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                        ) : (
                            <>
                                <div className="grid grid-cols-2 gap-4">
                                    <Field label="Фамилия" htmlFor="hire-last" error={errors.person}>
                                        <Input id="hire-last" value={person.lastName} onChange={(e) => setPerson({ lastName: e.target.value })} />
                                    </Field>
                                    <Field label="Имя" htmlFor="hire-first">
                                        <Input id="hire-first" value={person.firstName} onChange={(e) => setPerson({ firstName: e.target.value })} />
                                    </Field>
                                    <Field label="Отчество" htmlFor="hire-middle">
                                        <Input id="hire-middle" value={person.middleName ?? ""} onChange={(e) => setPerson({ middleName: e.target.value })} />
                                    </Field>
                                    <Field label="Дата рождения" htmlFor="hire-birth">
                                        <DateInput id="hire-birth" value={person.birthDate || null} onValueChange={(v) => setPerson({ birthDate: v ?? "" })} />
                                    </Field>
                                    <Field label="Документ" htmlFor="hire-doc-type">
                                        <NativeSelect id="hire-doc-type" value={person.documentType} onChange={(e) => setPerson({ documentType: e.target.value })}>
                                            {(documents.data ?? []).map((d) => (
                                                <option key={d.code} value={d.code}>
                                                    {d.name}
                                                </option>
                                            ))}
                                        </NativeSelect>
                                    </Field>
                                    <Field label="Номер документа" htmlFor="hire-doc-number">
                                        <Input id="hire-doc-number" className="font-mono" value={person.documentNumber} onChange={(e) => setPerson({ documentNumber: e.target.value })} />
                                    </Field>
                                </div>
                            </>
                        )}
                        <div className="grid grid-cols-2 gap-4 border-t pt-4">
                            <Field label="Табельный номер" htmlFor="hire-number" error={errors.personnelNumber}>
                                <Input id="hire-number" className="font-mono" value={form.personnelNumber} onChange={(e) => setForm({ ...form, personnelNumber: e.target.value })} />
                            </Field>
                            <Field label="Дата приёма" htmlFor="hire-from">
                                <DateInput id="hire-from" value={form.from} onValueChange={(v) => setForm({ ...form, from: v ?? "" })} />
                            </Field>
                            <Field label="Должность" htmlFor="hire-position" error={errors.position} className="col-span-2">
                                <Input id="hire-position" value={form.position} onChange={(e) => setForm({ ...form, position: e.target.value })} />
                            </Field>
                            <Field label="Подразделение" htmlFor="hire-unit" className="col-span-2">
                                <NativeSelect id="hire-unit" value={form.unitId ?? ""} onChange={(e) => setForm({ ...form, unitId: Number(e.target.value) })}>
                                    {units.map((u) => (
                                        <option key={u.id} value={u.id}>
                                            {"  ".repeat(depthOf(u))}
                                            {u.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Учётная запись" htmlFor="hire-account" hint="Идентификатор пользователя в Keycloak (sub)" error={errors.accountSubject} className="col-span-2">
                                <Input id="hire-account" className="font-mono" value={form.accountSubject} onChange={(e) => setForm({ ...form, accountSubject: e.target.value })} />
                            </Field>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={hire.isPending}>
                            Принять
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

/** The employee and the history of their assignments (ORG-2): visibility follows the unit at each date. */
function EmployeeSheet({ employee, unitName, onClose }: { employee: Employee | null; unitName: (id: number) => string; onClose: () => void }) {
    const assignments = useAssignments(employee?.id);
    const units = useOrgUnits();
    const byPath = (path: string) => units.data?.find((u) => u.path === path)?.name ?? path;
    return (
        <Sheet open={employee !== null} onOpenChange={(o) => !o && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <SheetHeader>
                    <SheetTitle>{employee ? `${employee.personnelNumber} – ${employee.fullName}` : ""}</SheetTitle>
                </SheetHeader>
                {employee && (
                    <SheetBody>
                        <dl className="grid grid-cols-[160px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-[13px]">
                            <dt className="text-muted-foreground">Должность</dt>
                            <dd>{employee.position}</dd>
                            <dt className="text-muted-foreground">Подразделение</dt>
                            <dd>{unitName(employee.unitId)}</dd>
                            <dt className="text-muted-foreground">Принят</dt>
                            <dd>{formatDate(employee.hiredOn)}</dd>
                            <dt className="text-muted-foreground">Уволен</dt>
                            <dd>{employee.dismissedOn ? formatDate(employee.dismissedOn) : EMPTY}</dd>
                            <dt className="text-muted-foreground">Учётная запись</dt>
                            <dd className="font-mono text-xs">{employee.accountSubject}</dd>
                            <dt className="text-muted-foreground">Карточка лица</dt>
                            <dd>
                                <Link to="/parties/$partyId" params={{ partyId: String(employee.partyId) }} className="underline">
                                    Открыть
                                </Link>
                            </dd>
                        </dl>
                        <h3 className="pt-2 text-sm font-semibold">История назначений</h3>
                        {assignments.isLoading ? (
                            <Skeleton className="h-20" />
                        ) : (
                            <Table>
                                <TableHeader>
                                    <TableRow>
                                        <TableHead>Подразделение</TableHead>
                                        <TableHead className="w-28">С</TableHead>
                                        <TableHead className="w-28">По</TableHead>
                                    </TableRow>
                                </TableHeader>
                                <TableBody>
                                    {(assignments.data ?? []).map((a) => (
                                        <TableRow key={a.from}>
                                            <TableCell>{byPath(a.unitPath)}</TableCell>
                                            <TableCell className="tabular">{formatDate(a.from)}</TableCell>
                                            <TableCell className="tabular">{a.to ? formatDate(a.to) : EMPTY}</TableCell>
                                        </TableRow>
                                    ))}
                                </TableBody>
                            </Table>
                        )}
                    </SheetBody>
                )}
                <SheetFooter>
                    <Button variant="outline" onClick={onClose}>
                        Закрыть
                    </Button>
                </SheetFooter>
            </SheetContent>
        </Sheet>
    );
}

function TransferSheet({ employee, units, onClose }: { employee: Employee | null; units: OrgUnit[]; onClose: () => void }) {
    const { transfer } = useEmployeeMutations();
    const [unitId, setUnitId] = React.useState<number | null>(null);
    const [date, setDate] = React.useState<string | null>(today());

    React.useEffect(() => {
        if (employee) {
            setUnitId(units.find((u) => u.id !== employee.unitId)?.id ?? null);
            setDate(today());
            transfer.reset();
        }
    }, [employee]);

    return (
        <Sheet open={employee !== null} onOpenChange={(o) => !o && onClose()}>
            <SheetContent aria-describedby={undefined}>
                <form
                    className="flex h-full flex-col"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (employee && unitId && date)
                            transfer.mutate({ id: employee.id, unitId, date }, { onSuccess: (x) => (toast.success(`${x.fullName} переведён(а)`), onClose()) });
                    }}
                >
                    <SheetHeader>
                        <SheetTitle>Перевод: {employee?.fullName}</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={transfer.error} />
                        <Field label="В подразделение" htmlFor="transfer-unit">
                            <NativeSelect id="transfer-unit" value={unitId ?? ""} onChange={(e) => setUnitId(Number(e.target.value))}>
                                {units
                                    .filter((u) => u.id !== employee?.unitId)
                                    .map((u) => (
                                        <option key={u.id} value={u.id}>
                                            {"  ".repeat(depthOf(u))}
                                            {u.name}
                                        </option>
                                    ))}
                            </NativeSelect>
                        </Field>
                        <Field label="Дата перевода" htmlFor="transfer-date" hint="С этой даты сотрудник видит данные нового подразделения. Будущей датой перевод не оформляется.">
                            <DateInput id="transfer-date" value={date} onValueChange={setDate} />
                        </Field>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={transfer.isPending} disabled={!unitId || !date}>
                            Перевести
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

function DismissDialog({ employee, onClose }: { employee: Employee | null; onClose: () => void }) {
    const { dismiss } = useEmployeeMutations();
    const [date, setDate] = React.useState<string | null>(today());

    React.useEffect(() => {
        setDate(today());
        dismiss.reset();
    }, [employee]);

    return (
        <Dialog open={employee !== null} onOpenChange={(o) => !o && onClose()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Уволить {employee?.fullName}?</DialogTitle>
                    <DialogDescription>Учётная запись теряет доступ к данным. Лицо и его история остаются.</DialogDescription>
                </DialogHeader>
                <ErrorBanner error={dismiss.error} />
                <Field label="Дата увольнения" htmlFor="dismiss-date">
                    <DateInput id="dismiss-date" value={date} onValueChange={setDate} />
                </Field>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        variant="destructive"
                        pending={dismiss.isPending}
                        disabled={!date}
                        onClick={() => employee && date && dismiss.mutate({ id: employee.id, date }, { onSuccess: () => (toast.success("Сотрудник уволен"), onClose()) })}
                    >
                        Уволить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
