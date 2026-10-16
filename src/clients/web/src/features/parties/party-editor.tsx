import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Plus, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { egrFind, usePartyCheckDuplicate, usePartyHistory } from "@/api/generated/parties/parties";
import type { Address, BankAccount, Contact, EgrRecord, PartyDto as Party, PartyKind, PartyRole, PersonDto as Person } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FormSection, FormTabsLayout, Segmented, SideNote } from "@/components/common/form-tabs";
import { PageBody, PageHeader } from "@/components/common/page-header";
import type { Crumb } from "@/components/common/page";
import { formatDate, formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { contactKindLabels, partnerKindLabels, roleLabel, useParty, usePartyMutations, type SaveParty } from "./api";
import { useNames } from "./party-form";
import { describeChange } from "./party-history";
import { partyCrumb } from "./party-page";
import { ClientSection, PartnerSection, ServiceSection, useMyEmployeeId } from "./role-fields";

type SectionKey = "main" | "document" | "head" | "addresses" | "contacts" | "accounts" | "service" | "client" | "partner";

const kindItems: { key: PartyKind; label: string }[] = [
    { key: "Individual", label: "Физлицо" },
    { key: "Entrepreneur", label: "ИП" },
    { key: "Organization", label: "Организация" },
];

const unpPattern = /^[0-9A-Z]{9}$/;
const emptyPerson: Person = { lastName: "", firstName: "", middleName: null, birthDate: "", documentType: "passport", documentNumber: "" };

/** What role a party created on the way gets: «Новый клиент» and «Новый партнёр» send the user here when nobody is found. */
export type NewPartyRole = "Client" | "Supplier" | "Agent";

const roleOf: Record<NewPartyRole, PartyRole> = {
    Client: { kind: "Client", partnerKind: null },
    Supplier: { kind: "Partner", partnerKind: "Supplier" },
    Agent: { kind: "Partner", partnerKind: "Agent" },
};

function blank(kind: PartyKind, role: NewPartyRole | undefined): SaveParty {
    return {
        kind,
        person: kind === "Organization" ? null : { ...emptyPerson },
        organization: kind === "Organization" ? { name: "", legalForm: "ooo", headName: null } : null,
        unp: null,
        roles: role ? [roleOf[role]] : [],
        contacts: [],
        addresses: [],
        bankAccounts: [],
        managerId: null,
        client: role === "Client" ? { source: "Direct" } : null,
        partner: role && role !== "Client" ? {} : null,
        effectiveFrom: null,
        changeReason: null,
    };
}

export function fromParty(party: Party): SaveParty {
    return {
        kind: party.kind,
        person: party.person,
        organization: party.organization,
        unp: party.unp,
        roles: party.roles.filter((r) => r.kind !== "Employee"),
        contacts: party.contacts,
        addresses: party.addresses,
        bankAccounts: party.bankAccounts,
        managerId: party.managerId,
        client: party.client ?? (party.roles.some((r) => r.kind === "Client") ? {} : null),
        partner: party.partner ?? (party.roles.some((r) => r.kind === "Partner") ? {} : null),
        effectiveFrom: null,
        changeReason: null,
    };
}

/** The roles the form shows sections for: a profile the server keeps only while the party holds its role. */
const hasRole = (form: SaveParty, kind: PartyRole["kind"]) => form.roles.some((r) => r.kind === kind);

/** Design P6, P7: a new party's form survives a closed tab; the draft is per kind and per way in. */
const draftKey = (kind: PartyKind, role: NewPartyRole | undefined) => `leasecore:party-draft:${kind}:${role ?? "none"}`;

function loadDraft(kind: PartyKind, role: NewPartyRole | undefined): SaveParty | null {
    try {
        const raw = localStorage.getItem(draftKey(kind, role));
        return raw ? (JSON.parse(raw) as SaveParty) : null;
    } catch {
        return null;
    }
}

function saveDraft(kind: PartyKind, role: NewPartyRole | undefined, form: SaveParty | null) {
    try {
        if (form) localStorage.setItem(draftKey(kind, role), JSON.stringify(form));
        else localStorage.removeItem(draftKey(kind, role));
    } catch {
        // A blocked storage only loses the draft.
    }
}

const filled = (v: string | null | undefined) => !!v && v.trim().length > 0;

/** Which sections are filled enough for a check mark; the required ones also gate saving. */
function completeness(form: SaveParty) {
    const p = form.person;
    const o = form.organization;
    const unpOk = form.kind === "Individual" || unpPattern.test((form.unp ?? "").trim().toUpperCase());
    const main =
        unpOk && (form.kind === "Organization" ? filled(o?.name) && filled(o?.legalForm) : filled(p?.lastName) && filled(p?.firstName) && filled(p?.birthDate));
    return {
        main,
        document: filled(p?.documentType) && filled(p?.documentNumber),
        head: filled(o?.headName),
        addresses: form.addresses.some((a) => filled(a.city) && filled(a.line)),
        contacts: form.contacts.some((c) => filled(c.value)),
        accounts: form.bankAccounts.some((b) => filled(b.iban)),
        service: form.managerId != null,
        client: !!form.client && (filled(form.client.segment) || !!form.client.source),
        partner: !!form.partner && filled(form.partner.agreementNumber) && form.partner.commissionPercent != null,
    } satisfies Record<SectionKey, boolean>;
}

/** The server's field errors by section: «person», «unp», «contacts[0]»… */
function sectionOf(field: string): SectionKey {
    const f = field.toLowerCase();
    if (f.startsWith("contacts")) return "contacts";
    if (f.startsWith("addresses")) return "addresses";
    if (f.startsWith("bankaccounts")) return "accounts";
    if (f.startsWith("managerid")) return "service";
    if (f.startsWith("client")) return "client";
    if (f.startsWith("partner")) return "partner";
    if (f.includes("document")) return "document";
    if (f.includes("head")) return "head";
    return "main";
}

/**
 * PER-1, PER-5 (design canvas P6, P7): a new party on its own page. The kind is switched in the first section, the
 * UNP or the document is checked for a duplicate as soon as it is complete, and the party is created without roles
 * unless the user came from «Новый клиент» or «Новый партнёр».
 */
export function NewPartyPage() {
    const search = useSearch({ from: "/parties/new" }) as { kind?: string; role?: NewPartyRole };
    const navigate = useNavigate();
    const kind: PartyKind = search.kind === "Individual" || search.kind === "Entrepreneur" ? search.kind : "Organization";
    const role = search.role;
    const restored = React.useMemo(() => loadDraft(kind, role), [kind, role]);
    const crumbs: Crumb[] =
        role === "Client"
            ? [{ label: "Клиенты", to: "/clients" }, { label: "Новый клиент", to: "/clients/new" }, { label: "Новое лицо" }]
            : role
              ? [{ label: "Партнёры", to: "/partners" }, { label: "Новый партнёр", to: "/partners/new" }, { label: "Новое лицо" }]
              : [{ label: "Все лица", to: "/parties" }, { label: "Новое лицо" }];
    return (
        <PageBody>
            <PageHeader crumbs={crumbs} title={role === "Client" ? "Новый клиент" : role ? "Новый партнёр" : "Новое лицо"} />
            <PartyEditor
                key={kind}
                initial={null}
                start={restored ?? blank(kind, role)}
                draft={{ save: (f) => saveDraft(kind, role, f), restored: restored !== null }}
                role={role}
                onKind={(k) => void navigate({ to: "/parties/new", search: { kind: k, role } as never, replace: true })}
                onCancel={() => {
                    saveDraft(kind, role, null);
                    void navigate({ to: role === "Client" ? "/clients" : role ? "/partners" : "/parties" });
                }}
                onSaved={(p) => {
                    saveDraft(kind, role, null);
                    void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } });
                }}
            />
        </PageBody>
    );
}

