import * as React from "react";
import { Plus, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { Address, BankAccount, Contact, PartyDto as Party, PartyKind, PartyRole, PersonDto as Person } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { EMPTY, formatDate } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useOrgUnits } from "@/features/admin/api";
import { useEntries } from "@/features/reference/api";
import { addressKindLabels, contactKindLabels, kindLabels, roleLabel, usePartyMutations, type SaveParty } from "./api";

export function useNames(code: string) {
    const entries = useEntries(code);
    return {
        entries: entries.data ?? [],
        name: (value: string | null | undefined) => (value ? (entries.data?.find((e) => e.code === value)?.name ?? value) : EMPTY),
    };
}

export function Section({ title, children, action }: { title: string; children: React.ReactNode; action?: React.ReactNode }) {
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

export function Facts({ items }: { items: [string, React.ReactNode][] }) {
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

/** PER-1: the requisites tab (and the whole card before the redesign). */
export function PartyDetails({ party }: { party: Party }) {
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

const emptyPerson: Person = { lastName: "", firstName: "", middleName: null, birthDate: "", documentType: "passport", documentNumber: "" };

/** What the create page already settled before the form opens: the kind and the checked UNP or document (PER-5). */
export interface PartySeed {
    kind: PartyKind;
    unp: string | null;
    documentType: string | null;
    documentNumber: string | null;
}

function toForm(party: Party | null, seed: PartySeed): SaveParty {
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
    const kind = seed.kind;
    return {
        kind,
        person:
            kind === "Organization"
                ? null
                : { ...emptyPerson, documentType: seed.documentType ?? emptyPerson.documentType, documentNumber: seed.documentNumber ?? "" },
        organization: kind === "Organization" ? { name: "", legalForm: "ooo", headName: null } : null,
        unp: seed.unp,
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

/**
 * Create or edit a party. Roles are only added here: the employee role comes from «Сотрудники». A new party comes
 * with a <paramref>seed</paramref>: its kind and identifier were checked for duplicates already, so they are fixed here.
 */
export function PartyForm({
    initial,
    seed,
    onCancel,
    onSaved,
}: {
    initial: Party | null;
    seed?: PartySeed;
    onCancel: () => void;
    onSaved: (party: Party) => void;
}) {
    const [form, setForm] = React.useState<SaveParty>(() => toForm(initial, seed ?? { kind: "Organization", unp: null, documentType: null, documentNumber: null }));
    const { create, update } = usePartyMutations();
    const mutation = initial ? update : create;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
    const documents = useNames("document-types");
    const legalForms = useNames("legal-forms");
    const countries = useNames("countries");
    const banks = useNames("banks");
    const currencies = useNames("currencies");
    const fixed = !!seed;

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
        if (initial) update.mutate({ id: initial.id, data: body }, done);
        else create.mutate({ data: body }, done);
    };

    const list = <T,>(items: T[], key: "contacts" | "addresses" | "bankAccounts", index: number, patch: Partial<T>) =>
        set({ [key]: items.map((x, i) => (i === index ? { ...x, ...patch } : x)) } as Partial<SaveParty>);

    return (
        <form onSubmit={submit} className="flex grow flex-col">
            {initial && <h1 className="px-6 pt-5 pb-4 text-[22px] font-semibold tracking-tight">{initial.displayName}</h1>}
            <div className={cn("flex flex-col gap-4 pb-6", initial ? "max-w-[960px] px-6" : "")}>
                <ErrorBanner error={mutation.error} />
                <Section title={initial ? "Кто это" : "Реквизиты и роли"}>
                    {initial && (
                        <div className="flex items-center gap-2 text-[13px]">
                            <span className="text-muted-foreground">Тип лица</span>
                            <Badge variant="outline">{kindLabels[kind]}</Badge>
                            <span className="text-xs text-muted-foreground">после создания не меняется</span>
                        </div>
                    )}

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
                                <NativeSelect id="person-doc-type" disabled={fixed} value={form.person.documentType} onChange={(e) => setPerson({ documentType: e.target.value })}>
                                    {documents.entries.map((x) => (
                                        <option key={x.code} value={x.code}>
                                            {x.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Номер документа" htmlFor="person-doc-number">
                                <Input id="person-doc-number" className="font-mono" readOnly={fixed} value={form.person.documentNumber} onChange={(e) => setPerson({ documentNumber: e.target.value })} />
                            </Field>
                        </div>
                    )}

                    {kind !== "Individual" && (
                        <Field label="УНП" htmlFor="party-unp" hint={fixed ? "Проверен: такого лица ещё нет" : "9 цифр или латинских заглавных букв"} error={errors.unp} className="w-60">
                            <Input id="party-unp" className="font-mono" readOnly={fixed} value={form.unp ?? ""} onChange={(e) => set({ unp: e.target.value.toUpperCase() })} />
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
