import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { EmployeeDto as Employee, EmploymentContract, OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormSection, FormTabsLayout, SideNote } from "@/components/common/form-tabs";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { formatDate } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { contractLabels, contracts, isWorking, managerOf, shortName, tenure, unitLabel, useAssignments, useEmployee, useEmployeeMutations, useEmployees, useOrgUnits } from "./api";
import { DismissDialog, TransferDialog } from "./employee-dialogs";

type SectionKey = "staff" | "contacts" | "history";

interface CardForm {
    personnelNumber: string;
    hiredOn: string | null;
    contract: EmploymentContract;
    position: string;
    probationUntil: string | null;
    workEmail: string;
    workPhone: string;
    extension: string;
}

const formOf = (e: Employee): CardForm => ({
    personnelNumber: e.personnelNumber,
    hiredOn: e.hiredOn,
    contract: e.contract,
    position: e.position,
    probationUntil: e.probationUntil,
    workEmail: e.workEmail ?? "",
    workPhone: e.workPhone ?? "",
    extension: e.extension ?? "",
});

const filled = (v: string | null | undefined) => !!v && v.trim().length > 0;

/**
 * Design S2: the employee's personnel card. The unit changes only by a transfer and the employment ends by a dismissal;
 * the account and access live in Администрирование, the name and documents in the person's card.
 */
export function EmployeePage({ employeeId }: { employeeId: number }) {
    const employee = useEmployee(employeeId);
    const units = useOrgUnits();
    const employees = useEmployees();
    const error = employee.error ?? units.error ?? employees.error;
    if (error) {
        return (
            <PageBody>
                <PageHeader crumbs={[{ label: "Структура", to: "/structure" }]} title="Сотрудник" />
                <ErrorBanner error={error} />
            </PageBody>
        );
    }
    if (!employee.data || !units.data || !employees.data) {
        return (
            <PageBody>
                <Skeleton className="h-10 w-80" />
                <Skeleton className="h-80" />
            </PageBody>
        );
    }
    return <EmployeeCard employee={employee.data} units={units.data} employees={employees.data} />;
}