/** PER-1 (design canvas P10): editing a party on its own page, with what changed and the recent history on the right. */
export function EditPartyPage({ partyId }: { partyId: number }) {
    const navigate = useNavigate();
    const party = useParty(partyId);
    const back = () => void navigate({ to: "/parties/$partyId", params: { partyId: String(partyId) } });
    if (party.error) {
        return (
            <PageBody>
                <PageHeader crumbs={[{ label: "Все лица", to: "/parties" }]} title="Изменить лицо" />
                <ErrorBanner error={party.error} />
            </PageBody>
        );
    }
    const data = party.data;
    return (
        <PageBody>
            <PageHeader
                crumbs={[partyCrumb(data), { label: data?.displayName ?? "…", to: `/parties/${partyId}` }, { label: "Изменить" }]}
                title={data ? `Изменить: ${data.displayName}` : "Изменить"}
            />
            {!data ? (
                <Skeleton className="h-80" />
            ) : !data.actions.includes("Edit") ? (
                <SideNote tone="warn">Изменять это лицо вам нельзя: нужны роль менеджера по сделкам и доступ к персональным данным.</SideNote>
            ) : (
                <PartyEditor initial={data} start={fromParty(data)} onCancel={back} onSaved={back} />
            )}
        </PageBody>
    );
}

