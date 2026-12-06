import { useUnsavedForm } from "@/lib/use-unsaved-form";
import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Search, Upload } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { useOrgEmployeeCreate, useOrgEmployeeGet, useOrgEmployeeUpdate, usePartyFileList } from "@/api/generated/parties/parties";
import type { OrgEmployeeDto, PartyDto, PartyListItem, PersonDto, SaveOrgEmployeeRequest, SigningAuthority } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormSection, FormTabsLayout, Segmented, SideNote } from "@/components/common/form-tabs";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { roleLabel, useParties, useParty } from "./api";
import { usePartyFileUpload } from "./files-tab";
import { daysUntil, POA_WARNING_DAYS, useOrgEmployees } from "./org-employees-tab";
import { useNames } from "./party-form";
import { partyCrumb } from "./party-page";
import { Pill } from "./registers";

type SectionKey = "human" | "work" | "contacts" | "authority";
type PersonMode = "new" | "existing";

interface EmployeeForm {
    mode: PersonMode;
    person: PersonDto;
    personId: number | null;
    position: string;
    department: string;
    since: string | null;
    workPhone: string;
    workEmail: string;
    mailings: string[];
    authority: SigningAuthority;
    poaNumber: string;
    poaIssuedOn: string | null;
    poaValidUntil: string | null;
    poaScope: string;
    poaFileId: number | null;
    left: boolean;
    leftOn: string | null;
}

const emptyPerson: PersonDto = { lastName: "", firstName: "", middleName: null, birthDate: null, documentType: null, documentNumber: null };

const blank: EmployeeForm = {
    mode: "new",
    person: emptyPerson,
    personId: null,
    position: "",
    department: "",
    since: null,
    workPhone: "",
    workEmail: "",
    mailings: [],
    authority: "None",
    poaNumber: "",
    poaIssuedOn: null,
    poaValidUntil: null,
    poaScope: "",
    poaFileId: null,
    left: false,
    leftOn: null,
};

function fromEmployee(e: OrgEmployeeDto): EmployeeForm {
    const poa = e.powerOfAttorney;
    return {
        ...blank,
        mode: "existing",
        personId: e.personId,
        position: e.position,
        department: e.department ?? "",
        since: e.since,
        workPhone: e.workPhone ?? "",
        workEmail: e.workEmail ?? "",
        mailings: e.mailings,
        authority: e.authority,
        poaNumber: poa?.number ?? "",
        poaIssuedOn: poa?.issuedOn ?? null,
        poaValidUntil: poa?.validUntil ?? null,
        poaScope: poa?.scope ?? "",
        poaFileId: poa?.fileId ?? null,
        left: !!e.leftOn,
        leftOn: e.leftOn,
    };
}

const personModes: { key: PersonMode; label: string }[] = [
    { key: "new", label: "Новый человек" },
    { key: "existing", label: "Уже есть в базе" },
];

const authorityItems: { key: SigningAuthority; label: string }[] = [
    { key: "None", label: "Без права подписи" },
    { key: "Charter", label: "По уставу" },
    { key: "PowerOfAttorney", label: "По доверенности" },
];

const mailingItems: { key: string; label: string }[] = [
    { key: "contracts", label: "Договоры и платежи" },
    { key: "informing", label: "Копии писем Информирования" },
];

const filled = (v: string | null | undefined) => !!v && v.trim().length > 0;

function completeness(form: EmployeeForm, isNew: boolean) {
    const p = form.person;
    const poaOk = form.authority !== "PowerOfAttorney" || (filled(form.poaNumber) && !!form.poaIssuedOn && !!form.poaValidUntil);
    return {
        human: !isNew || (form.mode === "new"
            ? filled(p.lastName) && filled(p.firstName) && filled(p.documentType) === filled(p.documentNumber)
            : form.personId !== null),
        work: filled(form.position) && (!form.left || !!form.leftOn),
        contacts: filled(form.workPhone) || filled(form.workEmail),
        authority: poaOk,
    } satisfies Record<SectionKey, boolean>;
}