function EmployeeCard({ employee, units, employees }: { employee: Employee; units: OrgUnit[]; employees: Employee[] }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Permissions.StructureWrite);
    const { update } = useEmployeeMutations();
    const [form, setForm] = React.useState<CardForm>(() => formOf(employee));
    const [current, setCurrent] = React.useState<SectionKey>("staff");
    const [transfer, setTransfer] = React.useState(false);
    const [dismiss, setDismiss] = React.useState(false);
    const set = (patch: Partial<CardForm>) => setForm((f) => ({ ...f, ...patch }));

    React.useEffect(() => setForm(formOf(employee)), [employee]);

    const unit = units.find((u) => u.id === employee.unitId);
    const manager = managerOf(employee.unitId, units, employees, employee.id);
    const working = isWorking(employee);
    const errors = update.error instanceof ApiError ? update.error.fieldErrors : {};
    const back = () => void navigate({ to: "/structure", search: { unit: employee.unitId } as never });
    const changed = JSON.stringify(form) !== JSON.stringify(formOf(employee));

    const submit = () => {
        if (!form.hiredOn) return;
        const text = (v: string) => (v.trim() ? v.trim() : null);
        update.mutate(
            {
                id: employee.id,
                data: {
                    personnelNumber: form.personnelNumber.trim(),
                    position: form.position.trim(),
                    hiredOn: form.hiredOn,
                    unitId: null,
                    contract: form.contract,
                    probationUntil: form.probationUntil,
                    workEmail: text(form.workEmail),
                    workPhone: text(form.workPhone),
                    extension: text(form.extension),
                },
            },
            {
                onSuccess: (x) => toast.success(`Карточка ${x.personnelNumber} сохранена`),
                onError: (e) => {
                    const first = e instanceof ApiError ? Object.keys(e.fieldErrors)[0]?.toLowerCase() : undefined;
                    if (first) setCurrent(first.startsWith("work") || first === "extension" ? "contacts" : "staff");
                },
            },
        );
    };

    const subtitle = [employee.position, unit ? unitLabel(unit, units) : null].filter(Boolean).join(" · ");
    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Структура", to: "/structure" }, { label: unit?.name ?? "Подразделение" }]} title={employee.fullName}>
                <p className="text-[13px] text-zinc-600" data-testid="employee-subtitle">
                    {subtitle}
                    {!working && employee.dismissedOn && <span className="ml-2 font-medium text-destructive">уволен(а) с {formatDate(employee.dismissedOn)}</span>}
                </p>
            </PageHeader>
            <FormTabsLayout
                sections={[
                    { key: "staff", label: "Кадровые данные", done: filled(form.personnelNumber) && !!form.hiredOn && filled(form.position), invalid: ["personnelNumber", "position", "hiredOn", "probationUntil"].some((k) => k in errors) },
                    { key: "contacts", label: "Контакты", done: filled(form.workEmail) || filled(form.workPhone), invalid: ["workEmail", "workPhone", "extension"].some((k) => k in errors) },
                    { key: "history", label: "История", done: false },
                ]}
                current={current}
                onSelect={(k) => setCurrent(k as SectionKey)}
                actions={
                    <>
                        <span className="flex gap-2">
                            {canEdit && working && (
                                <>
                                    <Button variant="outline" onClick={() => setTransfer(true)}>
                                        Перевести
                                    </Button>
                                    <Button variant="outline" className="text-destructive hover:text-destructive" onClick={() => setDismiss(true)}>
                                        Уволить
                                    </Button>
                                </>
                            )}
                        </span>
                        <span className="flex gap-2">
                            <Button variant="outline" onClick={() => (changed ? (setForm(formOf(employee)), update.reset()) : back())}>
                                Отмена
                            </Button>
                            {canEdit && (
                                <Button onClick={submit} pending={update.isPending} disabled={!changed || !form.hiredOn}>
                                    Сохранить
                                </Button>
                            )}
                        </span>
                    </>
                }
                aside={
                    <>
                        <SideNote tone="box" title={employee.fullName}>
                            <dl className="grid grid-cols-[120px_minmax(0,1fr)] gap-x-3 gap-y-2" aria-label="Кратко о сотруднике">
                                <dt className="text-muted-foreground">Табельный</dt>
                                <dd className="font-mono">{employee.personnelNumber}</dd>
                                <dt className="text-muted-foreground">Руководитель</dt>
                                <dd>{manager ? shortName(manager.fullName) : "Не назначен"}</dd>
                                <dt className="text-muted-foreground">Стаж в компании</dt>
                                <dd>{tenure(employee.hiredOn, working ? undefined : (employee.dismissedOn ?? undefined))}</dd>
                            </dl>
                            <Link to="/parties/$partyId" params={{ partyId: String(employee.partyId) }} className="mt-2.5 inline-block underline underline-offset-4">
                                Карточка лица
                            </Link>
                        </SideNote>
                        <p className="px-4 text-[13px] leading-[1.45] text-zinc-600">
                            Здесь только кадровые данные. Учётная запись и доступ — в{" "}
                            <Link to="/admin/accounts" className="text-foreground underline underline-offset-4">
                                Администрировании
                            </Link>
                            .
                        </p>
                    </>
                }
            >
                <ErrorBanner error={update.error instanceof ApiError && update.error.status === 400 ? null : update.error} />
                {current === "staff" && (
                    <FormSection title="Кадровые данные">
                        <fieldset disabled={!canEdit} className="grid grid-cols-3 gap-3.5">
                            <Field label="Табельный номер" htmlFor="employee-number" error={errors.personnelNumber}>
                                <Input id="employee-number" className="font-mono" value={form.personnelNumber} onChange={(e) => set({ personnelNumber: e.target.value })} />
                            </Field>
                            <Field label="Принят(а)" htmlFor="employee-hired" error={errors.hiredOn}>
                                <DateInput id="employee-hired" className="w-full" value={form.hiredOn} onValueChange={(hiredOn) => set({ hiredOn })} />
                            </Field>
                            <Field label="Вид договора" htmlFor="employee-contract">
                                <SelectField id="employee-contract" value={form.contract} onChange={(selection) => set({ contract: selection as EmploymentContract })}>
                                    {contracts.map((c) => (
                                        <option key={c} value={c}>
                                            {contractLabels[c]}
                                        </option>
                                    ))}
                                </SelectField>
                            </Field>
                            <Field label="Должность" htmlFor="employee-position" error={errors.position}>
                                <Input id="employee-position" value={form.position} onChange={(e) => set({ position: e.target.value })} />
                            </Field>
                            <Field label="Подразделение" htmlFor="employee-unit" hint="Меняется только переводом" className="col-span-2">
                                <Input id="employee-unit" value={unit ? unitLabel(unit, units) : ""} readOnly tabIndex={-1} />
                            </Field>
                            {(employee.probationUntil || form.probationUntil) && (
                                <Field label="Испытательный срок до" htmlFor="employee-probation" error={errors.probationUntil}>
                                    <DateInput id="employee-probation" className="w-full" value={form.probationUntil} onValueChange={(probationUntil) => set({ probationUntil })} />
                                </Field>
                            )}
                        </fieldset>
                    </FormSection>
                )}
                {current === "contacts" && (
                    <FormSection title="Контакты" hint="Рабочие. Личные контакты хранятся в карточке лица.">
                        <fieldset disabled={!canEdit} className="grid grid-cols-3 gap-3.5">
                            <Field label="Рабочая почта" htmlFor="employee-email" error={errors.workEmail}>
                                <Input id="employee-email" type="email" value={form.workEmail} onChange={(e) => set({ workEmail: e.target.value })} />
                            </Field>
                            <Field label="Рабочий телефон" htmlFor="employee-phone" error={errors.workPhone}>
                                <Input id="employee-phone" type="tel" value={form.workPhone} onChange={(e) => set({ workPhone: e.target.value })} />
                            </Field>
                            <Field label="Внутренний номер" htmlFor="employee-extension" error={errors.extension}>
                                <Input id="employee-extension" value={form.extension} onChange={(e) => set({ extension: e.target.value })} />
                            </Field>
                        </fieldset>
                    </FormSection>
                )}
                {current === "history" && <AssignmentHistory employee={employee} units={units} />}
            </FormTabsLayout>
            <TransferDialog employee={transfer ? employee : null} units={units} onClose={() => setTransfer(false)} />
            <DismissDialog employee={dismiss ? employee : null} onClose={() => setDismiss(false)} />
        </PageBody>
    );
}

