import { useUnsavedForm } from "@/lib/use-unsaved-form";
import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Search } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { EmployeeDto as Employee, EmploymentContract, HireEmployeeRequest, OrgUnitDto as OrgUnit, PartyListItem, PersonDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormSection, FormTabsLayout, SideNote } from "@/components/common/form-tabs";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { formatDate, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { cn } from "@/lib/utils";
import { roleLabel, useParties } from "@/features/parties/api";
import { useNames } from "@/features/parties/party-form";
import { contractLabels, contracts, isClosed, isWorking, managerOf, nextPersonnelNumber, shortName, unitLabel, useEmployeeMutations, useEmployees, useOrgUnits } from "./api";

type SectionKey = "who" | "assignment" | "contacts";
type Mode = "find" | "new";

interface HireForm {
    mode: Mode;
    partyId: number | null;
    person: PersonDto;
    personnelNumber: string;
    from: string | null;
    contract: EmploymentContract;
    unitId: number | null;
    position: string;
    probationUntil: string | null;
    order: string;
    workEmail: string;
    workPhone: string;
    extension: string;
}

const emptyPerson: PersonDto = { lastName: "", firstName: "", middleName: null, birthDate: "", documentType: "passport", documentNumber: "" };

const draftKey = "leasecore:hire-draft";

function loadDraft(): HireForm | null {
    try {
        const raw = localStorage.getItem(draftKey);
        return raw ? (JSON.parse(raw) as HireForm) : null;
    } catch {
        return null;
    }
}

function saveDraft(form: HireForm | null) {
    try {
        if (form) localStorage.setItem(draftKey, JSON.stringify(form));
        else localStorage.removeItem(draftKey);
    } catch {
        // A blocked storage only loses the draft.
    }
}

const filled = (v: string | null | undefined) => !!v && v.trim().length > 0;

/** The server's field errors by section: «person.lastName», «personnelNumber», «workEmail»… */
function sectionOf(field: string): SectionKey {
    const f = field.toLowerCase();
    if (f.startsWith("person") && f !== "personnelnumber") return "who";
    if (f.startsWith("work") || f === "extension") return "contacts";
    return "assignment";
}

/**
 * Design S5: hiring is a page. Whom (a person already in the base, a former employee, or a new individual), the
 * assignment and the work contacts; the draft keeps itself. The account to sign in with is not made here: an
 * administrator binds one in Администрирование.
 */
export function HirePage({ unitId }: { unitId?: number }) {
    const units = useOrgUnits();
    const employees = useEmployees();
    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Структура", to: "/structure" }, { label: "Принять сотрудника" }]} title="Принять сотрудника" />
            {units.error || employees.error ? (
                <ErrorBanner error={units.error ?? employees.error} />
            ) : !units.data || !employees.data ? (
                <Skeleton className="h-80" />
            ) : (
                <HireEditor units={units.data} employees={employees.data} unitId={unitId} />
            )}
        </PageBody>
    );
}