/** The server's field errors by section: «person.lastName», «position», «powerOfAttorney.number»… */
function sectionOf(field: string): SectionKey {
    const f = field.toLowerCase();
    if (f.startsWith("person")) return "human";
    if (f.startsWith("workphone") || f.startsWith("workemail") || f.startsWith("mailings")) return "contacts";
    if (f.startsWith("authority") || f.startsWith("powerofattorney")) return "authority";
    return "work";
}

function toRequest(form: EmployeeForm, isNew: boolean): SaveOrgEmployeeRequest {
    const text = (v: string) => (v.trim() ? v.trim() : null);
    return {
        personId: isNew && form.mode === "existing" ? form.personId : null,
        person:
            isNew && form.mode === "new"
                ? {
                      ...form.person,
                      lastName: form.person.lastName.trim(),
                      firstName: form.person.firstName.trim(),
                      middleName: form.person.middleName?.trim() || null,
                      birthDate: form.person.birthDate || null,
                      documentType: form.person.documentType || null,
                      documentNumber: form.person.documentNumber?.trim().toUpperCase() || null,
                  }
                : null,
        position: form.position.trim(),
        department: text(form.department),
        since: form.since,
        workPhone: text(form.workPhone),
        workEmail: text(form.workEmail),
        mailings: form.mailings,
        authority: form.authority,
        powerOfAttorney:
            form.authority === "PowerOfAttorney"
                ? { number: form.poaNumber.trim(), issuedOn: form.poaIssuedOn!, validUntil: form.poaValidUntil!, scope: text(form.poaScope), fileId: form.poaFileId }
                : null,
        leftOn: form.left ? form.leftOn : null,
    };
}

/** Design canvas P5: a new employee of an organization, a new individual or one already in the base. */
export function NewOrgEmployeePage({ partyId }: { partyId: number }) {
    return <EmployeePage partyId={partyId} />;
}

/** Design canvas P5: an employee of an organization, its position, contacts and authority to sign. */
export function OrgEmployeePage({ partyId, employeeId }: { partyId: number; employeeId: number }) {
    return <EmployeePage partyId={partyId} employeeId={employeeId} />;
}

function EmployeePage({ partyId, employeeId }: { partyId: number; employeeId?: number }) {
    const party = useParty(partyId);
    const isNew = employeeId === undefined;
    const employee = useOrgEmployeeGet(partyId, employeeId ?? 0, { query: { enabled: !isNew } });
    const org = party.data;
    const title = isNew ? "Новый сотрудник" : (employee.data?.name ?? "Сотрудник");
    const cardCrumb = { label: org?.displayName ?? "…", to: `/parties/${partyId}` };

    return (
        <PageBody>
            <PageHeader crumbs={[partyCrumb(org), cardCrumb, { label: "Сотрудники", to: `/parties/${partyId}` }, { label: title }]} title={title}>
                {org && <p className="text-[13px] text-muted-foreground">Сотрудник организации {org.displayName}</p>}
            </PageHeader>
            {party.error || employee.error ? (
                <ErrorBanner error={party.error ?? employee.error} />
            ) : !org || (!isNew && !employee.data) ? (
                <Skeleton className="h-80" />
            ) : (
                <EmployeeEditor key={employee.data?.id ?? "new"} party={org} initial={employee.data ?? null} />
            )}
        </PageBody>
    );
}

