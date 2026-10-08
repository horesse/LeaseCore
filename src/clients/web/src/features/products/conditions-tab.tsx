import * as React from "react";
import type { AllocationStrategy, ClientType, NumberRange, ScheduleType } from "@/api/generated/model";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { NumberInput } from "@/components/common/number-input";
import { formatNumber } from "@/lib/format";
import { useRateIndexList as useRateIndexes } from "@/api/generated/rate-indexes/rate-indexes";
import { useEntries } from "@/features/reference/api";
import { allocationLabels, clientTypeLabels, scheduleTypeLabels, type Terms } from "./api";
import type { EditorProps } from "./product-page";

function Section({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-4 rounded-xl border p-5">
            <h2 className="text-[15px] font-semibold">{title}</h2>
            {children}
        </section>
    );
}

function Row({ label, children, error }: { label: string; children: React.ReactNode; error?: string[] }) {
    return (
        <div className="grid grid-cols-[200px_1fr] items-start gap-4">
            <span className="pt-2 text-sm font-medium">{label}</span>
            <div className="flex flex-col gap-1.5">
                {children}
                {error && (
                    <p role="alert" className="text-xs text-destructive">
                        {error.join(" ")}
                    </p>
                )}
            </div>
        </div>
    );
}

/** CTR-2: how the mask reads on today's date with the product code «AGRO», as the server renders it. */
function preview(mask: string | undefined): string {
    if (!mask) return "—";
    const now = new Date();
    return mask
        .replace(/\{ПРОДУКТ\}/g, "AGRO")
        .replace(/\{ГГГГ\}/g, String(now.getFullYear()))
        .replace(/\{ГГ\}/g, String(now.getFullYear()).slice(2))
        .replace(/\{ММ\}/g, String(now.getMonth() + 1).padStart(2, "0"))
        .replace(/\{СЧ[ЁЕ]ТЧИК:(\d+)\}/g, (_, n: string) => "1".padStart(Number(n), "0"));
}

const monthNames = ["Янв", "Фев", "Мар", "Апр", "Май", "Июн", "Июл", "Авг", "Сен", "Окт", "Ноя", "Дек"];

function toggle<T>(list: T[], item: T, on: boolean): T[] {
    return on ? [...list.filter((x) => x !== item), item] : list.filter((x) => x !== item);
}

/** PRD-1 parameters of the version (mockup «E2: параметры версии продукта»). */
export type ConditionsSection = "clients" | "ranges" | "payments" | "contract";

export const conditionsLabels: Record<ConditionsSection, string> = {
    clients: "Кому и в какой валюте",
    ranges: "Срок, аванс и суммы",
    payments: "График и платежи",
    contract: "Договор",
};