function PartyEditor({
    initial,
    start,
    role,
    draft,
    onKind,
    onCancel,
    onSaved,
}: {
    initial: Party | null;
    start: SaveParty;
    role?: NewPartyRole;
    /** A new party only: where the form is kept while it is filled. */
    draft?: { save: (form: SaveParty | null) => void; restored: boolean };
    onKind?: (kind: PartyKind) => void;
    onCancel: () => void;
    onSaved: (party: Party) => void;
}) {
    const [form, setForm] = React.useState<SaveParty>(start);
    const [current, setCurrent] = React.useState<SectionKey>("main");
    const { create, update } = usePartyMutations();
    const mutation = initial ? update : create;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
    const invalid = new Set(Object.keys(errors).map(sectionOf));
    const kind = form.kind;
    const done = completeness(form);
    const duplicate = useDuplicate(initial ? null : form);

    const set = (patch: Partial<SaveParty>) => setForm((f) => ({ ...f, ...patch }));
    const setPerson = (patch: Partial<Person>) => setForm((f) => ({ ...f, person: { ...(f.person ?? emptyPerson), ...patch } }));

    const isClient = hasRole(form, "Client");
    const isPartner = hasRole(form, "Partner");
    const myId = useMyEmployeeId();
    const [requestCompliance, setRequestCompliance] = React.useState(false);
    const [egr, setEgr] = React.useState<EgrRecord | null>(null);

    // A new party is served by whoever creates it unless they pick another.
    React.useEffect(() => {
        if (!initial && myId !== null) setForm((f) => (f.managerId == null ? { ...f, managerId: myId } : f));
    }, [initial, myId]);

    const save = draft?.save;
    React.useEffect(() => {
        if (!save) return;
        const timer = setTimeout(() => save(form), 500);
        return () => clearTimeout(timer);
    }, [form, save]);

    const sections: { key: SectionKey; label: string }[] = [
        { key: "main", label: kind === "Organization" ? "Наименование" : "Основное" },
        ...(kind !== "Organization" ? [{ key: "document" as const, label: "Документ" }] : []),
        { key: "addresses", label: "Адреса" },
        ...(kind === "Organization" ? [{ key: "head" as const, label: "Руководитель" }] : []),
        { key: "contacts", label: "Контакты" },
        { key: "accounts", label: "Счета" },
        { key: "service", label: "Обслуживание" },
        ...(isClient ? [{ key: "client" as const, label: "Клиент" }] : []),
        ...(isPartner ? [{ key: "partner" as const, label: "Партнёр" }] : []),
    ];
    const changedSections = new Set(initial ? changes(start, form).map(([, section]) => section) : []);
    const required = done.main && (kind === "Organization" || done.document);
    const blocked = !initial && (duplicate.state === "exists" || duplicate.state === "checking");

    const fillFromEgr = (record: EgrRecord) => {
        setEgr(record);
        setForm((f) => {
            const legal = f.addresses.find((a) => a.kind === "Legal");
            const address: Address = {
                kind: "Legal",
                countryCode: "BY",
                city: record.city ?? legal?.city ?? "",
                line: record.addressLine ?? legal?.line ?? "",
                postalCode: record.postalCode ?? legal?.postalCode ?? null,
            };
            return {
                ...f,
                organization: f.organization && {
                    ...f.organization,
                    name: record.fullName,
                    legalForm: legalFormCode(record.legalForm) ?? f.organization.legalForm,
                    shortName: record.shortName,
                    registeredOn: record.registeredOn,
                    registrar: record.registrar,
                    activity: record.activity,
                },
                addresses: record.city || record.addressLine ? [...f.addresses.filter((a) => a.kind !== "Legal"), address] : f.addresses,
            };
        });
    };
    const legalForms = useNames("legal-forms");
    const legalFormCode = (name: string | null) =>
        name ? legalForms.entries.find((e) => e.name.toLowerCase() === name.toLowerCase() || e.code.toLowerCase() === name.toLowerCase())?.code : undefined;

    const submit = () => {
        const body: SaveParty = {
            ...form,
            unp: form.unp?.trim().toUpperCase() || null,
            person: form.person && { ...form.person, middleName: form.person.middleName || null, documentNumber: form.person.documentNumber.trim().toUpperCase() },
            contacts: form.contacts.filter((c) => filled(c.value)),
            changeReason: form.changeReason?.trim() || null,
            requestCompliance: !initial && isClient && requestCompliance,
        };
        const handlers = {
            onSuccess: (party: Party) => {
                toast.success(initial ? "Изменения сохранены" : `Лицо «${party.displayName}» создано`);
                onSaved(party);
            },
            onError: (error: unknown) => {
                const first = error instanceof ApiError ? Object.keys(error.fieldErrors)[0] : undefined;
                if (first) setCurrent(sectionOf(first));
            },
        };
        if (initial) update.mutate({ id: initial.id, data: body }, handlers);
        else create.mutate({ data: body }, handlers);
    };

    return (
        <FormTabsLayout
            sections={sections.map((s) => ({ ...s, done: initial ? changedSections.has(s.key) : done[s.key], invalid: invalid.has(s.key) }))}
            doneLabel={initial ? "изменено" : undefined}
            banner={
                initial && (
                    <div className="flex flex-col gap-2.5 rounded-xl border border-orange-200 bg-orange-50 px-5 py-4">
                        <div className="grid grid-cols-[200px_minmax(0,1fr)] gap-3.5">
                            <Field label="Изменения действуют с" htmlFor="change-from" error={errors.effectiveFrom}>
                                <DateInput id="change-from" className="w-full bg-card" value={form.effectiveFrom ?? null} onValueChange={(v) => set({ effectiveFrom: v })} />
                            </Field>
                            <Field label="Основание" htmlFor="change-reason" error={errors.changeReason}>
                                <Input
                                    id="change-reason"
                                    className="bg-card"
                                    placeholder="Например, письмо клиента от 12.10.2026"
                                    value={form.changeReason ?? ""}
                                    onChange={(e) => set({ changeReason: e.target.value || null })}
                                />
                            </Field>
                        </div>
                        <p className="text-xs text-orange-800">
                            Без даты изменения действуют с сегодня. Старые значения останутся в истории, документы, подписанные до этой даты, печатаются со
                            старыми данными.
                        </p>
                    </div>
                )
            }
            current={current}
            onSelect={(k) => setCurrent(k as SectionKey)}
            actions={
                <>
                    <span className="text-xs text-muted-foreground">
                        {initial ? (
                            <LastChange partyId={initial.id} />
                        ) : required ? (
                            "Можно создавать, остальное можно дополнить позже. Черновик сохраняется сам."
                        ) : (
                            "Заполните основное и документ: без них лицо не создать. Черновик сохраняется сам."
                        )}
                    </span>
                    <span className="flex gap-2">
                        <Button variant="outline" onClick={onCancel}>
                            Отмена
                        </Button>
                        <Button onClick={submit} pending={mutation.isPending} disabled={!required || blocked}>
                            {initial ? "Сохранить изменения" : role === "Client" ? "Создать клиента" : role ? "Создать партнёра" : "Создать лицо"}
                        </Button>
                    </span>
                </>
            }
            aside={
                initial ? (
                    <EditAside initial={start} form={form} partyId={initial.id} onReset={() => setForm(start)} />
                ) : (
                    <>
                        {draft?.restored && (
                            <SideNote tone="box" title="Черновик">
                                Форма восстановлена из черновика. «Отмена» его удаляет.
                            </SideNote>
                        )}
                        {egr && <EgrNote record={egr} />}
                        <DuplicateNote state={duplicate} kind={kind} />
                        <SideNote title="Что дальше">
                            {role === "Client"
                                ? "Лицо сразу станет клиентом. Договор с ним можно подписать после комплаенс-проверки."
                                : role
                                  ? `Лицо сразу станет партнёром: ${partnerKindLabels[roleOf[role].partnerKind!].toLowerCase()}.`
                                  : "Лицо создаётся без ролей. Клиентом или партнёром его делают на страницах «Клиенты» и «Партнёры», работником в «Структуре»."}
                        </SideNote>
                    </>
                )
            }
        >
            <ErrorBanner error={mutation.error} />
            {current === "main" && (
                <FormSection
                    title={kind === "Organization" ? "Наименование и УНП" : "Основное"}
                    action={!initial && <Segmented label="Тип лица" items={kindItems} value={kind} onChange={(k) => onKind?.(k)} />}
                >
                    {kind === "Organization" && form.organization ? (
                        <div className="grid grid-cols-3 gap-3.5">
                            <UnpField form={form} fixed={!!initial} onChange={(unp) => set({ unp })} error={errors.unp} />
                            <div className="col-span-2 flex flex-col gap-2">
                                <span aria-hidden className="invisible text-sm leading-none">ЕГР</span>
                                {!initial && (
                                    <div className="flex items-center gap-3">
                                        <EgrButton unp={form.unp} onFound={fillFromEgr} />
                                        <span className="text-xs text-muted-foreground">Заполнит наименование, адрес и руководителя</span>
                                    </div>
                                )}
                            </div>
                            <Field label="Форма" htmlFor="org-form" className="col-span-2">
                                <LegalFormSelect value={form.organization.legalForm} onChange={(legalForm) => set({ organization: { ...form.organization!, legalForm } })} />
                            </Field>
                            <span />
                            <Field label="Полное наименование" htmlFor="org-name" error={errors.organization} className="col-span-3" hint="Как в выписке из ЕГР">
                                <Input id="org-name" value={form.organization.name} onChange={(e) => set({ organization: { ...form.organization!, name: e.target.value } })} />
                            </Field>
                            <Field label="Краткое наименование" htmlFor="org-short" className="col-span-2" hint="Так лицо называется в списках; пусто — по полному">
                                <Input id="org-short" value={form.organization.shortName ?? ""} onChange={(e) => set({ organization: { ...form.organization!, shortName: e.target.value || null } })} />
                            </Field>
                            <Field label="Дата регистрации" htmlFor="org-registered">
                                <DateInput
                                    id="org-registered"
                                    className="w-full"
                                    value={form.organization.registeredOn ?? null}
                                    onValueChange={(v) => set({ organization: { ...form.organization!, registeredOn: v } })}
                                />
                            </Field>
                            <Field label="Регистрирующий орган" htmlFor="org-registrar" className="col-span-2">
                                <Input id="org-registrar" value={form.organization.registrar ?? ""} onChange={(e) => set({ organization: { ...form.organization!, registrar: e.target.value || null } })} />
                            </Field>
                            <Field label="Основной вид деятельности" htmlFor="org-activity" className="col-span-3">
                                <Input id="org-activity" value={form.organization.activity ?? ""} onChange={(e) => set({ organization: { ...form.organization!, activity: e.target.value || null } })} />
                            </Field>
                        </div>
                    ) : (
                        form.person && (
                            <div className="grid grid-cols-3 gap-3.5">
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
                                    <DateInput id="person-birth" className="w-full" value={form.person.birthDate || null} onValueChange={(v) => setPerson({ birthDate: v ?? "" })} />
                                </Field>
                                {kind === "Entrepreneur" && <UnpField form={form} fixed={!!initial} onChange={(unp) => set({ unp })} error={errors.unp} />}
                            </div>
                        )
                    )}
                </FormSection>
            )}

            {current === "document" && form.person && (
                <FormSection title="Документ" hint="По документу ищем дубли: одно физлицо в базе один раз.">
                    <div className="grid grid-cols-3 gap-3.5">
                        <Field label="Вид" htmlFor="person-doc-type">
                            <DocumentTypeSelect value={form.person.documentType} onChange={(documentType) => setPerson({ documentType })} />
                        </Field>
                        <Field label="Серия и номер" htmlFor="person-doc-number" error={errors["person.documentNumber"]}>
                            <Input
                                id="person-doc-number"
                                className="font-mono"
                                value={form.person.documentNumber}
                                onChange={(e) => setPerson({ documentNumber: e.target.value.toUpperCase() })}
                            />
                        </Field>
                    </div>
                </FormSection>
            )}

            {current === "head" && form.organization && (
                <FormSection title="Руководитель" hint="Подписывает договоры от имени организации. Другие подписанты с доверенностью заводятся на вкладке «Сотрудники организации».">
                    <div className="grid grid-cols-3 gap-3.5">
                        <Field label="ФИО" htmlFor="org-head" className="col-span-2">
                            <Input id="org-head" value={form.organization.headName ?? ""} onChange={(e) => set({ organization: { ...form.organization!, headName: e.target.value || null } })} />
                        </Field>
                        <span />
                        <Field label="Должность" htmlFor="org-head-position">
                            <Input
                                id="org-head-position"
                                placeholder="Директор"
                                value={form.organization.headPosition ?? ""}
                                onChange={(e) => set({ organization: { ...form.organization!, headPosition: e.target.value || null } })}
                            />
                        </Field>
                        <Field label="Действует на основании" htmlFor="org-head-basis">
                            <NativeSelect
                                id="org-head-basis"
                                value={form.organization.headBasis ?? "charter"}
                                onChange={(e) => set({ organization: { ...form.organization!, headBasis: e.target.value } })}
                            >
                                <option value="charter">Устава</option>
                                <option value="poa">Доверенности</option>
                            </NativeSelect>
                        </Field>
                    </div>
                </FormSection>
            )}

            {current === "addresses" && <AddressesSection form={form} onChange={(addresses) => set({ addresses })} />}
            {current === "contacts" && <ContactsSection form={form} errors={errors} onChange={(contacts) => set({ contacts })} />}
            {current === "accounts" && <AccountsSection form={form} errors={errors} onChange={(bankAccounts) => set({ bankAccounts })} />}
            {current === "service" && <ServiceSection unitId={initial?.ownerUnitId} managerId={form.managerId ?? null} onChange={(managerId) => set({ managerId })} />}
            {current === "client" && form.client && (
                <ClientSection
                    value={form.client}
                    onChange={(client) => set({ client })}
                    organizationId={initial && kind !== "Individual" ? initial.id : undefined}
                    requestCompliance={initial ? undefined : requestCompliance}
                    onRequestCompliance={initial ? undefined : setRequestCompliance}
                />
            )}
            {current === "partner" && form.partner && (
                <PartnerSection value={form.partner} onChange={(partner) => set({ partner })} accounts={form.bankAccounts} partyId={initial?.id} />
            )}
        </FormTabsLayout>
    );
}

