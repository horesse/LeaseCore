import * as React from "react";
import { X } from "lucide-react";
import type { AllocationStrategy, ClientType, NumberRange, Pricing, PricingKind, ProductTerms, ScheduleType } from "@/api/types";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Textarea } from "@/components/ui/textarea";
import { NumberInput } from "@/components/common/number-input";
import { formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";
import { flattenTree, useAssetTypes } from "@/features/catalog/api";
import { useEntries, useRateIndexes } from "@/features/reference/api";
import { allocationLabels, clientTypeLabels, pricingKindLabels, scheduleTypeLabels } from "./api";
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
export function ParamsTab({ value, onChange, readOnly, problems, previous }: EditorProps) {
    const terms = value.terms;
    const set = (patch: Partial<ProductTerms>) => onChange({ ...value, terms: { ...terms, ...patch } });
    const types = useAssetTypes();
    const currencies = useEntries("currencies");
    const published = flattenTree(types.data ?? []).filter(({ type }) => type.publishedVersion !== null);
    const nameOf = (id: number) => types.data?.find((t) => t.id === id)?.name ?? `Вид ${id}`;
    const hasChildren = (id: number) => types.data?.some((t) => t.parentId === id) ?? false;

    return (
        <fieldset disabled={readOnly} className="flex max-w-[1000px] flex-col gap-4">
            <Section title="Кому и что">
                <Row label="Виды имущества" error={problems["terms.assetTypeIds"]}>
                    <div className="flex flex-wrap items-center gap-2">
                        {terms.assetTypeIds.map((id) => (
                            <span key={id} className="flex h-8 items-center gap-1.5 rounded-md border bg-zinc-50 pr-1 pl-2.5 text-[13px]">
                                {nameOf(id)}
                                {hasChildren(id) && <span className="text-xs text-muted-foreground">(дочерние отдельно)</span>}
                                {!readOnly && (
                                    <button
                                        type="button"
                                        aria-label={`Убрать ${nameOf(id)}`}
                                        className="flex size-6 items-center justify-center rounded text-muted-foreground hover:bg-zinc-200"
                                        onClick={() => set({ assetTypeIds: terms.assetTypeIds.filter((x) => x !== id) })}
                                    >
                                        <X className="size-3.5" />
                                    </button>
                                )}
                            </span>
                        ))}
                        {!readOnly && (
                            <NativeSelect
                                aria-label="Добавить вид имущества"
                                className="w-[240px]"
                                value=""
                                onChange={(e) => e.target.value && set({ assetTypeIds: [...terms.assetTypeIds, Number(e.target.value)] })}
                            >
                                <option value="">Добавить вид…</option>
                                {published
                                    .filter(({ type }) => !terms.assetTypeIds.includes(type.id))
                                    .map(({ type, depth }) => (
                                        <option key={type.id} value={type.id}>
                                            {"  ".repeat(depth)}
                                            {type.name}
                                        </option>
                                    ))}
                            </NativeSelect>
                        )}
                    </div>
                    <p className="text-xs text-muted-foreground">В списке только виды с опубликованной схемой характеристик.</p>
                </Row>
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

            <Section title="Диапазоны">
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

            <Section title="Ставка, аванс, комиссия">
                <PricingRow
                    label="Ставка, % годовых"
                    unit="% годовых"
                    path="terms.rate"
                    pricing={terms.rate}
                    before={previous?.terms.rate}
                    previousNumber={previous?.number}
                    problems={problems}
                    onChange={(rate) => set({ rate })}
                />
                <PricingRow
                    label="Минимальный аванс, %"
                    unit="% от стоимости"
                    path="terms.advance"
                    pricing={terms.advance}
                    before={previous?.terms.advance}
                    previousNumber={previous?.number}
                    problems={problems}
                    onChange={(advance) => set({ advance })}
                />
                <PricingRow
                    label="Комиссия"
                    unit="% от финансирования"
                    path="terms.commission"
                    pricing={terms.commission}
                    before={previous?.terms.commission}
                    previousNumber={previous?.number}
                    problems={problems}
                    onChange={(commission) => set({ commission })}
                />
            </Section>

            <Section title="График и платежи">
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

            <Section title="Договор">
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

function PricingRow({
    label,
    unit,
    path,
    pricing,
    before,
    previousNumber,
    problems,
    onChange,
}: {
    label: string;
    unit: string;
    path: string;
    pricing: Pricing;
    before?: Pricing;
    previousNumber?: number;
    problems: Record<string, string[]>;
    onChange: (pricing: Pricing) => void;
}) {
    const changed = before && (before.kind !== pricing.kind || before.value !== pricing.value || (before.expression ?? "") !== (pricing.expression ?? ""));
    const errors = [...(problems[path] ?? []), ...(problems[`${path}.value`] ?? []), ...(problems[`${path}.indexCode`] ?? []), ...(problems[`${path}.expression`] ?? [])];

    return (
        <Row label={label} error={errors.length > 0 ? errors : undefined}>
            <div className="flex flex-col gap-2">
                <div role="radiogroup" aria-label={`${label}: способ задания`} className="flex w-[360px] gap-1 rounded-lg bg-zinc-100 p-1">
                    {(Object.keys(pricingKindLabels) as PricingKind[]).map((kind) => (
                        <button
                            key={kind}
                            type="button"
                            role="radio"
                            aria-checked={pricing.kind === kind}
                            onClick={() => onChange({ ...pricing, kind, expression: kind === "Formula" ? (pricing.expression ?? "") : null, indexCode: kind === "IndexMargin" ? (pricing.indexCode ?? "") : null })}
                            className={cn(
                                "h-7 flex-1 rounded-md text-[13px]",
                                pricing.kind === kind ? "bg-background font-medium shadow-sm" : "text-muted-foreground hover:text-foreground",
                            )}
                        >
                            {pricingKindLabels[kind]}
                        </button>
                    ))}
                </div>
                {pricing.kind === "Formula" && (
                    <>
                        <Textarea
                            aria-label={`${label}: формула`}
                            className="font-mono text-[13px]"
                            rows={2}
                            placeholder="if([item.chr.age] > 5, 30, 10)"
                            value={pricing.expression ?? ""}
                            onChange={(e) => onChange({ ...pricing, expression: e.target.value })}
                        />
                        {!problems[`${path}.expression`] && pricing.expression && (
                            <span className="text-xs text-green-700">✓ Формула проверена при сохранении · результат Decimal</span>
                        )}
                    </>
                )}
                {pricing.kind === "IndexMargin" && (
                    <div className="flex items-center gap-2">
                        <IndexSelect label={label} value={pricing.indexCode ?? ""} onChange={(indexCode) => onChange({ ...pricing, indexCode })} />
                        <span className="text-sm text-muted-foreground">+ маржа</span>
                    </div>
                )}
                <div className="flex items-center gap-2">
                    <NumberInput
                        aria-label={pricing.kind === "Formula" ? `${label}: базовое значение` : label}
                        className={cn("w-[120px]", changed && "border-amber-500 bg-amber-50")}
                        value={pricing.value}
                        onValueChange={(v) => onChange({ ...pricing, value: v ?? 0 })}
                    />
                    <span className="text-sm text-muted-foreground">{pricing.kind === "Formula" ? "база для [product.base…]" : unit}</span>
                    {changed && before && (
                        <span className="text-xs text-amber-800">
                            в версии {previousNumber}: {before.kind === pricing.kind ? formatNumber(before.value) : pricingKindLabels[before.kind].toLowerCase()}
                        </span>
                    )}
                </div>
            </div>
        </Row>
    );
}

/** REF-4: the index a floating rate follows, from the reference data. */
function IndexSelect({ label, value, onChange }: { label: string; value: string; onChange: (code: string) => void }) {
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