function HireEditor({ units, employees, unitId }: { units: OrgUnit[]; employees: Employee[]; unitId?: number }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { hire } = useEmployeeMutations();
    const open = units.filter((u) => !isClosed(u));
    const [form, setForm] = React.useState<HireForm>(
        () =>
            loadDraft() ?? {
                mode: "find",
                partyId: null,
                person: emptyPerson,
                personnelNumber: nextPersonnelNumber(employees),
                from: today(),
                contract: "Labor",
                unitId: open.find((u) => u.id === unitId)?.id ?? open.find((u) => u.parentId !== null)?.id ?? open[0]?.id ?? null,
                position: "",
                probationUntil: null,
                order: "",
                workEmail: "",
                workPhone: "",
                extension: "",
            },
    );
    const initialForm = React.useRef(form);
    useUnsavedForm(JSON.stringify(form) !== JSON.stringify(initialForm.current));
    const [current, setCurrent] = React.useState<SectionKey>("who");
    const set = (patch: Partial<HireForm>) => setForm((f) => ({ ...f, ...patch }));
    const setPerson = (patch: Partial<PersonDto>) => setForm((f) => ({ ...f, person: { ...f.person, ...patch } }));
    React.useEffect(() => saveDraft(form), [form]);

    const errors = hire.error instanceof ApiError ? hire.error.fieldErrors : {};
    const invalid = new Set(Object.keys(errors).map(sectionOf));
    const p = form.person;
    const done: Record<SectionKey, boolean> = {
        who: form.mode === "find" ? form.partyId !== null : filled(p.lastName) && filled(p.firstName) && filled(p.birthDate) && filled(p.documentNumber),
        assignment: filled(form.personnelNumber) && !!form.from && form.unitId !== null && filled(form.position),
        contacts: filled(form.workEmail) || filled(form.workPhone),
    };
    const unit = units.find((u) => u.id === form.unitId);
    const manager = form.unitId !== null ? managerOf(form.unitId, units, employees) : undefined;
    const back = () => void navigate({ to: "/structure", search: { unit: unitId } as never });

    const submit = () => {
        if (form.unitId === null || !form.from) return;
        const text = (v: string) => (v.trim() ? v.trim() : null);
        const data: HireEmployeeRequest = {
            partyId: form.mode === "find" ? form.partyId : null,
            person:
                form.mode === "new"
                    ? { ...p, lastName: p.lastName.trim(), firstName: p.firstName.trim(), middleName: p.middleName?.trim() || null, documentNumber: p.documentNumber.trim().toUpperCase() }
                    : null,
            personnelNumber: form.personnelNumber.trim(),
            accountSubject: null,
            newAccount: null,
            position: form.position.trim(),
            unitId: form.unitId,
            from: form.from,
            contract: form.contract,
            probationUntil: form.probationUntil,
            order: text(form.order),
            workEmail: text(form.workEmail),
            workPhone: text(form.workPhone),
            extension: text(form.extension),
        };
        hire.mutate(
            { data },
            {
                onSuccess: (e) => {
                    saveDraft(null);
                    toast.success(`${shortName(e.fullName)} принят(а), табельный ${e.personnelNumber}`);
                    void navigate({ to: "/structure/employees/$employeeId", params: { employeeId: String(e.id) }, ignoreBlocker: true });
                },
                onError: (error) => {
                    const first = error instanceof ApiError ? Object.keys(error.fieldErrors)[0] : undefined;
                    if (first) setCurrent(sectionOf(first));
                },
            },
        );
    };

    return (
        <FormTabsLayout
            sections={[
                { key: "who", label: "Кого принимаем", done: done.who, invalid: invalid.has("who") },
                { key: "assignment", label: "Назначение", done: done.assignment, invalid: invalid.has("assignment") },
                { key: "contacts", label: "Рабочие контакты", done: done.contacts, invalid: invalid.has("contacts") },
            ]}
            current={current}
            onSelect={(k) => setCurrent(k as SectionKey)}
            actions={
                <>
                    <span className="text-xs text-muted-foreground">Черновик сохраняется сам, можно уйти и вернуться.</span>
                    <span className="flex gap-2">
                        <Button variant="outline" onClick={back}>
                            Отмена
                        </Button>
                        <Button onClick={submit} pending={hire.isPending} disabled={!done.who || !done.assignment}>
                            Принять
                        </Button>
                    </span>
                </>
            }
            aside={
                <>
                    <SideNote tone="box" title="После приёма">
                        <ul className="flex flex-col gap-1.5">
                            <li>• виден в структуре с {form.from ? formatDate(form.from) : "даты приёма"}{unit ? `, в «${unit.name}»` : ""}</li>
                            <li>• появится в Администрировании в списке «Без учётной записи»</li>
                            <li>• с учётной записью видит данные своего отдела</li>
                        </ul>
                    </SideNote>
                    <p className="px-4 text-[13px] leading-[1.45] text-zinc-600">Учётную запись для входа создаёт администратор, здесь её нет.</p>
                </>
            }
        >
            <ErrorBanner error={hire.error instanceof ApiError && hire.error.status === 400 ? null : hire.error} />
            {current === "who" && (
                <FormSection title="Кого принимаем" hint="Сотрудником может быть только физлицо.">
                    <div role="radiogroup" aria-label="Кого принимаем" className="grid grid-cols-2 gap-2.5">
                        {(
                            [
                                { key: "find", label: "Найти физлицо", hint: "Если человек уже есть в базе" },
                                { key: "new", label: "Новое физлицо", hint: "Данные вводятся здесь же" },
                            ] as const
                        ).map((o) => (
                            <Option key={o.key} checked={form.mode === o.key} onSelect={() => set({ mode: o.key })} label={o.label} hint={o.hint} />
                        ))}
                    </div>
                    {form.mode === "find" ? (
                        <PersonSearch employees={employees} units={units} selected={form.partyId} onSelect={(partyId) => set({ partyId })} />
                    ) : (
                        <NewPerson person={p} errors={errors} onChange={setPerson} />
                    )}
                </FormSection>
            )}
            {current === "assignment" && (
                <FormSection title="Назначение">
                    <div className="grid grid-cols-2 gap-3.5">
                        <Field label="Табельный номер" htmlFor="hire-number" hint="Следующий свободный" error={errors.personnelNumber}>
                            <Input id="hire-number" className="font-mono" value={form.personnelNumber} onChange={(e) => set({ personnelNumber: e.target.value })} />
                        </Field>
                        <Field label="Дата приёма" htmlFor="hire-from" error={errors.from}>
                            <DateInput id="hire-from" className="w-full" value={form.from} onValueChange={(from) => set({ from })} />
                        </Field>
                        <Field label="Вид договора" htmlFor="hire-contract">
                            <SelectField id="hire-contract" value={form.contract} onChange={(selection) => set({ contract: selection as EmploymentContract })}>
                                {contracts.map((c) => (
                                    <option key={c} value={c}>
                                        {contractLabels[c]}
                                    </option>
                                ))}
                            </SelectField>
                        </Field>
                        <Field label="Подразделение" htmlFor="hire-unit">
                            <SelectField id="hire-unit" value={form.unitId ?? ""} onChange={(selection) => set({ unitId: Number(selection) })}>
                                {open.map((u) => (
                                    <option key={u.id} value={u.id}>
                                        {u.parentId === null ? u.name : unitLabel(u, units)}
                                    </option>
                                ))}
                            </SelectField>
                        </Field>
                        <Field label="Должность" htmlFor="hire-position" error={errors.position}>
                            <Input id="hire-position" value={form.position} onChange={(e) => set({ position: e.target.value })} />
                        </Field>
                        <Field label="Руководитель" htmlFor="hire-manager" hint="Руководитель подразделения из структуры">
                            <Input id="hire-manager" value={manager ? shortName(manager.fullName) : "Не назначен"} disabled className="disabled:bg-zinc-50 disabled:opacity-100" />
                        </Field>
                        <Field label="Испытательный срок до" htmlFor="hire-probation" error={errors.probationUntil}>
                            <DateInput id="hire-probation" className="w-full" value={form.probationUntil} onValueChange={(probationUntil) => set({ probationUntil })} />
                        </Field>
                        <Field label="Приказ" htmlFor="hire-order" error={errors.order}>
                            <Input id="hire-order" placeholder="№ 58-к от 10.10.2026" value={form.order} onChange={(e) => set({ order: e.target.value })} />
                        </Field>
                    </div>
                </FormSection>
            )}
            {current === "contacts" && (
                <FormSection title="Рабочие контакты">
                    <div className="grid grid-cols-2 gap-3.5">
                        <Field label="Рабочая почта" htmlFor="hire-email" error={errors.workEmail}>
                            <Input id="hire-email" type="email" value={form.workEmail} onChange={(e) => set({ workEmail: e.target.value })} />
                        </Field>
                        <Field label="Рабочий телефон" htmlFor="hire-phone" error={errors.workPhone}>
                            <Input id="hire-phone" type="tel" value={form.workPhone} onChange={(e) => set({ workPhone: e.target.value })} />
                        </Field>
                        <Field label="Внутренний номер" htmlFor="hire-extension" error={errors.extension}>
                            <Input id="hire-extension" value={form.extension} onChange={(e) => set({ extension: e.target.value })} />
                        </Field>
                    </div>
                </FormSection>
            )}
        </FormTabsLayout>
    );
}