/** Design P7 «Заполнить из ЕГР»: the register's card fills the name, the registration and the legal address. */
function EgrButton({ unp, onFound }: { unp: string | null | undefined; onFound: (record: EgrRecord) => void }) {
    const [pending, setPending] = React.useState(false);
    const value = (unp ?? "").trim().toUpperCase();
    const run = async () => {
        setPending(true);
        try {
            const record = await egrFind(value);
            onFound(record);
            toast.success("Данные из ЕГР подставлены");
        } catch (error) {
            toast.error(error instanceof ApiError && error.status === 404 ? "В ЕГР такого УНП нет" : error instanceof Error ? error.message : "ЕГР недоступен");
        } finally {
            setPending(false);
        }
    };
    return (
        <Button variant="outline" className="w-full" disabled={!unpPattern.test(value)} pending={pending} onClick={() => void run()}>
            Заполнить из ЕГР
        </Button>
    );
}

function EgrNote({ record }: { record: EgrRecord }) {
    return (
        <SideNote tone="box" role="status" title="Данные ЕГР">
            <dl className="flex flex-col gap-1">
                {record.status && (
                    <EgrRow label="Статус">
                        <span className="text-green-700">{record.status}</span>
                    </EgrRow>
                )}
                {record.registeredOn && <EgrRow label="Зарегистрирована">{formatDate(record.registeredOn)}</EgrRow>}
                {record.registrar && <EgrRow label="Орган">{record.registrar}</EgrRow>}
            </dl>
            <span className="mt-1.5 block text-xs text-muted-foreground">Проверьте подставленное: поля можно поправить.</span>
        </SideNote>
    );
}