/** Every assignment, newest first: the unit and the position from a date, with the order that made it. */
function AssignmentHistory({ employee, units }: { employee: Employee; units: OrgUnit[] }) {
    const assignments = useAssignments(employee.id);
    const name = (id: number, path: string) => {
        const u = units.find((x) => x.id === id) ?? units.find((x) => x.path === path);
        return u ? unitLabel(u, units) || u.name : path;
    };
    return (
        <FormSection title="История" hint="Приёмы, переводы и увольнения. Записи не правятся: ошибку исправляет новый перевод.">
            <ErrorBanner error={assignments.error} />
            {!assignments.data ? (
                <Skeleton className="h-24" />
            ) : (
                <Table aria-label="История назначений">
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-28">С</TableHead>
                            <TableHead className="w-28">По</TableHead>
                            <TableHead>Должность</TableHead>
                            <TableHead>Подразделение</TableHead>
                            <TableHead>Приказ</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {[...assignments.data].reverse().map((a) => (
                            <TableRow key={a.from}>
                                <TableCell className="tabular">{formatDate(a.from)}</TableCell>
                                <TableCell className="tabular">{a.to ? formatDate(a.to) : "—"}</TableCell>
                                <TableCell>{a.position ?? "—"}</TableCell>
                                <TableCell>{name(a.unitId, a.unitPath)}</TableCell>
                                <TableCell className="text-muted-foreground">{a.order ?? "—"}</TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
            )}
        </FormSection>
    );
}