function Option({ checked, onSelect, label, hint, aside, disabled }: { checked: boolean; onSelect: () => void; label: React.ReactNode; hint?: React.ReactNode; aside?: React.ReactNode; disabled?: boolean }) {
    return (
        <button
            type="button"
            role="radio"
            aria-checked={checked}
            disabled={disabled}
            onClick={onSelect}
            className={cn(
                "flex items-start gap-2.5  border bg-card px-3 py-2.5 text-left text-[13px] disabled:cursor-default disabled:opacity-60",
                checked && "border-selected ",
            )}
        >
            <span aria-hidden className={cn("mt-0.5 size-4 shrink-0 border-[1.5px]", checked ? "border-[5px] border-amber-600" : "border-zinc-300")} />
            <span className="flex min-w-0 grow flex-col gap-0.5">
                <span className="font-medium">{label}</span>
                {hint && <span className="text-xs text-muted-foreground">{hint}</span>}
            </span>
            {aside && <span className="shrink-0 self-center text-xs text-muted-foreground">{aside}</span>}
        </button>
    );
}

/** A person already in the base: a client or a partner's contact becomes an employee too, a former one comes back. */
function PersonSearch({ employees, units, selected, onSelect }: { employees: Employee[]; units: OrgUnit[]; selected: number | null; onSelect: (id: number) => void }) {
    const [q, setQ] = React.useState("");
    const term = useDebounced(q.trim());
    const found = useParties({ q: term || undefined, kind: "Individual" });
    const byParty = new Map(employees.map((e) => [e.partyId, e]));

    const describe = (p: PartyListItem): { detail: string; aside: string; disabled: boolean } => {
        const e = byParty.get(p.id);
        if (e && isWorking(e)) return { detail: `${e.position} · ${units.find((u) => u.id === e.unitId)?.name ?? ""}`, aside: "уже сотрудник", disabled: true };
        if (e) return { detail: `уволен(а) ${formatDate(e.dismissedOn)} из «${units.find((u) => u.id === e.unitId)?.name ?? ""}»`, aside: "повторный приём", disabled: false };
        const roles = p.roles.map((r) => `«${roleLabel(r)}»`).join(", ");
        return { detail: roles ? `${roles.includes(",") ? "роли" : "роль"} ${roles}` : "физлицо без ролей", aside: "станет ещё и сотрудником", disabled: false };
    };

    return (
        <div className="flex flex-col gap-2.5">
            <div className="relative">
                <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
                <Input aria-label="ФИО или личный номер" placeholder="ФИО или личный номер" className="pl-9" value={q} onChange={(e) => setQ(e.target.value)} autoFocus />
            </div>
            <ErrorBanner error={found.error} />
            {!term ? (
                <p className="text-[13px] text-muted-foreground">Начните вводить фамилию.</p>
            ) : !found.data ? (
                <Skeleton className="h-24" />
            ) : found.data.items.length === 0 ? (
                <p className="text-[13px] text-muted-foreground">Никого не нашли: примите как новое физлицо.</p>
            ) : (
                <div role="radiogroup" aria-label="Найденные люди" className="flex flex-col gap-2.5">
                    {found.data.items.slice(0, 6).map((p) => {
                        const d = describe(p);
                        return <Option key={p.id} checked={selected === p.id} disabled={d.disabled} onSelect={() => onSelect(p.id)} label={p.displayName} hint={d.detail} aside={d.aside} />;
                    })}
                </div>
            )}
        </div>
    );
}