function EgrRow({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="flex justify-between gap-3">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="text-right font-medium">{children}</dd>
        </div>
    );
}

function UnpField({ form, fixed, onChange, error }: { form: SaveParty; fixed: boolean; onChange: (unp: string) => void; error?: string[] }) {
    const value = form.unp ?? "";
    const wrong = value.length > 0 && !unpPattern.test(value);
    return (
        <Field
            label="УНП"
            htmlFor="party-unp"
            error={error ?? (wrong && value.length >= 9 ? "9 цифр или латинских заглавных букв" : null)}
            hint={fixed ? "Не меняется" : "9 цифр или латинских заглавных букв"}
        >
            <Input id="party-unp" className="font-mono" readOnly={fixed} maxLength={9} value={value} onChange={(e) => onChange(e.target.value.toUpperCase())} />
        </Field>
    );
}

function LegalFormSelect({ value, onChange }: { value: string; onChange: (v: string) => void }) {
    const forms = useNames("legal-forms");
    return (
        <NativeSelect id="org-form" value={value} onChange={(e) => onChange(e.target.value)}>
            {forms.entries.map((x) => (
                <option key={x.code} value={x.code}>
                    {x.name}
                </option>
            ))}
        </NativeSelect>
    );
}

function DocumentTypeSelect({ value, onChange }: { value: string; onChange: (v: string) => void }) {
    const documents = useNames("document-types");
    return (
        <NativeSelect id="person-doc-type" value={value} onChange={(e) => onChange(e.target.value)}>
            {documents.entries.map((x) => (
                <option key={x.code} value={x.code}>
                    {x.name}
                </option>
            ))}
        </NativeSelect>
    );
}

const addressTitles: Record<Address["kind"], string> = { Legal: "Юридический адрес", Actual: "Фактический адрес", Residence: "Адрес регистрации" };

/**
 * The main address of the kind (legal for an organization or ИП, registration for a person) and, unless it is the same,
 * the actual one. Other addresses the party already had stay as they are.
 */
function AddressesSection({ form, onChange }: { form: SaveParty; onChange: (addresses: Address[]) => void }) {
    const mainKind: Address["kind"] = form.kind === "Individual" ? "Residence" : "Legal";
    const main = form.addresses.find((a) => a.kind === mainKind);
    const actual = form.addresses.find((a) => a.kind === "Actual");
    const [separate, setSeparate] = React.useState(!!actual);
    const empty = (kind: Address["kind"]): Address => ({ kind, countryCode: "BY", city: "", line: "", postalCode: null });
    const put = (kind: Address["kind"], patch: Partial<Address>) => {
        const existing = form.addresses.find((a) => a.kind === kind);
        onChange(existing ? form.addresses.map((a) => (a === existing ? { ...a, ...patch } : a)) : [...form.addresses, { ...empty(kind), ...patch }]);
    };
    return (
        <FormSection title="Адреса">
            <AddressFields id="address-main" title={addressTitles[mainKind]} address={main ?? empty(mainKind)} onChange={(patch) => put(mainKind, patch)} />
            <label className="flex items-center gap-2.5 text-[13px]">
                <Checkbox
                    checked={!separate}
                    onCheckedChange={(v) => {
                        setSeparate(v !== true);
                        if (v === true) onChange(form.addresses.filter((a) => a.kind !== "Actual"));
                    }}
                />
                {form.kind === "Individual" ? "Проживает по адресу регистрации" : "Фактический адрес совпадает с юридическим"}
            </label>
            {separate && <AddressFields id="address-actual" title={addressTitles.Actual} address={actual ?? empty("Actual")} onChange={(patch) => put("Actual", patch)} />}
        </FormSection>
    );
}

