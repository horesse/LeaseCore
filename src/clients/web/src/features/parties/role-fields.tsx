import * as React from "react";
import { upload } from "@/api/client";
import { useEmployeeList } from "@/api/generated/employees/employees";
import { useOrgEmployeeList } from "@/api/generated/parties/parties";
import { useProductList } from "@/api/generated/products/products";
import type { BankAccount, ClientProfile, ClientSource, CommissionBase, CommissionPayout, PartnerProfile, PartyFileDto } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { FormSection } from "@/components/common/form-tabs";
import { parseNumber } from "@/lib/format";
import { useSession } from "@/lib/session";
import { useOrgUnits } from "@/features/structure/queries";
import { useParties } from "./api";

export const segmentLabels: Record<string, string> = {
    small: "Малый бизнес",
    medium: "Средний бизнес",
    large: "Крупный бизнес",
    individual: "Физлица",
};

export const sourceLabels: Record<ClientSource, string> = {
    Direct: "Обратился сам",
    Partner: "Через партнёра",
    Website: "С сайта",
    Recommendation: "По рекомендации",
};

export const commissionBaseLabels: Record<CommissionBase, string> = { AssetCost: "Стоимости имущества", FinancedAmount: "Суммы финансирования" };

export const commissionPayoutLabels: Record<CommissionPayout, string> = {
    AfterSigning: "после подписания договора",
    AfterFirstPayment: "после первого платежа клиента",
    AfterFullPayment: "после полной оплаты аванса",
};

/** The working employees the caller sees, by name, to pick a responsible one. */
export function useManagers() {
    const employees = useEmployeeList({ query: { staleTime: 60_000 } });
    return (employees.data ?? []).filter((e) => !e.dismissedOn).sort((a, b) => a.fullName.localeCompare(b.fullName, "ru"));
}

/** The caller's own employee id: a new party is served by whoever creates it unless they pick another. */
export function useMyEmployeeId(): number | null {
    const { employee } = useSession();
    const managers = useManagers();
    return managers.find((e) => e.personnelNumber === employee?.personnelNumber)?.id ?? null;
}