function EmployeeEditor({ party, initial }: { party: PartyDto; initial: OrgEmployeeDto | null }) {
    const toast = useToast();
    const navigate = useNavigate();
    const invalidate = useInvalidate();
    const isNew = initial === null;
    const [form, setForm] = React.useState<EmployeeForm>(() => (initial ? fromEmployee(initial) : blank));
    const [current, setCurrent] = React.useState<SectionKey>("human");
    const mutation = { onSuccess: () => invalidate("/api/parties") };
    const create = useOrgEmployeeCreate({ mutation });
    const update = useOrgEmployeeUpdate({ mutation });
    const save = isNew ? create : update;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const invalid = new Set(Object.keys(errors).map(sectionOf));
    const done = completeness(form, isNew);
    // ORG-20: the server offers editing the organization (a deal manager with pii.read); its employees go with it.
    const canEdit = party.actions.includes("Edit");
    useUnsavedForm(canEdit && JSON.stringify(form) !== JSON.stringify(initial ? fromEmployee(initial) : blank));
    const ready = done.human && done.work && done.authority;

    const set = (patch: Partial<EmployeeForm>) => setForm((f) => ({ ...f, ...patch }));
    const setPerson = (patch: Partial<PersonDto>) => setForm((f) => ({ ...f, person: { ...f.person, ...patch } }));
    const back = (saved = false) => void navigate({ to: "/parties/$partyId", params: { partyId: String(party.id) }, search: { tab: "employees" } as never, ignoreBlocker: saved });

    const sections: { key: SectionKey; label: string }[] = [
        { key: "human", label: "Человек" },
        { key: "work", label: "Работа" },
        { key: "contacts", label: "Контакты" },
        { key: "authority", label: "Полномочия" },
    ];

    const submit = () => {
        const data = toRequest(form, isNew);
        const handlers = {
            onSuccess: (e: OrgEmployeeDto) => {
                toast.success(isNew ? `Сотрудник «${e.name}» добавлен` : "Изменения сохранены");
                back(true);
            },
            onError: (error: unknown) => {
                const first = error instanceof ApiError ? Object.keys(error.fieldErrors)[0] : undefined;
                if (first) setCurrent(sectionOf(first));
            },
        };
        if (initial) update.mutate({ id: party.id, employeeId: initial.id, data }, handlers);
        else create.mutate({ id: party.id, data }, handlers);
    };

    return (
        <FormTabsLayout
            sections={sections.map((s) => ({ ...s, done: done[s.key], invalid: invalid.has(s.key) }))}
            current={current}
            onSelect={(k) => setCurrent(k as SectionKey)}
            actions={
                <>
                    <span />
                    <span className="flex gap-2">
                        <Button variant="outline" onClick={() => back()}>
                            Отмена
                        </Button>
                        {canEdit && (
                            <Button onClick={submit} pending={save.isPending} disabled={!ready}>
                                Сохранить
                            </Button>
                        )}
                    </span>
                </>
            }
            aside={<Aside party={party} form={form} canEdit={canEdit} />}
        >
            <ErrorBanner error={save.error} />
            <fieldset disabled={!canEdit} className="contents">
                {current === "human" && isNew && (
                    <FormSection
                        title="Человек"
                        hint={form.mode === "new" ? "Создадим физлицо по данным ниже" : "Найдите физлицо по ФИО: дубль одного человека ломает историю."}
                        action={<Segmented label="Человек" items={personModes} value={form.mode} onChange={(mode) => set({ mode })} />}
                    >
                        {form.mode === "new" ? (
                            <div className="grid grid-cols-3 gap-3.5">
                                <Field label="Фамилия" htmlFor="oe-last" error={errors["person.lastName"] ?? errors.person}>
                                    <Input id="oe-last" value={form.person.lastName} onChange={(e) => setPerson({ lastName: e.target.value })} />
                                </Field>
                                <Field label="Имя" htmlFor="oe-first" error={errors["person.firstName"]}>
                                    <Input id="oe-first" value={form.person.firstName} onChange={(e) => setPerson({ firstName: e.target.value })} />
                                </Field>
                                <Field label="Отчество" htmlFor="oe-middle">
                                    <Input id="oe-middle" value={form.person.middleName ?? ""} onChange={(e) => setPerson({ middleName: e.target.value })} />
                                </Field>
                                <Field label="Дата рождения" htmlFor="oe-birth" error={errors["person.birthDate"]}>
                                    <DateInput id="oe-birth" className="w-full" value={form.person.birthDate || null} onValueChange={(v) => setPerson({ birthDate: v ?? "" })} />
                                </Field>
                                <Field label="Вид документа" htmlFor="oe-doc-type">
                                    <DocumentTypeSelect value={form.person.documentType ?? ""} onChange={(documentType) => setPerson({ documentType })} />
                                </Field>
                                <Field label="Серия и номер" htmlFor="oe-doc-number" error={errors["person.documentNumber"]}>
                                    <Input
                                        id="oe-doc-number"
                                        className="font-mono"
                                        value={form.person.documentNumber ?? ""}
                                        onChange={(e) => {
                                            const documentNumber = e.target.value.toUpperCase();
                                            setPerson({ documentNumber, documentType: documentNumber.trim() ? form.person.documentType || "passport" : null });
                                        }}
                                    />
                                </Field>
                            </div>
                        ) : (
                            <PersonSearch partyId={party.id} selected={form.personId} onSelect={(personId) => set({ personId })} />
                        )}
                    </FormSection>
                )}

                {current === "human" && initial && (
                    <FormSection title="Человек" hint="Сотрудник привязан к физлицу из базы. Чтобы указать другого человека, добавьте нового сотрудника.">
                        <div className="flex items-center justify-between gap-3 border-[1.5px] border-selected px-4 py-3 text-[13px]">
                            <span className="font-medium">{initial.name}</span>
                            <Link
                                to="/parties/$partyId"
                                params={{ partyId: String(initial.personId) }}
                                className="shrink-0 text-muted-foreground underline underline-offset-4 hover:text-foreground"
                            >
                                Карточка физлица
                            </Link>
                        </div>
                    </FormSection>
                )}

                {current === "work" && (
                    <FormSection title="Работа">
                        <div className="grid grid-cols-3 gap-3.5">
                            <Field label="Должность" htmlFor="oe-position" error={errors.position} className="col-span-2">
                                <Input id="oe-position" value={form.position} onChange={(e) => set({ position: e.target.value })} />
                            </Field>
                            <Field label="Работает с" htmlFor="oe-since" error={errors.since}>
                                <DateInput id="oe-since" className="w-full" value={form.since} onValueChange={(since) => set({ since })} />
                            </Field>
                            <Field label="Отдел организации" htmlFor="oe-department" error={errors.department} className="col-span-2">
                                <Input id="oe-department" value={form.department} onChange={(e) => set({ department: e.target.value })} />
                            </Field>
                        </div>
                        {!isNew && (
                            <div className="flex flex-wrap items-end gap-3.5 border-t pt-3.5">
                                <label className="flex h-9 items-center gap-2.5 text-sm">
                                    <Checkbox checked={form.left} onCheckedChange={(v) => set({ left: v === true, leftOn: v === true ? (form.leftOn ?? today()) : null })} />
                                    Больше не работает
                                </label>
                                {form.left && (
                                    <Field label="Дата увольнения" htmlFor="oe-left" error={errors.leftOn}>
                                        <DateInput id="oe-left" value={form.leftOn} onValueChange={(leftOn) => set({ leftOn })} />
                                    </Field>
                                )}
                            </div>
                        )}
                    </FormSection>
                )}

                {current === "contacts" && (
                    <FormSection title="Контакты" hint="Рабочие контакты в этой организации.">
                        <div className="grid grid-cols-2 gap-3.5">
                            <Field label="Рабочий телефон" htmlFor="oe-phone" error={errors.workPhone}>
                                <Input id="oe-phone" type="tel" value={form.workPhone} onChange={(e) => set({ workPhone: e.target.value })} />
                            </Field>
                            <Field label="Рабочая почта" htmlFor="oe-email" error={errors.workEmail}>
                                <Input id="oe-email" type="email" value={form.workEmail} onChange={(e) => set({ workEmail: e.target.value })} />
                            </Field>
                        </div>
                        <div className="flex flex-col gap-2.5">
                            <span className="text-sm font-medium">Получает письма</span>
                            {mailingItems.map((m) => (
                                <label key={m.key} className="flex items-center gap-2.5 text-sm">
                                    <Checkbox
                                        checked={form.mailings.includes(m.key)}
                                        onCheckedChange={(v) =>
                                            set({ mailings: v === true ? [...form.mailings.filter((x) => x !== m.key), m.key] : form.mailings.filter((x) => x !== m.key) })
                                        }
                                    />
                                    {m.label}
                                </label>
                            ))}
                        </div>
                    </FormSection>
                )}

                {current === "authority" && (
                    <FormSection
                        title="Полномочия"
                        hint="Кто может подписывать договоры от имени организации."
                        action={<Segmented label="Полномочия" items={authorityItems} value={form.authority} onChange={(authority) => set({ authority })} />}
                    >
                        {form.authority === "PowerOfAttorney" ? (
                            <PowerOfAttorneyFields partyId={party.id} form={form} errors={errors} onChange={set} />
                        ) : (
                            <p className="text-[13px] text-muted-foreground">
                                {form.authority === "Charter" ? "Подписывает по уставу организации, без доверенности." : "Не подписывает договоры от имени организации."}
                            </p>
                        )}
                    </FormSection>
                )}
            </fieldset>
        </FormTabsLayout>
    );
}