function AddressFields({ id, title, address, onChange }: { id: string; title: string; address: Address; onChange: (patch: Partial<Address>) => void }) {
    const countries = useNames("countries");
    return (
        <fieldset className="grid grid-cols-[110px_160px_180px_minmax(0,1fr)] gap-3.5">
            <legend className="mb-2 text-xs font-medium text-zinc-600">{title}</legend>
            <Field label="Индекс" htmlFor={`${id}-postal`}>
                <Input id={`${id}-postal`} value={address.postalCode ?? ""} onChange={(e) => onChange({ postalCode: e.target.value || null })} />
            </Field>
            <Field label="Страна" htmlFor={`${id}-country`}>
                <NativeSelect id={`${id}-country`} value={address.countryCode} onChange={(e) => onChange({ countryCode: e.target.value })}>
                    {countries.entries.map((x) => (
                        <option key={x.code} value={x.code}>
                            {x.name}
                        </option>
                    ))}
                </NativeSelect>
            </Field>
            <Field label="Город" htmlFor={`${id}-city`}>
                <Input id={`${id}-city`} value={address.city} onChange={(e) => onChange({ city: e.target.value })} />
            </Field>
            <Field label="Улица, дом, помещение" htmlFor={`${id}-line`}>
                <Input id={`${id}-line`} value={address.line} onChange={(e) => onChange({ line: e.target.value })} />
            </Field>
        </fieldset>
    );
}

/** The phone and the e-mail first, more contacts under them. */
function ContactsSection({ form, errors, onChange }: { form: SaveParty; errors: Record<string, string[]>; onChange: (contacts: Contact[]) => void }) {
    const phone = form.contacts.findIndex((c) => c.kind === "Phone");
    const email = form.contacts.findIndex((c) => c.kind === "Email");
    const website = form.contacts.findIndex((c) => c.kind === "Website");
    const put = (index: number, kind: Contact["kind"], value: string) =>
        onChange(index >= 0 ? form.contacts.map((c, i) => (i === index ? { ...c, value } : c)) : [...form.contacts, { kind, value, note: null }]);
    const others = form.contacts.map((c, i) => ({ c, i })).filter(({ i }) => i !== phone && i !== email && i !== website);
    const error = (i: number) => errors[`contacts[${i}]`];
    return (
        <FormSection
            title="Контакты"
            action={
                <Button variant="outline" size="xs" onClick={() => onChange([...form.contacts, { kind: "Phone", value: "", note: null }])}>
                    <Plus />
                    Ещё контакт
                </Button>
            }
        >
            <div className="grid grid-cols-3 gap-3.5">
                <Field label="Телефон" htmlFor="contact-phone" error={phone >= 0 ? error(phone) : null}>
                    <Input id="contact-phone" type="tel" placeholder="+375 29 000-00-00" value={phone >= 0 ? form.contacts[phone].value : ""} onChange={(e) => put(phone, "Phone", e.target.value)} />
                </Field>
                <Field label="Почта" htmlFor="contact-email" error={email >= 0 ? error(email) : null} hint="На неё уходят письма Информирования">
                    <Input id="contact-email" type="email" value={email >= 0 ? form.contacts[email].value : ""} onChange={(e) => put(email, "Email", e.target.value)} />
                </Field>
                {form.kind !== "Individual" && (
                    <Field label="Сайт" htmlFor="contact-website" error={website >= 0 ? error(website) : null}>
                        <Input id="contact-website" placeholder="example.by" value={website >= 0 ? form.contacts[website].value : ""} onChange={(e) => put(website, "Website", e.target.value)} />
                    </Field>
                )}
            </div>
            {others.map(({ c, i }) => (
                <div key={i} className="grid grid-cols-[150px_minmax(0,1fr)_220px_32px] items-start gap-2">
                    <NativeSelect aria-label={`Контакт ${i + 1}: вид`} value={c.kind} onChange={(e) => onChange(form.contacts.map((x, j) => (j === i ? { ...x, kind: e.target.value as Contact["kind"] } : x)))}>
                        {Object.entries(contactKindLabels).map(([k, label]) => (
                            <option key={k} value={k}>
                                {label}
                            </option>
                        ))}
                    </NativeSelect>
                    <div className="flex flex-col gap-1">
                        <Input aria-label={`Контакт ${i + 1}: значение`} value={c.value} onChange={(e) => onChange(form.contacts.map((x, j) => (j === i ? { ...x, value: e.target.value } : x)))} />
                        {error(i) && <span className="text-xs text-destructive">{error(i).join(" ")}</span>}
                    </div>
                    <Input
                        aria-label={`Контакт ${i + 1}: примечание`}
                        placeholder="Примечание"
                        value={c.note ?? ""}
                        onChange={(e) => onChange(form.contacts.map((x, j) => (j === i ? { ...x, note: e.target.value || null } : x)))}
                    />
                    <RemoveButton label={`Убрать контакт ${i + 1}`} onClick={() => onChange(form.contacts.filter((_, j) => j !== i))} />
                </div>
            ))}
        </FormSection>
    );
}

