import { Card, Descriptions } from "antd";
import { MaskedValue } from "@/components/common/masked-value";
import * as React from "react";
import type { PartyDto as Party } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { EMPTY, formatDate } from "@/lib/format";
import { useOrgUnits } from "@/features/structure/queries";
import { useEntries } from "@/features/reference/api";
import { addressKindLabels, contactKindLabels, roleLabel } from "./api";
import { commissionBaseLabels, commissionPayoutLabels, segmentLabels, sourceLabels } from "./role-fields";

export function useNames(code: string) {
    const entries = useEntries(code);
    return {
        entries: entries.data ?? [],
        name: (value: string | null | undefined) => (value ? (entries.data?.find((e) => e.code === value)?.name ?? value) : EMPTY),
    };
}

export function Section({ title, children, action }: { title: string; children: React.ReactNode; action?: React.ReactNode }) {
    return (
        <Card variant="outlined" title={<h2 className="text-sm font-semibold">{title}</h2>} extra={action}>
            <div className="flex flex-col gap-4">{children}</div>
        </Card>
    );
}

export function Facts({ items }: { items: [string, React.ReactNode][] }) {
    return <Descriptions className="aegis-descriptions" size="small" column={1} colon={false}
        items={items.map(([label, value], key) => ({ key, label, children: value ?? EMPTY }))} />;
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
                                  [o.shortName ? "Полное наименование" : "Наименование", o.name],
                                  ...(o.shortName ? ([["Краткое наименование", o.shortName]] as [string, React.ReactNode][]) : []),
                                  ["Организационно-правовая форма", legalForms.name(o.legalForm)],
                                  [
                                      "Руководитель",
                                      o.headName &&
                                          [o.headName, o.headPosition, o.headBasis === "poa" ? "по доверенности" : o.headBasis === "charter" ? "по уставу" : null]
                                              .filter(Boolean)
                                              .join(", "),
                                  ],
                                  ...(o.registeredOn || o.registrar
                                      ? ([["Регистрация", [o.registeredOn && formatDate(o.registeredOn), o.registrar].filter(Boolean).join(", ")]] as [string, React.ReactNode][])
                                      : []),
                                  ...(o.activity ? ([["Вид деятельности", o.activity]] as [string, React.ReactNode][]) : []),
                              ] as [string, React.ReactNode][])
                            : []),
                        ...(p
                            ? ([
                                  ["ФИО", [p.lastName, p.firstName, p.middleName].filter(Boolean).join(" ")],
                                  ["Дата рождения", formatDate(p.birthDate)],
                                  ["Документ", p.documentNumber ? <span>{documents.name(p.documentType)} · <MaskedValue value={p.documentNumber} mono /></span> : "—"],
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
                        ["Ответственный", party.names?.manager ?? EMPTY],
                    ]}
                />
            </Section>
            {party.client && (
                <Section title="Клиент">
                    <Facts
                        items={[
                            ["Сегмент", party.client.segment ? (segmentLabels[party.client.segment] ?? party.client.segment) : EMPTY],
                            [
                                "Откуда пришёл",
                                party.client.source
                                    ? [sourceLabels[party.client.source], party.names?.sourcePartner].filter(Boolean).join(": ")
                                    : EMPTY,
                            ],
                            ["Клиент с", party.client.since ? formatDate(party.client.since) : EMPTY],
                            ...(party.kind !== "Individual" ? ([["Контактное лицо", party.names?.contactPerson ?? EMPTY]] as [string, React.ReactNode][]) : []),
                        ]}
                    />
                </Section>
            )}
            {party.partner && (
                <Section title="Партнёр">
                    <Facts
                        items={[
                            [
                                "Соглашение",
                                party.partner.agreementNumber
                                    ? [
                                          `№ ${party.partner.agreementNumber}`,
                                          party.partner.agreementDate && `от ${formatDate(party.partner.agreementDate)}`,
                                          party.partner.agreementValidUntil && `до ${formatDate(party.partner.agreementValidUntil)}`,
                                      ]
                                          .filter(Boolean)
                                          .join(" ")
                                    : EMPTY,
                            ],
                            [
                                "Комиссия",
                                party.partner.commissionPercent != null
                                    ? [
                                          `${String(party.partner.commissionPercent).replace(".", ",")} %`,
                                          party.partner.commissionBase && `от ${commissionBaseLabels[party.partner.commissionBase].toLowerCase()}`,
                                          party.partner.commissionPayout && commissionPayoutLabels[party.partner.commissionPayout],
                                      ]
                                          .filter(Boolean)
                                          .join(", ")
                                    : EMPTY,
                            ],
                            ["Счёт для выплат", party.partner.payoutIban ? <MaskedValue value={party.partner.payoutIban} mono /> : EMPTY],
                        ]}
                    />
                </Section>
            )}
            <Section title="Контакты">
                {party.contacts.length === 0 ? (
                    <p className="text-[13px] text-muted-foreground">Контактов нет</p>
                ) : (
                    <Facts items={party.contacts.map((c, i) => [`${contactKindLabels[c.kind]}${i > 0 ? ` ${i + 1}` : ""}`, <span><MaskedValue value={c.value} mono={c.kind === "Phone"} />{c.note && ` · ${c.note}`}</span>])} />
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
                    <Facts items={party.bankAccounts.map((b) => [`${b.currencyCode}`, <span><MaskedValue value={b.iban} mono /> · {banks.name(b.bankBic)}{b.primary && " · основной"}</span>])} />
                )}
            </Section>
        </>
    );
}