function NewPerson({ person, errors, onChange }: { person: PersonDto; errors: Record<string, string[]>; onChange: (patch: Partial<PersonDto>) => void }) {
    const documents = useNames("document-types");
    return (
        <div className="grid grid-cols-3 gap-3.5">
            <Field label="Фамилия" htmlFor="hire-last" error={errors["person.lastName"] ?? errors.person}>
                <Input id="hire-last" value={person.lastName} onChange={(e) => onChange({ lastName: e.target.value })} />
            </Field>
            <Field label="Имя" htmlFor="hire-first" error={errors["person.firstName"]}>
                <Input id="hire-first" value={person.firstName} onChange={(e) => onChange({ firstName: e.target.value })} />
            </Field>
            <Field label="Отчество" htmlFor="hire-middle">
                <Input id="hire-middle" value={person.middleName ?? ""} onChange={(e) => onChange({ middleName: e.target.value })} />
            </Field>
            <Field label="Дата рождения" htmlFor="hire-birth" error={errors["person.birthDate"]}>
                <DateInput id="hire-birth" className="w-full" value={person.birthDate || null} onValueChange={(v) => onChange({ birthDate: v ?? "" })} />
            </Field>
            <Field label="Вид документа" htmlFor="hire-doc-type">
                <SelectField id="hire-doc-type" value={person.documentType} onChange={(selection) => onChange({ documentType: selection })}>
                    {documents.entries.map((x) => (
                        <option key={x.code} value={x.code}>
                            {x.name}
                        </option>
                    ))}
                </SelectField>
            </Field>
            <Field label="Серия и номер" htmlFor="hire-doc-number" error={errors["person.documentNumber"]}>
                <Input id="hire-doc-number" className="font-mono" value={person.documentNumber} onChange={(e) => onChange({ documentNumber: e.target.value.toUpperCase() })} />
            </Field>
            <p className="col-span-3 text-xs text-muted-foreground">
                Остальные данные физлица (адреса, контакты) заполняются потом в{" "}
                <Link to="/parties" className="underline underline-offset-4">
                    карточке лица
                </Link>
                .
            </p>
        </div>
    );
}