function AccountsSection({ form, errors, onChange }: { form: SaveParty; errors: Record<string, string[]>; onChange: (accounts: BankAccount[]) => void }) {
    const banks = useNames("banks");
    const currencies = useNames("currencies");
    const put = (i: number, patch: Partial<BankAccount>) => onChange(form.bankAccounts.map((b, j) => (j === i ? { ...b, ...patch } : b)));
    return (
        <FormSection
            title="Счета"
            action={
                <Button variant="outline" size="xs" onClick={() => onChange([...form.bankAccounts, { iban: "", currencyCode: "BYN", bankBic: banks.entries[0]?.code ?? "" }])}>
                    <Plus />
                    Счёт
                </Button>
            }
        >
            {form.bankAccounts.length === 0 && <p className="text-[13px] text-muted-foreground">Счетов нет. Для выплат и возвратов нужен хотя бы один.</p>}
            {form.bankAccounts.length > 0 && (
                <div className="grid grid-cols-[minmax(0,1fr)_100px_240px_80px_32px] gap-2 text-xs font-medium text-zinc-600">
                    <span>IBAN</span>
                    <span>Валюта</span>
                    <span>Банк</span>
                    <span>Основной</span>
                </div>
            )}
            {form.bankAccounts.map((b, i) => (
                <div key={i} className="grid grid-cols-[minmax(0,1fr)_100px_240px_80px_32px] items-start gap-2">
                    <div className="flex flex-col gap-1">
                        <Input
                            aria-label={`Счёт ${i + 1}: IBAN`}
                            className="font-mono"
                            placeholder="BY00 XXXX 0000 0000 0000 0000 0000"
                            value={b.iban}
                            onChange={(e) => put(i, { iban: e.target.value.toUpperCase() })}
                        />
                        {errors[`bankAccounts[${i}]`] && <span className="text-xs text-destructive">{errors[`bankAccounts[${i}]`].join(" ")}</span>}
                    </div>
                    <NativeSelect aria-label={`Счёт ${i + 1}: валюта`} value={b.currencyCode} onChange={(e) => put(i, { currencyCode: e.target.value })}>
                        {currencies.entries.map((x) => (
                            <option key={x.code} value={x.code}>
                                {x.code}
                            </option>
                        ))}
                    </NativeSelect>
                    <NativeSelect aria-label={`Счёт ${i + 1}: банк`} value={b.bankBic} onChange={(e) => put(i, { bankBic: e.target.value })}>
                        {banks.entries.map((x) => (
                            <option key={x.code} value={x.code}>
                                {x.name}
                            </option>
                        ))}
                    </NativeSelect>
                    <label className="flex h-9 items-center gap-2 text-[13px]" title="Основной счёт в своей валюте: на него идут выплаты и возвраты">
                        <input
                            type="radio"
                            name={`primary-${b.currencyCode}`}
                            aria-label={`Счёт ${i + 1}: основной`}
                            className="size-4 accent-orange-600"
                            checked={b.primary ?? false}
                            onChange={() => onChange(form.bankAccounts.map((x, j) => (x.currencyCode === b.currencyCode ? { ...x, primary: j === i } : x)))}
                        />
                    </label>
                    <RemoveButton label={`Убрать счёт ${i + 1}`} onClick={() => onChange(form.bankAccounts.filter((_, j) => j !== i))} />
                </div>
            ))}
        </FormSection>
    );
}

function RemoveButton({ label, onClick }: { label: string; onClick: () => void }) {
    return (
        <Button variant="ghost" size="icon" aria-label={label} onClick={onClick}>
            <X />
        </Button>
    );
}

type Duplicate =
    | { state: "idle" }
    | { state: "checking" }
    | { state: "free" }
    | { state: "exists"; partyId: number | null; displayName: string | null; servingUnitName: string | null; roles: PartyRole[] | null };

/** PER-5: the UNP (organization, ИП) or the document (person) is checked as soon as it is complete. */
function useDuplicate(form: SaveParty | null): Duplicate {
    const check = usePartyCheckDuplicate();
    const unp = form && form.kind !== "Individual" ? (form.unp ?? "").trim().toUpperCase() : null;
    const documentType = form?.kind === "Individual" ? form.person?.documentType : null;
    const documentNumber = form?.kind === "Individual" ? (form.person?.documentNumber ?? "").trim().toUpperCase() : null;
    const key = unp !== null ? (unpPattern.test(unp) ? `unp:${unp}` : null) : documentNumber && documentNumber.length >= 5 ? `doc:${documentType}:${documentNumber}` : null;
    const [checked, setChecked] = React.useState<{ key: string; result: Duplicate } | null>(null);
    const { mutate } = check;

    React.useEffect(() => {
        if (!key) return;
        const timer = setTimeout(
            () =>
                mutate(
                    { data: unp !== null ? { unp, documentType: null, documentNumber: null } : { unp: null, documentType: documentType ?? null, documentNumber } },
                    {
                        onSuccess: (r) =>
                            setChecked({
                                key,
                                result: r.exists
                                    ? { state: "exists", partyId: r.partyId ?? null, displayName: r.displayName ?? null, servingUnitName: r.servingUnitName ?? null, roles: r.roles ?? null }
                                    : { state: "free" },
                            }),
                    },
                ),
            350,
        );
        return () => clearTimeout(timer);
        // The key carries everything the check depends on.
    }, [key]);

    if (!form || !key) return { state: "idle" };
    return checked?.key === key ? checked.result : { state: "checking" };
}