/** Design P7, P8, P10 «Обслуживание»: the serving unit (it follows the party) and the responsible employee. */
export function ServiceSection({ unitId, managerId, onChange }: { unitId?: number; managerId: number | null; onChange: (managerId: number | null) => void }) {
    const { employee } = useSession();
    const units = useOrgUnits();
    const managers = useManagers();
    const unitName = unitId ? units.data?.find((u) => u.id === unitId)?.name : employee?.unitName;
    return (
        <FormSection title="Обслуживание" hint="Лицо обслуживает подразделение, в котором его завели; ответственный ведёт его сделки.">
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Подразделение" htmlFor="service-unit" hint="Меняется переводом в оргструктуре">
                    <Input id="service-unit" readOnly value={unitName ?? ""} />
                </Field>
                <Field label="Ответственный" htmlFor="service-manager">
                    <NativeSelect id="service-manager" value={managerId ?? ""} onChange={(e) => onChange(e.target.value ? Number(e.target.value) : null)}>
                        <option value="">Не назначен</option>
                        {managers.map((m) => (
                            <option key={m.id} value={m.id}>
                                {m.fullName} · {m.position}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
            </div>
        </FormSection>
    );
}

/**
 * Design P8 «Обслуживание» of a client: the segment, where it came from (and through which partner), since when it is a
 * client and who leads the deals on its side (an employee of the organization, once it exists).
 */
export function ClientSection({
    value,
    onChange,
    organizationId,
    requestCompliance,
    onRequestCompliance,
}: {
    value: ClientProfile;
    onChange: (value: ClientProfile) => void;
    /** The organization whose employees can be the contact person; none for a party not created yet or a person. */
    organizationId?: number;
    requestCompliance?: boolean;
    onRequestCompliance?: (value: boolean) => void;
}) {
    const partners = useParties({ role: "Partner", page: 1 });
    const people = useOrgEmployeeList(organizationId ?? 0, { query: { enabled: !!organizationId } });
    const set = (patch: Partial<ClientProfile>) => onChange({ ...value, ...patch });
    return (
        <FormSection title="Клиент" hint="Данные роли клиента: попадают в отчёты и в письма Информирования.">
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Сегмент" htmlFor="client-segment">
                    <NativeSelect id="client-segment" value={value.segment ?? ""} onChange={(e) => set({ segment: e.target.value || null })}>
                        <option value="">Не указан</option>
                        {Object.entries(segmentLabels).map(([code, label]) => (
                            <option key={code} value={code}>
                                {label}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                <Field label="Откуда пришёл" htmlFor="client-source">
                    <NativeSelect
                        id="client-source"
                        value={value.source ?? ""}
                        onChange={(e) => set({ source: (e.target.value || null) as ClientSource | null, sourcePartnerId: null })}
                    >
                        <option value="">Не указано</option>
                        {Object.entries(sourceLabels).map(([code, label]) => (
                            <option key={code} value={code}>
                                {label}
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                {value.source === "Partner" && (
                    <Field label="Партнёр" htmlFor="client-partner" hint="Партнёр будет видеть этого клиента">
                        <NativeSelect id="client-partner" value={value.sourcePartnerId ?? ""} onChange={(e) => set({ sourcePartnerId: e.target.value ? Number(e.target.value) : null })}>
                            <option value="">Выберите партнёра</option>
                            {partners.data?.items.map((p) => (
                                <option key={p.id} value={p.id}>
                                    {p.displayName}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                )}
                <Field label="Клиент с" htmlFor="client-since" hint="Сегодня, если не указать">
                    <DateInput id="client-since" className="w-full" value={value.since ?? null} onValueChange={(v) => set({ since: v })} />
                </Field>
                {organizationId ? (
                    <Field label="Контактное лицо" htmlFor="client-contact" hint="Кто от клиента ведёт сделку">
                        <NativeSelect id="client-contact" value={value.contactPersonId ?? ""} onChange={(e) => set({ contactPersonId: e.target.value ? Number(e.target.value) : null })}>
                            <option value="">Не выбрано</option>
                            {people.data
                                ?.filter((p) => !p.leftOn)
                                .map((p) => (
                                    <option key={p.id} value={p.id}>
                                        {p.name} · {p.position}
                                    </option>
                                ))}
                        </NativeSelect>
                    </Field>
                ) : null}
            </div>
            {onRequestCompliance && (
                <label className="flex items-start gap-2.5 text-[13px]">
                    <Checkbox className="mt-0.5" checked={!!requestCompliance} onCheckedChange={(v) => onRequestCompliance(v === true)} />
                    <span>
                        Отправить на проверку комплаенс сразу
                        <span className="block text-xs text-muted-foreground">Без пройденной проверки договор не подписать. Решает служба комплаенс.</span>
                    </span>
                </label>
            )}
        </FormSection>
    );
}

/**
 * Design P9: the partner's products, the agreement with it (its scan is one of the partner's files, so it is attached
 * once the partner exists) and its commission with the account it is paid to.
 */
export function PartnerSection({
    value,
    onChange,
    accounts,
    partyId,
}: {
    value: PartnerProfile;
    onChange: (value: PartnerProfile) => void;
    accounts: BankAccount[];
    partyId?: number;
}) {
    const products = useProductList({ query: { staleTime: 60_000 } });
    const set = (patch: Partial<PartnerProfile>) => onChange({ ...value, ...patch });
    const chosen = value.productIds ?? [];
    const [percent, setPercent] = React.useState(value.commissionPercent == null ? "" : String(value.commissionPercent).replace(".", ","));
    return (
        <>
            <FormSection title="Продукты" hint="С какими продуктами работает партнёр. Ничего не отмечено — со всеми.">
                <div className="grid grid-cols-2 gap-2">
                    {products.data?.map((p) => (
                        <label key={p.id} className="flex items-center gap-2.5 text-[13px]">
                            <Checkbox
                                checked={chosen.includes(p.id)}
                                onCheckedChange={(v) => set({ productIds: v === true ? [...chosen, p.id] : chosen.filter((x) => x !== p.id) })}
                            />
                            {p.name}
                        </label>
                    ))}
                </div>
            </FormSection>
            <FormSection title="Договор с партнёром">
                <div className="grid grid-cols-3 gap-3.5">
                    <Field label="Номер" htmlFor="partner-agreement">
                        <Input id="partner-agreement" value={value.agreementNumber ?? ""} onChange={(e) => set({ agreementNumber: e.target.value || null })} />
                    </Field>
                    <Field label="Дата" htmlFor="partner-agreement-date">
                        <DateInput id="partner-agreement-date" className="w-full" value={value.agreementDate ?? null} onValueChange={(v) => set({ agreementDate: v })} />
                    </Field>
                    <Field label="Действует до" htmlFor="partner-agreement-until" hint="Пусто — бессрочно">
                        <DateInput id="partner-agreement-until" className="w-full" value={value.agreementValidUntil ?? null} onValueChange={(v) => set({ agreementValidUntil: v })} />
                    </Field>
                </div>
                <ScanField partyId={partyId} fileId={value.agreementFileId ?? null} label="Скан договора" onChange={(agreementFileId) => set({ agreementFileId })} />
            </FormSection>
            <FormSection title="Комиссия и выплаты" hint="Для агента: сколько и когда платим за приведённого клиента.">
                <div className="grid grid-cols-3 gap-3.5">
                    <Field label="Комиссия, %" htmlFor="partner-commission">
                        <Input
                            id="partner-commission"
                            inputMode="decimal"
                            value={percent}
                            onChange={(e) => {
                                setPercent(e.target.value);
                                set({ commissionPercent: parseNumber(e.target.value) });
                            }}
                        />
                    </Field>
                    <Field label="Считается от" htmlFor="partner-commission-base">
                        <NativeSelect
                            id="partner-commission-base"
                            value={value.commissionBase ?? ""}
                            onChange={(e) => set({ commissionBase: (e.target.value || null) as CommissionBase | null })}
                        >
                            <option value="">Не указано</option>
                            {Object.entries(commissionBaseLabels).map(([code, label]) => (
                                <option key={code} value={code}>
                                    {label}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    <Field label="Выплачивается" htmlFor="partner-commission-payout">
                        <NativeSelect
                            id="partner-commission-payout"
                            value={value.commissionPayout ?? ""}
                            onChange={(e) => set({ commissionPayout: (e.target.value || null) as CommissionPayout | null })}
                        >
                            <option value="">Не указано</option>
                            {Object.entries(commissionPayoutLabels).map(([code, label]) => (
                                <option key={code} value={code}>
                                    {label}
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    <Field label="Счёт для выплат" htmlFor="partner-payout-account" className="col-span-3" hint={accounts.length === 0 ? "Сначала добавьте счёт лица" : undefined}>
                        <NativeSelect id="partner-payout-account" value={value.payoutIban ?? ""} onChange={(e) => set({ payoutIban: e.target.value || null })}>
                            <option value="">Не выбран</option>
                            {accounts
                                .filter((a) => a.iban.trim().length > 0)
                                .map((a) => (
                                    <option key={a.iban} value={a.iban}>
                                        {a.iban} · {a.currencyCode}
                                    </option>
                                ))}
                        </NativeSelect>
                    </Field>
                </div>
            </FormSection>
        </>
    );
}

/** A scan kept among the party's files: uploaded here, linked by its id. */
export function ScanField({ partyId, fileId, label, onChange }: { partyId?: number; fileId: number | null; label: string; onChange: (fileId: number | null) => void }) {
    const input = React.useRef<HTMLInputElement>(null);
    const [name, setName] = React.useState<string | null>(null);
    const [pending, setPending] = React.useState(false);
    const [error, setError] = React.useState<string | null>(null);
    if (!partyId)
        return (
            <p className="text-xs text-muted-foreground">
                {label}: приложите после сохранения, он попадёт в файлы лица.
            </p>
        );
    return (
        <div className="flex flex-wrap items-center gap-2.5 text-[13px]">
            <span className="text-zinc-600">{label}:</span>
            <span className="font-medium">{name ?? (fileId ? `файл № ${fileId}` : "не приложен")}</span>
            <Button variant="outline" size="xs" pending={pending} onClick={() => input.current?.click()}>
                {fileId ? "Заменить" : "Загрузить"}
            </Button>
            {fileId && (
                <Button variant="ghost" size="xs" onClick={() => (onChange(null), setName(null))}>
                    Открепить
                </Button>
            )}
            {error && <span className="text-xs text-destructive">{error}</span>}
            <input
                ref={input}
                type="file"
                hidden
                accept=".pdf,.jpg,.jpeg,.png"
                aria-label={label}
                onChange={(e) => {
                    const file = e.target.files?.[0];
                    e.target.value = "";
                    if (!file) return;
                    setPending(true);
                    setError(null);
                    upload<PartyFileDto>(`/api/parties/${partyId}/files`, file)
                        .then((f) => (onChange(f.id), setName(f.name)))
                        .catch((err: unknown) => setError(err instanceof Error ? err.message : "Не удалось загрузить"))
                        .finally(() => setPending(false));
                }}
            />
        </div>
    );
}