function PowerOfAttorneyFields({
    partyId,
    form,
    errors,
    onChange,
}: {
    partyId: number;
    form: EmployeeForm;
    errors: Record<string, string[]>;
    onChange: (patch: Partial<EmployeeForm>) => void;
}) {
    const files = usePartyFileList(partyId);
    const { upload, pending, error } = usePartyFileUpload(partyId);
    const input = React.useRef<HTMLInputElement>(null);
    const linked = form.poaFileId !== null ? files.data?.find((f) => f.id === form.poaFileId) : undefined;

    const onFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
        const file = e.target.files?.[0];
        e.target.value = "";
        if (!file) return;
        try {
            const saved = await upload(file);
            onChange({ poaFileId: saved.id });
        } catch {
            // The banner under the scan shows the reason.
        }
    };

    return (
        <div className="flex flex-col gap-3.5">
            <div className="grid grid-cols-3 gap-3.5">
                <Field label="Доверенность №" htmlFor="oe-poa-number" error={errors["powerOfAttorney.number"] ?? errors.powerOfAttorney}>
                    <Input id="oe-poa-number" value={form.poaNumber} onChange={(e) => onChange({ poaNumber: e.target.value })} />
                </Field>
                <Field label="Выдана" htmlFor="oe-poa-issued" error={errors["powerOfAttorney.issuedOn"]}>
                    <DateInput id="oe-poa-issued" className="w-full" value={form.poaIssuedOn} onValueChange={(poaIssuedOn) => onChange({ poaIssuedOn })} />
                </Field>
                <Field label="Действует до" htmlFor="oe-poa-until" error={errors["powerOfAttorney.validUntil"]} hint={`Предупредим менеджера за ${POA_WARNING_DAYS} дней`}>
                    <DateInput id="oe-poa-until" className="w-full" value={form.poaValidUntil} onValueChange={(poaValidUntil) => onChange({ poaValidUntil })} />
                </Field>
                <Field label="Может подписывать" htmlFor="oe-poa-scope" error={errors["powerOfAttorney.scope"]} className="col-span-3">
                    <Input id="oe-poa-scope" placeholder="договоры лизинга, акты" value={form.poaScope} onChange={(e) => onChange({ poaScope: e.target.value })} />
                </Field>
            </div>
            <div className="flex flex-col gap-2">
                <span className="text-sm font-medium">Скан доверенности</span>
                <div className="flex items-center gap-3 border px-3.5 py-2.5 text-[13px]">
                    <span className={cn("grow truncate", !linked && "text-muted-foreground")}>
                        {linked ? linked.name : form.poaFileId !== null ? "Файл прикреплён" : "Скан не загружен"}
                    </span>
                    <input ref={input} type="file" accept=".pdf,.jpg,.jpeg,.png" className="hidden" aria-label="Скан доверенности" onChange={(e) => void onFile(e)} />
                    <Button variant="outline" size="sm" pending={pending} onClick={() => input.current?.click()}>
                        <Upload aria-hidden /> {form.poaFileId !== null ? "Заменить" : "Загрузить"}
                    </Button>
                </div>
                <p className="text-xs text-muted-foreground">PDF, JPG или PNG. Скан сохранится в файлах организации.</p>
                <ErrorBanner error={error} />
            </div>
        </div>
    );
}