function DuplicateNote({ state, kind }: { state: Duplicate; kind: PartyKind }) {
    const by = kind === "Individual" ? "документу" : "УНП";
    if (state.state === "idle")
        return (
            <SideNote tone="box" title="Проверка на дубли">
                Как только {kind === "Individual" ? "документ" : "УНП"} будет заполнен, проверим, нет ли такого лица в базе.
            </SideNote>
        );
    if (state.state === "checking")
        return (
            <SideNote tone="box" title="Проверка на дубли">
                Проверяем по {by}…
            </SideNote>
        );
    if (state.state === "free")
        return (
            <SideNote tone="ok" role="status">
                В базе такого лица нет, дубля не будет.
            </SideNote>
        );
    return (
        <SideNote tone="warn" role="alert" title="Это лицо уже есть">
            {state.partyId ? (
                <>
                    <b className="font-semibold">{state.displayName}</b>
                    {state.servingUnitName && <>, обслуживает {state.servingUnitName}</>}
                    {state.roles && state.roles.length > 0 && <>, роли: {state.roles.map((r) => roleLabel(r).toLowerCase()).join(", ")}</>}. Второе лицо с тем же{" "}
                    {kind === "Individual" ? "документом" : "УНП"} создать нельзя.
                    <div className="mt-2.5">
                        <Button asChild size="xs" variant="outline" className="border-orange-300 bg-card">
                            <Link to="/parties/$partyId" params={{ partyId: String(state.partyId) }}>
                                Открыть карточку
                            </Link>
                        </Button>
                    </div>
                </>
            ) : (
                <>Его обслуживает подразделение «{state.servingUnitName}»: карточка вам не видна, обратитесь туда.</>
            )}
        </SideNote>
    );
}

/** «Последнее изменение 02.10.2026 10:14, Петрова И. А.» under the edit form. */
function LastChange({ partyId }: { partyId: number }) {
    const history = usePartyHistory(partyId);
    const last = history.data?.[0];
    return last ? <>Последнее изменение {formatMoment(last.validFrom)}, {last.changedByName ?? last.changedBy ?? "система"}</> : null;
}

const fieldLabels: [string, SectionKey, (f: SaveParty) => unknown][] = [
    ["Наименование", "main", (f) => f.organization?.name],
    ["Форма", "main", (f) => f.organization?.legalForm],
    ["Руководитель", "head", (f) => f.organization?.headName],
    ["Фамилия", "main", (f) => f.person?.lastName],
    ["Имя", "main", (f) => f.person?.firstName],
    ["Отчество", "main", (f) => f.person?.middleName],
    ["Дата рождения", "main", (f) => f.person?.birthDate],
    ["Документ", "document", (f) => `${f.person?.documentType ?? ""} ${f.person?.documentNumber ?? ""}`],
    ["Адреса", "addresses", (f) => JSON.stringify(f.addresses)],
    ["Контакты", "contacts", (f) => JSON.stringify(f.contacts.filter((c) => filled(c.value)))],
    ["Счета", "accounts", (f) => JSON.stringify(f.bankAccounts)],
    ["Краткое наименование", "main", (f) => f.organization?.shortName],
    ["Регистрация", "main", (f) => `${f.organization?.registeredOn ?? ""} ${f.organization?.registrar ?? ""}`.trim()],
    ["Вид деятельности", "main", (f) => f.organization?.activity],
    ["Должность руководителя", "head", (f) => f.organization?.headPosition],
    ["Основание полномочий", "head", (f) => f.organization?.headBasis],
    ["Ответственный", "service", (f) => f.managerId],
    ["Данные клиента", "client", (f) => JSON.stringify(f.client ?? null)],
    ["Данные партнёра", "partner", (f) => JSON.stringify(f.partner ?? null)],
];

/** The fields of <paramref name="form"/> that differ from <paramref name="initial"/>, with their sections. */
const changes = (initial: SaveParty, form: SaveParty) => fieldLabels.filter(([, , get]) => (get(initial) ?? "") !== (get(form) ?? ""));

/** What the user changed so far, and the last versions of the party. */
function EditAside({ initial, form, partyId, onReset }: { initial: SaveParty; form: SaveParty; partyId: number; onReset: () => void }) {
    const history = usePartyHistory(partyId);
    const changed = changes(initial, form).map(([label]) => label);
    return (
        <>
            <SideNote tone="box" title={changed.length === 0 ? "Изменений пока нет" : `Изменено: ${changed.length}`}>
                {changed.length > 0 ? (
                    <>
                        <ul className="flex flex-col gap-1">
                            {changed.map((c) => (
                                <li key={c}>{c}</li>
                            ))}
                        </ul>
                        <Button variant="outline" size="xs" className="mt-2.5" onClick={onReset}>
                            Сбросить изменения
                        </Button>
                    </>
                ) : (
                    <span className="text-muted-foreground">Старые значения останутся в истории карточки.</span>
                )}
            </SideNote>
            {history.data && history.data.length > 0 && (
                <SideNote tone="box" title="История">
                    <ul className="flex flex-col gap-1.5">
                        {history.data.slice(0, 3).map((v, i, all) => (
                            <li key={v.validFrom} className={cn("flex flex-col", i > 0 && "border-t pt-1.5")}>
                                <span>{describeChange(v, i === all.length - 1 && history.data!.length === all.length)}</span>
                                <span className="text-xs text-muted-foreground">
                                    {formatMoment(v.validFrom)} · {v.changedByName ?? v.changedBy ?? "система"}
                                </span>
                            </li>
                        ))}
                    </ul>
                    <Link to="/parties/$partyId" params={{ partyId: String(partyId) }} search={{ tab: "history" } as never} className="mt-2 inline-block underline-offset-4 hover:underline">
                        Вся история
                    </Link>
                </SideNote>
            )}
        </>
    );
}
