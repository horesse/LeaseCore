import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { History, Plus, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { Address, BankAccount, Contact, Party, PartyKind, PartyRole, PartyVersion, Person } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { ComplianceBadge, CompliancePanel } from "./compliance";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useOrgUnits } from "@/features/admin/api";
import { useEntries } from "@/features/reference/api";
import { addressKindLabels, contactKindLabels, kindLabels, roleLabel, useParty, usePartyHistory, usePartyMutations, type SaveParty } from "./api";

interface PartySearch {
    asOf?: string;
    edit?: boolean;
}

/** PER-1–4: a party card with its change history; any stored moment can be opened (Hindsight AsOf). */
export function PartyPage({ partyId }: { partyId: number }) {
    const search = useSearch({ from: "/parties/$partyId" }) as PartySearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const party = useParty(partyId, search.asOf);
    const history = usePartyHistory(partyId);
    // ORG-9: editing needs the real values, so it needs pii.read as well.
    const canEdit = has(Roles.DealManager) && has(Roles.PiiRead) && !search.asOf;
    const [complianceOpen, setComplianceOpen] = React.useState(false);
    const isClient = party.data?.roles.some((r) => r.kind === "Client") ?? false;
    const setSearch = (patch: Partial<PartySearch>) => void navigate({ to: ".", search: ((s: PartySearch) => ({ ...s, ...patch })) as never, replace: true });

    if (party.error) {
        return (
            <>
                <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица", to: "/parties" }, { label: "Лицо" }]} />
                <div className="p-6">
                    <ErrorBanner error={party.error} />
                </div>
            </>
        );
    }

    const data = party.data;
    return (
        <>
            <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица", to: "/parties" }, { label: data?.displayName ?? "…" }]} />
            {!data ? (
                <div className="flex flex-col gap-3 p-6">
                    <Skeleton className="h-8 w-96" />
                    <Skeleton className="h-60" />
                </div>
            ) : search.edit && canEdit ? (
                <PartyForm
                    initial={data}
                    onCancel={() => setSearch({ edit: undefined })}
                    onSaved={() => setSearch({ edit: undefined })}
                />
            ) : (
                <>
                    <PageTitle
                        title={
                            <span className="flex items-center gap-3">
                                {data.displayName}
                                <Badge variant="outline">{kindLabels[data.kind]}</Badge>
                                {isClient && <ComplianceBadge status={data.compliance} />}
                            </span>
                        }
                    >
                        {isClient && has(Roles.Compliance) && !search.asOf && (
                            <Button variant="outline" onClick={() => setComplianceOpen(true)}>
                                Комплаенс-проверка
                            </Button>
                        )}
                        {canEdit && (
                            <Button variant="outline" onClick={() => setSearch({ edit: true })}>
                                Изменить
                            </Button>
                        )}
                    </PageTitle>
                    <div className="grid grid-cols-[minmax(0,1fr)_360px] gap-6 px-6 pb-8">
                        <div className="flex flex-col gap-4">
                            {search.asOf && (
                                <div role="status" className="flex items-center justify-between rounded-lg border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900">
                                    <span className="flex items-center gap-2">
                                        <History className="size-4" aria-hidden />
                                        Данные на {formatMoment(search.asOf)}: так карточка выглядела в этот момент
                                    </span>
                                    <Button variant="outline" size="sm" onClick={() => setSearch({ asOf: undefined })}>
                                        К текущим данным
                                    </Button>
                                </div>
                            )}
                            <PartyDetails party={data} />
                        </div>
                        {isClient && <CompliancePanel partyId={data.id} partyName={data.displayName} open={complianceOpen} onOpenChange={setComplianceOpen} />}
                        <HistoryPanel versions={history.data} loading={history.isLoading} asOf={search.asOf} onOpen={(asOf) => setSearch({ asOf, edit: undefined })} />
                    </div>
                </>
            )}
        </>
    );
}

/** PER-1: a new party is a document, so it gets its own page, not a side panel. */
export function NewPartyPage() {
    const navigate = useNavigate();
    const { kind } = useSearch({ from: "/parties/new" }) as { kind?: string };
    const initialKind: PartyKind = kind === "Individual" || kind === "Entrepreneur" ? kind : "Organization";
    return (
        <>
            <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица", to: "/parties" }, { label: "Новое лицо" }]} />
            <PartyForm
                key={initialKind}
                initial={null}
                initialKind={initialKind}
                onCancel={() => void navigate({ to: "/parties" })}
                onSaved={(p) => void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } })}
            />
        </>
    );
}