/** PRD-1 terms of the version other than the price, one section at a time («Цена и условия»). */
export function ConditionsTab({ section, value, onChange, readOnly, problems }: EditorProps & { section: ConditionsSection }) {
    const terms = value.terms;
    const set = (patch: Partial<Terms>) => onChange({ ...value, terms: { ...terms, ...patch } });
    const currencies = useEntries("currencies");

    return (
        <fieldset disabled={readOnly} className="flex max-w-[1000px] flex-col gap-4">
            {section === "clients" && (
                <Section title={conditionsLabels.clients}>
                <Row label="Типы клиентов" error={problems["terms.clientTypes"]}>
                    <div className="flex gap-5 pt-2">
                        {(Object.keys(clientTypeLabels) as ClientType[]).map((t) => (
                            <label key={t} className="flex items-center gap-2 text-sm">
                                <Checkbox checked={terms.clientTypes.includes(t)} onCheckedChange={(v) => set({ clientTypes: toggle(terms.clientTypes, t, v === true) })} />
                                {clientTypeLabels[t]}
                            </label>
                        ))}
                    </div>
                </Row>
                <Row label="Валюты" error={problems["terms.currencies"]}>
                    <div className="flex flex-wrap gap-5 pt-2">
                        {(currencies.data ?? []).map((c) => (
                            <label key={c.code} className="flex items-center gap-2 text-sm" title={c.name}>
                                <Checkbox
                                    checked={terms.currencies.includes(c.code)}
                                    onCheckedChange={(v) =>
                                        set({
                                            currencies: toggle(terms.currencies, c.code, v === true),
                                            amounts: v === true ? terms.amounts : terms.amounts.filter((a) => a.currency !== c.code),
                                        })
                                    }
                                />
                                {c.code}
                            </label>
                        ))}
                    </div>
                </Row>
                </Section>
            )}
            {section === "ranges" && (
                <Section title={conditionsLabels.ranges}>
                <RangeRow label="Срок, мес." range={terms.termMonths} onChange={(termMonths) => termMonths && set({ termMonths })} error={problems["terms.termMonths"]} />
                <RangeRow label="Аванс, %" range={terms.advancePercent} onChange={(advancePercent) => advancePercent && set({ advancePercent })} error={problems["terms.advancePercent"]} />
                {terms.currencies.map((currency) => {
                    const index = terms.amounts.findIndex((a) => a.currency === currency);
                    const limit = index >= 0 ? terms.amounts[index] : null;
                    return (
                        <RangeRow
                            key={currency}
                            label={`Сумма, ${currency}`}
                            range={limit}
                            optional
                            onChange={(range) =>
                                set({
                                    amounts: range
                                        ? [...terms.amounts.filter((a) => a.currency !== currency), { currency, ...range }]
                                        : terms.amounts.filter((a) => a.currency !== currency),
                                })
                            }
                            error={index >= 0 ? problems[`terms.amounts[${index}]`] : undefined}
                        />
                    );
                })}
                </Section>
            )}
            {section === "payments" && (
                <Section title={conditionsLabels.payments}>
                <Row label="Типы графика" error={problems["terms.scheduleTypes"]}>
                    <div className="flex gap-5 pt-2">
                        {(Object.keys(scheduleTypeLabels) as ScheduleType[]).map((t) => (
                            <label key={t} className="flex items-center gap-2 text-sm">
                                <Checkbox checked={terms.scheduleTypes.includes(t)} onCheckedChange={(v) => set({ scheduleTypes: toggle(terms.scheduleTypes, t, v === true) })} />
                                {scheduleTypeLabels[t]}
                            </label>
                        ))}
                    </div>
                </Row>
                {terms.scheduleTypes.includes("Seasonal") && (
                    <Row label="Сезонные коэффициенты" error={problems["terms.seasonalCoefficients"]}>
                        <div className="grid grid-cols-12 gap-1.5">
                            {monthNames.map((month, i) => (
                                <label key={month} className="flex flex-col gap-1 text-center text-xs text-muted-foreground">
                                    {month}
                                    <NumberInput
                                        aria-label={`Коэффициент, ${month}`}
                                        className="px-1.5 text-center"
                                        value={terms.seasonalCoefficients[i] ?? 1}
                                        onValueChange={(v) => set({ seasonalCoefficients: terms.seasonalCoefficients.map((c, j) => (j === i ? (v ?? 0) : c)) })}
                                    />
                                </label>
                            ))}
                        </div>
                        <p className="text-xs text-muted-foreground">Доля возмещения стоимости в месяце относительно других: 0 — без возмещения, 2 — вдвое больше.</p>
                    </Row>
                )}
                <Row label="Выкупная стоимость" error={problems["terms.buyoutPercent"]}>
                    <div className="flex items-center gap-2">
                        <NumberInput aria-label="Выкупная стоимость, %" className="w-24" value={terms.buyoutPercent} onValueChange={(v) => set({ buyoutPercent: v ?? 0 })} />
                        <span className="text-sm text-muted-foreground">% стоимости предмета, платится с последним платежом</span>
                    </div>
                </Row>
                <Row label="НДС в графике" error={problems["terms.vatPercent"]}>
                    <div className="flex items-center gap-2">
                        <NumberInput aria-label="НДС, %" className="w-24" value={terms.vatPercent} onValueChange={(v) => set({ vatPercent: v ?? 0 })} />
                        <span className="text-sm text-muted-foreground">% на возмещение и доход</span>
                    </div>
                </Row>
                <Row label="Курс для разнесения" error={problems["terms.exchangeRateMarkupPercent"]}>
                    <div className="flex items-center gap-2">
                        <span className="text-sm text-zinc-700">НБ РБ на дату платежа, надбавка</span>
                        <NumberInput
                            aria-label="Надбавка к курсу, %"
                            className="w-24"
                            value={terms.exchangeRateMarkupPercent}
                            onValueChange={(v) => set({ exchangeRateMarkupPercent: v ?? 0 })}
                        />
                        <span className="text-sm text-muted-foreground">%</span>
                    </div>
                </Row>
                <Row label="Стратегия разнесения">
                    <NativeSelect
                        aria-label="Стратегия разнесения"
                        className="w-[320px]"
                        value={terms.allocationStrategy}
                        onChange={(e) => set({ allocationStrategy: e.target.value as AllocationStrategy })}
                    >
                        {(Object.keys(allocationLabels) as AllocationStrategy[]).map((a) => (
                            <option key={a} value={a}>
                                {allocationLabels[a]}
                            </option>
                        ))}
                    </NativeSelect>
                </Row>
                <Row label="Пеня, % в день" error={problems["terms.penaltyRatePerDay"]}>
                    <NumberInput aria-label="Пеня, % в день" className="w-24" value={terms.penaltyRatePerDay} onValueChange={(v) => set({ penaltyRatePerDay: v ?? 0 })} />
                </Row>
                <Row label="Вознаграждение агента, % от финансирования" error={problems["terms.agentFeePercent"]}>
                    <NumberInput
                        aria-label="Вознаграждение агента, %"
                        className="w-24"
                        value={terms.agentFeePercent ?? 0}
                        onValueChange={(v) => set({ agentFeePercent: v ?? 0 })}
                    />
                </Row>
                </Section>
            )}
            {section === "contract" && (
                <Section title={conditionsLabels.contract}>
                <Row label="Маска номера" error={problems["terms.contractNumberMask"]}>
                    <Input
                        aria-label="Маска номера договора"
                        className="w-[320px] font-mono"
                        value={terms.contractNumberMask ?? ""}
                        onChange={(e) => set({ contractNumberMask: e.target.value })}
                    />
                    <p className="text-xs text-muted-foreground">
                        {"{ПРОДУКТ}"} — код продукта, {"{ГГГГ}"}, {"{ГГ}"}, {"{ММ}"} — дата подписания, {"{СЧЁТЧИК:6}"} — номер по порядку без пропусков, отдельный для каждого
                        сочетания остальных частей. Сейчас: {preview(terms.contractNumberMask)}
                    </p>
                </Row>
                </Section>
            )}
        </fieldset>
    );
}

