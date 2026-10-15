import * as React from "react";
import type { PartyDto as Party } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { EMPTY, formatDate } from "@/lib/format";
import { useOrgUnits } from "@/features/admin/api";
import { useEntries } from "@/features/reference/api";
import { addressKindLabels, contactKindLabels, roleLabel } from "./api";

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