function useNames(code: string) {
    const entries = useEntries(code);
    return {
        entries: entries.data ?? [],
        name: (value: string | null | undefined) => (value ? (entries.data?.find((e) => e.code === value)?.name ?? value) : EMPTY),
    };
}

function Section({ title, children, action }: { title: string; children: React.ReactNode; action?: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-4 rounded-xl border px-5 py-4">
            <div className="flex items-center justify-between">
                <h2 className="text-[15px] font-semibold">{title}</h2>
                {action}
            </div>
            {children}
        </section>
    );
}

function Facts({ items }: { items: [string, React.ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[200px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-[13px]">
            {items.map(([label, value]) => (
                <React.Fragment key={label}>
                    <dt className="text-muted-foreground">{label}</dt>
                    <dd>{value || EMPTY}</dd>
                </React.Fragment>
            ))}
        </dl>
    );
}

function PartyDetails({ party }: { party: Party }) {
    const units = useOrgUnits();
    const documents = useNames("document-types");
    const legalForms = useNames("legal-forms");
    const countries = useNames("countries");
    const banks = useNames("banks");
    const p = party.person;
    const o = party.organization;

    return (
        <>
            <Section title="Реквизиты">
                <Facts
                    items={[
                        ...(o
                            ? ([
                                  ["Наименование", o.name],
                                  ["Организационно-правовая форма", legalForms.name(o.legalForm)],
                                  ["Руководитель", o.headName],
                              ] as [string, React.ReactNode][])
                            : []),
                        ...(p
                            ? ([
                                  ["ФИО", [p.lastName, p.firstName, p.middleName].filter(Boolean).join(" ")],
                                  ["Дата рождения", formatDate(p.birthDate)],
                                  ["Документ", `${documents.name(p.documentType)}, ${p.documentNumber}`],
                              ] as [string, React.ReactNode][])
                            : []),
                        ...(party.kind !== "Individual" ? ([["УНП", <span className="tabular font-mono">{party.unp}</span>]] as [string, React.ReactNode][]) : []),
                        [
                            "Роли",
                            <span className="flex flex-wrap gap-1">
                                {party.roles.map((r) => (
                                    <Badge key={`${r.kind}-${r.partnerKind}`} variant="secondary">
                                        {roleLabel(r)}
                                    </Badge>
                                ))}
                            </span>,
                        ],
                        ["Обслуживает подразделение", units.data?.find((u) => u.id === party.ownerUnitId)?.name],
                    ]}
                />
            </Section>
            <Section title="Контакты">
                {party.contacts.length === 0 ? (
                    <p className="text-[13px] text-muted-foreground">Контактов нет</p>
                ) : (
                    <Facts items={party.contacts.map((c, i) => [`${contactKindLabels[c.kind]}${i > 0 ? ` ${i + 1}` : ""}`, `${c.value}${c.note ? ` · ${c.note}` : ""}`])} />
                )}
            </Section>
            <Section title="Адреса">
                {party.addresses.length === 0 ? (
                    <p className="text-[13px] text-muted-foreground">Адресов нет</p>
                ) : (
                    <Facts
                        items={party.addresses.map((a) => [
                            addressKindLabels[a.kind],
                            [a.postalCode, countries.name(a.countryCode), a.city, a.line].filter(Boolean).join(", "),
                        ])}
                    />
                )}
            </Section>
            <Section title="Банковские счета">
                {party.bankAccounts.length === 0 ? (
                    <p className="text-[13px] text-muted-foreground">Счетов нет</p>
                ) : (
                    <Facts items={party.bankAccounts.map((b) => [`${b.currencyCode}`, <span><span className="font-mono">{b.iban}</span> · {banks.name(b.bankBic)}</span>])} />
                )}
            </Section>
        </>
    );
}

const pathLabels: Record<string, string> = {
    DisplayName: "Наименование",
    Unp: "УНП",
    Roles: "Роли",
    Contacts: "Контакты",
    Addresses: "Адреса",
    BankAccounts: "Счета",
    "Person.LastName": "Фамилия",
    "Person.FirstName": "Имя",
    "Person.MiddleName": "Отчество",
    "Person.BirthDate": "Дата рождения",
    "Person.DocumentType": "Тип документа",
    "Person.DocumentNumber": "Номер документа",
    "Organization.Name": "Наименование",
    "Organization.LegalForm": "ОПФ",
    "Organization.HeadName": "Руководитель",
    OwnerUnitId: "Подразделение",
};

function show(value: unknown): string {
    if (value === null || value === undefined || value === "") return EMPTY;
    if (typeof value === "string") return /^\d{4}-\d{2}-\d{2}$/.test(value) ? formatDate(value) : value;
    if (Array.isArray(value)) return `${value.length} шт.`;
    return typeof value === "object" ? "изменено" : String(value);
}

/** PER-4: who changed what and when. Opening a version shows the card as of that moment. */
function HistoryPanel({ versions, loading, asOf, onOpen }: { versions?: PartyVersion[]; loading: boolean; asOf?: string; onOpen: (asOf: string) => void }) {
    return (
        <aside aria-label="История изменений" className="flex flex-col gap-3 self-start rounded-xl border bg-zinc-50/60 p-4">
            <h2 className="text-[15px] font-semibold">История изменений</h2>
            {loading ? (
                <Skeleton className="h-32" />
            ) : !versions || versions.length === 0 ? (
                <p className="text-[13px] text-muted-foreground">Изменений нет</p>
            ) : (
                <ol className="flex flex-col gap-2">
                    {versions.map((v, i) => {
                        const current = asOf ? asOf === v.validFrom : i === 0;
                        const changes = v.changes.filter((c) => c.path !== "DisplayName");
                        return (
                            <li key={v.validFrom} className={cn("flex flex-col gap-1 rounded-lg border bg-background px-3 py-2.5", current && "border-zinc-400")}>
                                <div className="flex items-center justify-between gap-2">
                                    <span className="tabular text-[13px] font-medium">{formatMoment(v.validFrom)}</span>
                                    {current ? (
                                        <Badge variant="secondary">{i === 0 && !asOf ? "текущая" : "открыта"}</Badge>
                                    ) : (
                                        <Button variant="ghost" size="sm" className="h-6 px-2 text-xs" onClick={() => onOpen(v.validFrom)}>
                                            Открыть
                                        </Button>
                                    )}
                                </div>
                                <span className="text-xs text-muted-foreground">{v.changedByName ?? v.changedBy ?? "система"}</span>
                                {i === versions.length - 1 ? (
                                    <span className="text-xs text-zinc-700">Создано</span>
                                ) : changes.length === 0 ? (
                                    <span className="text-xs text-zinc-700">Без изменений полей</span>
                                ) : (
                                    <ul className="flex flex-col gap-0.5 text-xs text-zinc-700">
                                        {changes.map((c) => (
                                            <li key={c.path}>
                                                {pathLabels[c.path] ?? c.path}: <span className="text-muted-foreground line-through">{show(c.oldValue)}</span> → {show(c.newValue)}
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </li>
                        );
                    })}
                </ol>
            )}
        </aside>
    );
}

const emptyPerson: Person = { lastName: "", firstName: "", middleName: null, birthDate: "", documentType: "passport", documentNumber: "" };

function toForm(party: Party | null, kind: PartyKind): SaveParty {
    if (party) {
        return {
            kind: party.kind,
            person: party.person,
            organization: party.organization,
            unp: party.unp,
            roles: party.roles.filter((r) => r.kind !== "Employee"),
            contacts: party.contacts,
            addresses: party.addresses,
            bankAccounts: party.bankAccounts,
        };
    }
    return {
        kind,
        person: kind === "Organization" ? null : { ...emptyPerson },
        organization: kind === "Organization" ? { name: "", legalForm: "ooo", headName: null } : null,
        unp: null,
        roles: [{ kind: "Client", partnerKind: null }],
        contacts: [],
        addresses: [],
        bankAccounts: [],
    };
}

const roleOptions: { role: PartyRole; label: string }[] = [
    { role: { kind: "Client", partnerKind: null }, label: "Клиент" },
    { role: { kind: "Partner", partnerKind: "Supplier" }, label: "Партнёр: поставщик" },
    { role: { kind: "Partner", partnerKind: "Agent" }, label: "Партнёр: агент" },
];
const sameRole = (a: PartyRole, b: PartyRole) => a.kind === b.kind && (a.partnerKind ?? null) === (b.partnerKind ?? null);

/** Create or edit a party. Roles are only added here: the employee role comes from «Сотрудники». */
function PartyForm({
    initial,
    initialKind = "Organization",
    onCancel,
    onSaved,
}: {
    initial: Party | null;
    initialKind?: PartyKind;
    onCancel: () => void;
    onSaved: (party: Party) => void;
}) {
    const [form, setForm] = React.useState<SaveParty>(() => toForm(initial, initialKind));
    const { create, update } = usePartyMutations();
    const mutation = initial ? update : create;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
    const documents = useNames("document-types");
    const legalForms = useNames("legal-forms");
    const countries = useNames("countries");
    const banks = useNames("banks");
    const currencies = useNames("currencies");
    const navigate = useNavigate();

    const set = (patch: Partial<SaveParty>) => setForm((f) => ({ ...f, ...patch }));
    const setPerson = (patch: Partial<Person>) => setForm((f) => ({ ...f, person: { ...(f.person ?? emptyPerson), ...patch } }));
    const kind = form.kind;

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        const body: SaveParty = { ...form, unp: form.unp?.trim() || null, person: form.person && { ...form.person, middleName: form.person.middleName || null } };
        const done = {
            onSuccess: (party: Party) => {
                toast.success(initial ? "Изменения сохранены" : `Лицо «${party.displayName}» создано`);
                onSaved(party);
            },
        };
        if (initial) update.mutate({ ...body, id: initial.id }, done);
        else create.mutate(body, done);
    };

    const list = <T,>(items: T[], key: "contacts" | "addresses" | "bankAccounts", index: number, patch: Partial<T>) =>
        set({ [key]: items.map((x, i) => (i === index ? { ...x, ...patch } : x)) } as Partial<SaveParty>);

    return (
        <form onSubmit={submit} className="flex grow flex-col">
            <PageTitle title={initial ? initial.displayName : "Новое лицо"} />
            <div className="flex max-w-[960px] flex-col gap-4 px-6 pb-6">
                <ErrorBanner error={mutation.error} />
                <Section title="Кто это">
                    <div className="flex flex-col gap-2">
                        <span className="text-sm font-medium">Тип лица</span>
                        <div role="radiogroup" aria-label="Тип лица" className="flex w-fit gap-1 rounded-lg bg-zinc-100 p-1">
                            {(Object.keys(kindLabels) as PartyKind[]).map((k) => (
                                <button
                                    key={k}
                                    type="button"
                                    role="radio"
                                    aria-checked={kind === k}
                                    disabled={!!initial}
                                    onClick={() => void navigate({ to: "/parties/new", search: { kind: k } as never, replace: true })}
                                    className={cn(
                                        "h-8 rounded-md px-4 text-[13px] disabled:cursor-not-allowed",
                                        kind === k ? "bg-background font-medium shadow-sm" : "text-muted-foreground hover:text-foreground",
                                    )}
                                >
                                    {kindLabels[k]}
                                </button>
                            ))}
                        </div>
                        {initial && <span className="text-xs text-muted-foreground">Тип лица после создания не меняется</span>}
                    </div>

                    {kind === "Organization" && form.organization && (
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Наименование" htmlFor="org-name" error={errors.organization} className="col-span-2">
                                <Input id="org-name" value={form.organization.name} onChange={(e) => set({ organization: { ...form.organization!, name: e.target.value } })} />
                            </Field>
                            <Field label="Организационно-правовая форма" htmlFor="org-form">
                                <NativeSelect id="org-form" value={form.organization.legalForm} onChange={(e) => set({ organization: { ...form.organization!, legalForm: e.target.value } })}>
                                    {legalForms.entries.map((x) => (
                                        <option key={x.code} value={x.code}>
                                            {x.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Руководитель" htmlFor="org-head">
                                <Input id="org-head" value={form.organization.headName ?? ""} onChange={(e) => set({ organization: { ...form.organization!, headName: e.target.value || null } })} />
                            </Field>
                        </div>
                    )}

                    {kind !== "Organization" && form.person && (
                        <div className="grid grid-cols-3 gap-4">
                            <Field label="Фамилия" htmlFor="person-last" error={errors.person}>
                                <Input id="person-last" value={form.person.lastName} onChange={(e) => setPerson({ lastName: e.target.value })} />
                            </Field>
                            <Field label="Имя" htmlFor="person-first">
                                <Input id="person-first" value={form.person.firstName} onChange={(e) => setPerson({ firstName: e.target.value })} />
                            </Field>
                            <Field label="Отчество" htmlFor="person-middle">
                                <Input id="person-middle" value={form.person.middleName ?? ""} onChange={(e) => setPerson({ middleName: e.target.value })} />
                            </Field>
                            <Field label="Дата рождения" htmlFor="person-birth">
                                <DateInput id="person-birth" value={form.person.birthDate || null} onValueChange={(v) => setPerson({ birthDate: v ?? "" })} />
                            </Field>
                            <Field label="Документ" htmlFor="person-doc-type">
                                <NativeSelect id="person-doc-type" value={form.person.documentType} onChange={(e) => setPerson({ documentType: e.target.value })}>
                                    {documents.entries.map((x) => (
                                        <option key={x.code} value={x.code}>
                                            {x.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Номер документа" htmlFor="person-doc-number">
                                <Input id="person-doc-number" className="font-mono" value={form.person.documentNumber} onChange={(e) => setPerson({ documentNumber: e.target.value })} />
                            </Field>
                        </div>
                    )}

                    {kind !== "Individual" && (
                        <Field label="УНП" htmlFor="party-unp" hint="9 цифр или латинских заглавных букв" error={errors.unp} className="w-60">
                            <Input id="party-unp" className="font-mono" value={form.unp ?? ""} onChange={(e) => set({ unp: e.target.value.toUpperCase() })} />
                        </Field>
                    )}

                    <div className="flex flex-col gap-2">
                        <span className="text-sm font-medium">Роли</span>
                        <div className="flex flex-wrap gap-5">
                            {roleOptions.map(({ role, label }) => {
                                const held = !!initial?.roles.some((r) => sameRole(r, role));
                                const checked = form.roles.some((r) => sameRole(r, role));
                                return (
                                    <label key={label} className="flex items-center gap-2 text-sm">
                                        <Checkbox
                                            checked={checked}
                                            disabled={held}
                                            onCheckedChange={(v) => set({ roles: v === true ? [...form.roles, role] : form.roles.filter((r) => !sameRole(r, role)) })}
                                        />
                                        {label}
                                    </label>
                                );
                            })}
                        </div>
                        <span className="text-xs text-muted-foreground">Одно лицо может иметь несколько ролей. Роль работника назначается в разделе «Сотрудники».</span>
                    </div>
                </Section>

                <Section
                    title="Контакты"
                    action={
                        <Button variant="outline" size="sm" onClick={() => set({ contacts: [...form.contacts, { kind: "Phone", value: "", note: null }] })}>
                            <Plus />
                            Контакт
                        </Button>
                    }
                >
                    {form.contacts.length === 0 && <p className="text-[13px] text-muted-foreground">Контактов нет</p>}
                    {form.contacts.map((c, i) => (
                        <div key={i} className="flex items-start gap-2">
                            <NativeSelect aria-label={`Контакт ${i + 1}: вид`} className="w-40" value={c.kind} onChange={(e) => list<Contact>(form.contacts, "contacts", i, { kind: e.target.value as Contact["kind"] })}>
                                {Object.entries(contactKindLabels).map(([k, label]) => (
                                    <option key={k} value={k}>
                                        {label}
                                    </option>
                                ))}
                            </NativeSelect>
                            <div className="flex grow flex-col gap-1">
                                <Input aria-label={`Контакт ${i + 1}: значение`} value={c.value} onChange={(e) => list<Contact>(form.contacts, "contacts", i, { value: e.target.value })} />
                                {errors[`contacts[${i}]`] && <span className="text-xs text-destructive">{errors[`contacts[${i}]`].join(" ")}</span>}
                            </div>
                            <Input aria-label={`Контакт ${i + 1}: примечание`} className="w-56" placeholder="Примечание" value={c.note ?? ""} onChange={(e) => list<Contact>(form.contacts, "contacts", i, { note: e.target.value || null })} />
                            <RemoveButton label={`Убрать контакт ${i + 1}`} onClick={() => set({ contacts: form.contacts.filter((_, j) => j !== i) })} />
                        </div>
                    ))}
                </Section>

                <Section
                    title="Адреса"
                    action={
                        <Button
                            variant="outline"
                            size="sm"
                            onClick={() => set({ addresses: [...form.addresses, { kind: kind === "Individual" ? "Residence" : "Legal", countryCode: "BY", city: "", line: "", postalCode: null }] })}
                        >
                            <Plus />
                            Адрес
                        </Button>
                    }
                >
                    {form.addresses.length === 0 && <p className="text-[13px] text-muted-foreground">Адресов нет</p>}
                    {form.addresses.map((a, i) => (
                        <div key={i} className="grid grid-cols-[150px_140px_100px_160px_minmax(0,1fr)_36px] items-start gap-2">
                            <NativeSelect aria-label={`Адрес ${i + 1}: вид`} value={a.kind} onChange={(e) => list<Address>(form.addresses, "addresses", i, { kind: e.target.value as Address["kind"] })}>
                                {Object.entries(addressKindLabels).map(([k, label]) => (
                                    <option key={k} value={k}>
                                        {label}
                                    </option>
                                ))}
                            </NativeSelect>
                            <NativeSelect aria-label={`Адрес ${i + 1}: страна`} value={a.countryCode} onChange={(e) => list<Address>(form.addresses, "addresses", i, { countryCode: e.target.value })}>
                                {countries.entries.map((x) => (
                                    <option key={x.code} value={x.code}>
                                        {x.name}
                                    </option>
                                ))}
                            </NativeSelect>
                            <Input aria-label={`Адрес ${i + 1}: индекс`} placeholder="Индекс" value={a.postalCode ?? ""} onChange={(e) => list<Address>(form.addresses, "addresses", i, { postalCode: e.target.value || null })} />
                            <Input aria-label={`Адрес ${i + 1}: город`} placeholder="Город" value={a.city} onChange={(e) => list<Address>(form.addresses, "addresses", i, { city: e.target.value })} />
                            <Input aria-label={`Адрес ${i + 1}: улица, дом`} placeholder="Улица, дом, помещение" value={a.line} onChange={(e) => list<Address>(form.addresses, "addresses", i, { line: e.target.value })} />
                            <RemoveButton label={`Убрать адрес ${i + 1}`} onClick={() => set({ addresses: form.addresses.filter((_, j) => j !== i) })} />
                        </div>
                    ))}
                </Section>

                <Section
                    title="Банковские счета"
                    action={
                        <Button variant="outline" size="sm" onClick={() => set({ bankAccounts: [...form.bankAccounts, { iban: "", currencyCode: "BYN", bankBic: banks.entries[0]?.code ?? "" }] })}>
                            <Plus />
                            Счёт
                        </Button>
                    }
                >
                    {form.bankAccounts.length === 0 && <p className="text-[13px] text-muted-foreground">Счетов нет</p>}
                    {form.bankAccounts.map((b, i) => (
                        <div key={i} className="grid grid-cols-[minmax(0,1fr)_110px_260px_36px] items-start gap-2">
                            <div className="flex flex-col gap-1">
                                <Input
                                    aria-label={`Счёт ${i + 1}: IBAN`}
                                    className="font-mono"
                                    placeholder="BY00 XXXX 0000 0000 0000 0000 0000"
                                    value={b.iban}
                                    onChange={(e) => list<BankAccount>(form.bankAccounts, "bankAccounts", i, { iban: e.target.value.toUpperCase() })}
                                />
                                {errors[`bankAccounts[${i}]`] && <span className="text-xs text-destructive">{errors[`bankAccounts[${i}]`].join(" ")}</span>}
                            </div>
                            <NativeSelect aria-label={`Счёт ${i + 1}: валюта`} value={b.currencyCode} onChange={(e) => list<BankAccount>(form.bankAccounts, "bankAccounts", i, { currencyCode: e.target.value })}>
                                {currencies.entries.map((x) => (
                                    <option key={x.code} value={x.code}>
                                        {x.code}
                                    </option>
                                ))}
                            </NativeSelect>
                            <NativeSelect aria-label={`Счёт ${i + 1}: банк`} value={b.bankBic} onChange={(e) => list<BankAccount>(form.bankAccounts, "bankAccounts", i, { bankBic: e.target.value })}>
                                {banks.entries.map((x) => (
                                    <option key={x.code} value={x.code}>
                                        {x.name}
                                    </option>
                                ))}
                            </NativeSelect>
                            <RemoveButton label={`Убрать счёт ${i + 1}`} onClick={() => set({ bankAccounts: form.bankAccounts.filter((_, j) => j !== i) })} />
                        </div>
                    ))}
                </Section>
            </div>
            <div className="sticky bottom-0 mt-auto flex items-center justify-end gap-2 border-t bg-background px-6 py-3">
                <Button variant="outline" onClick={onCancel}>
                    Отмена
                </Button>
                <Button type="submit" pending={mutation.isPending}>
                    {initial ? "Сохранить" : "Создать лицо"}
                </Button>
            </div>
        </form>
    );
}

function RemoveButton({ label, onClick }: { label: string; onClick: () => void }) {
    return (
        <Button variant="ghost" size="icon" aria-label={label} onClick={onClick}>
            <X />
        </Button>
    );
}