function RangeRow({
    label,
    range,
    onChange,
    error,
    optional,
}: {
    label: string;
    range: NumberRange | null;
    onChange: (range: NumberRange | null) => void;
    error?: string[];
    /** An amount limit: both ends empty means «not limited». */
    optional?: boolean;
}) {
    const update = (min: number | null, max: number | null) =>
        onChange(optional && min === null && max === null ? null : { min: min ?? 0, max: max ?? 0 });
    return (
        <Row label={label} error={error}>
            <div className="flex items-center gap-2">
                <span className="text-sm text-muted-foreground">от</span>
                <NumberInput aria-label={`${label} от`} className="w-32" value={range?.min} onValueChange={(v) => update(v, range?.max ?? null)} />
                <span className="text-sm text-muted-foreground">до</span>
                <NumberInput aria-label={`${label} до`} className="w-32" value={range?.max} onValueChange={(v) => update(range?.min ?? null, v)} />
                {optional && !range && <span className="text-xs text-muted-foreground">не ограничена</span>}
            </div>
        </Row>
    );
}

/** REF-4: the index a floating rate follows, from the reference data. */
export function IndexSelect({ label, value, onChange }: { label: string; value: string; onChange: (code: string) => void }) {
    const indexes = useRateIndexes();
    return (
        <NativeSelect aria-label={`${label}: индекс`} className="w-64" value={value} onChange={(e) => onChange(e.target.value)}>
            <option value="">Выберите индекс</option>
            {(indexes.data ?? []).map((i) => (
                <option key={i.code} value={i.code}>
                    {i.name}
                    {i.current !== null ? ` · ${formatNumber(i.current)} %` : ""}
                </option>
            ))}
        </NativeSelect>
    );
}