function DocumentTypeSelect({ value, onChange }: { value: string; onChange: (v: string) => void }) {
    const documents = useNames("document-types");
    return (
        <SelectField id="oe-doc-type" value={value} onChange={(selection) => onChange(selection)}>
            <option value="">Не указан</option>
            {documents.entries.map((x) => (
                <option key={x.code} value={x.code}>
                    {x.name}
                </option>
            ))}
        </SelectField>
    );
}

/** An individual already in the base, found by name; one already working here cannot be picked twice. */
function PersonSearch({ partyId, selected, onSelect }: { partyId: number; selected: number | null; onSelect: (id: number) => void }) {
    const [q, setQ] = React.useState("");
    const [query, setQuery] = React.useState("");
    React.useEffect(() => {
        const t = setTimeout(() => setQuery(q.trim()), 300);
        return () => clearTimeout(t);
    }, [q]);
    const found = useParties({ q: query || undefined, kind: "Individual" });
    const employees = useOrgEmployees(partyId, true);
    const working = new Set((employees.data ?? []).filter((e) => !e.leftOn).map((e) => e.personId));

    return (
        <>
            <div className="relative">
                <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
                <Input aria-label="Поиск человека" placeholder="ФИО" className="pl-9" value={q} onChange={(e) => setQ(e.target.value)} autoFocus />
            </div>
            <ErrorBanner error={found.error} />
            <People items={found.data?.items} working={working} selected={selected} onSelect={onSelect} />
        </>
    );
}

function People({ items, working, selected, onSelect }: { items?: PartyListItem[]; working: Set<number>; selected: number | null; onSelect: (id: number) => void }) {
    if (!items) return <Skeleton className="h-32" />;
    if (items.length === 0) return <p className="py-2 text-[13px] text-muted-foreground">Никого не нашли.</p>;
    return (
        <div role="radiogroup" aria-label="Найденные люди" className="flex flex-col divide-y border">
            {items.slice(0, 8).map((p) => {
                const already = working.has(p.id);
                return (
                    <button
                        key={p.id}
                        type="button"
                        role="radio"
                        aria-checked={selected === p.id}
                        disabled={already}
                        onClick={() => onSelect(p.id)}
                        className={cn("flex items-center gap-3 px-3.5 py-2.5 text-left disabled:opacity-60", selected === p.id ? "bg-amber-50" : "hover:bg-zinc-50")}
                    >
                        <span
                            aria-hidden
                            className={cn("size-4 shrink-0 border-[1.5px]", selected === p.id ? "border-[5px] border-amber-600" : "border-zinc-300")}
                        />
                        <span className="grow text-sm font-medium">{p.displayName}</span>
                        {already && <Pill>уже сотрудник</Pill>}
                    </button>
                );
            })}
        </div>
    );
}

function Aside({ party, form, canEdit }: { party: PartyDto; form: EmployeeForm; canEdit: boolean }) {
    const employees = useOrgEmployees(party.id, true);
    const current = (employees.data ?? []).filter((e) => !e.leftOn || e.leftOn > today());
    const expiresIn = form.authority === "PowerOfAttorney" && form.poaValidUntil && !form.left ? daysUntil(form.poaValidUntil) : null;
    return (
        <>
            <SideNote tone="box" title={party.displayName}>
                <dl className="flex flex-col gap-1.5">
                    <Row label="Сотрудников">{employees.data ? current.length : "…"}</Row>
                    <Row label="Подписантов">{employees.data ? current.filter((e) => e.canSign).length : "…"}</Row>
                    <Row label="Роли">{party.roles.length > 0 ? party.roles.map(roleLabel).join(", ") : "нет"}</Row>
                </dl>
            </SideNote>
            {expiresIn !== null && expiresIn >= 0 && expiresIn <= POA_WARNING_DAYS && (
                <SideNote tone="warn" role="alert">
                    Доверенность истекает через {expiresIn} дн.
                </SideNote>
            )}
            {expiresIn !== null && expiresIn < 0 && (
                <SideNote tone="warn" role="alert">
                    Срок доверенности истёк: по ней нельзя подписывать договоры.
                </SideNote>
            )}
            {!canEdit && (
                <SideNote tone="warn" role="alert">
                    Изменять сотрудников организации может менеджер по сделкам с доступом к персональным данным.
                </SideNote>
            )}
        </>
    );
}

function Row({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="flex justify-between gap-3">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="text-right font-medium">{children}</dd>
        </div>
    );
}
