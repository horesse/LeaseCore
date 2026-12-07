import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { productVersionRunSandbox } from "@/api/generated/products/products";
import type { Pricing, PricingKind, ProductVersionDto as ProductVersion, VariableCatalogDto as VariableCatalog } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { NumberInput } from "@/components/common/number-input";
import { FormulaInputs } from "@/components/common/formula-trace";
import { Label } from "@/components/ui/label";
import { formatNumber } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { cn } from "@/lib/utils";
import { completeTerms, pricingKindLabels, useVariables, type Terms as ProductTerms } from "./api";
import { ConditionsTab, conditionsLabels, IndexSelect, type ConditionsSection } from "./conditions-tab";
import { usedVariables } from "./formula";
import { FormulaEditor, VariableDetails, VariableList, useEntryNames, type FormulaEditorHandle, type Selection } from "./formula-view";
import type { EditorProps } from "./product-page";
import { VariableInput } from "./variable-input";

type PriceKey = "rate" | "advance" | "commission";
type Section = PriceKey | ConditionsSection;

const prices: Record<PriceKey, { label: string; unit: string; note: string; base: string }> = {
    rate: { label: "Ставка, % годовых", unit: "% годовых", note: "Считается для каждого предмета заявления", base: "product.baseRate" },
    advance: { label: "Минимальный аванс, %", unit: "% от стоимости", note: "Аванс по заявлению должен быть не меньше", base: "product.baseAdvance" },
    commission: { label: "Комиссия", unit: "% от финансирования", note: "Единовременная комиссия с суммы финансирования", base: "product.baseCommission" },
};

const priceTitles: Record<PriceKey, string> = { rate: "Ставка", advance: "Минимальный аванс", commission: "Комиссия" };

function changed(before: Pricing | undefined, after: Pricing): boolean {
    return !!before && (before.kind !== after.kind || before.value !== after.value || (before.expression ?? "") !== (after.expression ?? "") || (before.indexCode ?? "") !== (after.indexCode ?? ""));
}

/**
 * PRD-1 «Цена и условия» (вне ТЗ: redesign): the rate, the minimum advance and the commission, each fixed, as an
 * index plus a margin or as a formula, next to the variables a formula can use and where they come from; then the
 * other terms of the version section by section.
 */
export function PricingTab(props: EditorProps) {
    const { version, previous, value, onChange, readOnly, problems } = props;
    const [section, setSection] = React.useState<Section>("rate");
    const [selection, setSelection] = React.useState<Selection | null>(null);
    const editor = React.useRef<FormulaEditorHandle>(null);
    const variables = useVariables(version.id);
    const terms = value.terms;

    const conditionPaths: Record<ConditionsSection, string[]> = {
        clients: ["terms.clientTypes", "terms.currencies"],
        ranges: ["terms.termMonths", "terms.advancePercent", "terms.amounts"],
        payments: ["terms.scheduleTypes", "terms.seasonalCoefficients", "terms.buyoutPercent", "terms.vatPercent", "terms.penaltyRatePerDay"],
        contract: ["terms.contractNumberMask"],
    };
    const hasProblems = (s: Section) =>
        Object.keys(problems).some((p) => (s in prices ? p.startsWith(`terms.${s}`) : conditionPaths[s as ConditionsSection].some((c) => p.startsWith(c))));
    const isChanged = (s: Section) => {
        if (!previous) return false;
        if (s in prices) return changed(previous.terms[s as PriceKey], terms[s as PriceKey]);
        const keys: Record<ConditionsSection, (keyof ProductTerms)[]> = {
            clients: ["clientTypes", "currencies"],
            ranges: ["termMonths", "advancePercent", "amounts"],
            payments: ["scheduleTypes", "seasonalCoefficients", "buyoutPercent", "vatPercent", "exchangeRateMarkupPercent", "allocationStrategy", "penaltyRatePerDay", "agentFeePercent"],
            contract: ["contractNumberMask"],
        };
        return keys[s as ConditionsSection].some((k) => JSON.stringify(previous.terms[k]) !== JSON.stringify(terms[k]));
    };

    const item = (s: Section, label: string, note?: string) => (
        <button
            key={s}
            type="button"
            aria-pressed={section === s}
            onClick={() => setSection(s)}
            className={cn("flex flex-col items-start gap-0.5 border-l-2 px-2.5 py-2 text-left text-sm", section === s
                ? "border-l-primary bg-secondary font-medium text-secondary-foreground"
                : "border-l-transparent text-zinc-700 hover:bg-zinc-50")}
        >
            <span className="flex w-full items-center justify-between gap-2">
                {label}
                {hasProblems(s) ? (
                    <span className="size-2 bg-red-600" aria-label="есть ошибки" />
                ) : (
                    isChanged(s) && <span className="size-2 bg-amber-500" aria-label={`изменено относительно версии ${previous?.number}`} />
                )}
            </span>
            {note && <span className="text-xs font-normal text-muted-foreground">{note}</span>}
        </button>
    );

    const isPrice = section in prices;

    return (
        <div className={cn("grid gap-6", isPrice ? "grid-cols-[200px_minmax(0,1fr)_320px]" : "grid-cols-[200px_minmax(0,1fr)]")}>
            <nav aria-label="Цена и условия" className="flex flex-col gap-0.5 self-start border bg-card p-2">
                <span className="px-2.5 pb-1 text-xs font-medium text-muted-foreground">Цена</span>
                {(Object.keys(prices) as PriceKey[]).map((k) => item(k, priceTitles[k], pricingKindLabels[terms[k].kind].toLowerCase()))}
                <span className="px-2.5 pt-4 pb-1 text-xs font-medium text-muted-foreground">Условия</span>
                {(Object.keys(conditionsLabels) as ConditionsSection[]).map((k) => item(k, conditionsLabels[k]))}
            </nav>

            {isPrice ? (
                <PriceEditor
                    key={section}
                    priceKey={section as PriceKey}
                    version={version}
                    previous={previous}
                    terms={terms}
                    catalog={variables.data}
                    readOnly={readOnly}
                    problems={problems}
                    editor={editor}
                    selection={selection}
                    onSelect={setSelection}
                    onChange={(pricing) => onChange({ ...value, terms: { ...terms, [section]: pricing } })}
                />
            ) : (
                <ConditionsTab {...props} section={section as ConditionsSection} />
            )}

            {isPrice && (
                <aside aria-label="Переменные" className="flex max-h-[calc(100vh-220px)] min-h-[420px] min-w-0 flex-col gap-3 self-start border bg-card p-4">
                    <h2 className="text-[15px] font-semibold">Переменные</h2>
                    <VariableDetails catalog={variables.data} selection={selection} />
                    <VariableList
                        className="grow"
                        catalog={variables.data}
                        selected={selection}
                        onSelect={setSelection}
                        onInsert={readOnly || terms[section as PriceKey].kind !== "Formula" ? undefined : (text) => editor.current?.insert(text)}
                    />
                    {!readOnly && terms[section as PriceKey].kind === "Formula" && (
                        <p className="text-xs text-muted-foreground">Нажмите на переменную, чтобы вставить её в формулу.</p>
                    )}
                </aside>
            )}
        </div>
    );
}

function PriceEditor({
    priceKey,
    version,
    previous,
    terms,
    catalog,
    readOnly,
    problems,
    editor,
    selection,
    onSelect,
    onChange,
}: {
    priceKey: PriceKey;
    version: ProductVersion;
    previous?: ProductVersion;
    terms: ProductTerms;
    catalog?: VariableCatalog;
    readOnly: boolean;
    problems: Record<string, string[]>;
    editor: React.Ref<FormulaEditorHandle>;
    selection: Selection | null;
    onSelect: (s: Selection) => void;
    onChange: (pricing: Pricing) => void;
}) {
    const { label, unit, note, base } = prices[priceKey];
    const pricing = terms[priceKey];
    const before = previous?.terms[priceKey];
    const path = `terms.${priceKey}`;
    const errors = [...(problems[path] ?? []), ...(problems[`${path}.value`] ?? []), ...(problems[`${path}.indexCode`] ?? [])];
    const baseLabel = catalog?.variables.find((v) => v.name === base)?.label ?? "База";
    const valueChanged = !!before && before.value !== pricing.value;

    return (
        <div className="flex min-w-0 flex-col gap-4">
            {/* Only the inputs are disabled on a published version: the formula stays switchable between names and code. */}
            <fieldset disabled={readOnly} className="flex min-w-0 flex-col gap-4 border bg-card p-4">
                <div className="flex flex-wrap items-end justify-between gap-3">
                    <div className="flex flex-col gap-0.5">
                        <h2 className="text-[17px] font-semibold">{label}</h2>
                        <span className="text-[13px] text-muted-foreground">{note}</span>
                    </div>
                    <div role="radiogroup" aria-label={`${label}: способ задания`} className="flex flex-wrap gap-0.5 border bg-zinc-50 p-1">
                        {(Object.keys(pricingKindLabels) as PricingKind[]).map((kind) => (
                            <button
                                key={kind}
                                type="button"
                                role="radio"
                                aria-checked={pricing.kind === kind}
                                onClick={() =>
                                    onChange({
                                        ...pricing,
                                        kind,
                                        expression: kind === "Formula" ? (pricing.expression ?? "") : null,
                                        indexCode: kind === "IndexMargin" ? (pricing.indexCode ?? "") : null,
                                    })
                                }
                                className={cn("h-7 px-3 text-[13px]", pricing.kind === kind
                                    ? "bg-secondary font-medium text-secondary-foreground"
                                    : "text-muted-foreground hover:text-foreground")}
                            >
                                {pricingKindLabels[kind]}
                            </button>
                        ))}
                    </div>
                </div>

                <div className="flex flex-wrap items-center gap-2">
                    {pricing.kind === "IndexMargin" && (
                        <>
                            <IndexSelect label={label} value={pricing.indexCode ?? ""} onChange={(indexCode) => onChange({ ...pricing, indexCode })} />
                            <span className="text-sm text-muted-foreground">+ маржа</span>
                        </>
                    )}
                    {pricing.kind === "Formula" && (
                        <Label htmlFor={`${priceKey}-value`} className="mr-1">
                            {baseLabel}
                        </Label>
                    )}
                    <NumberInput
                        id={`${priceKey}-value`}
                        aria-label={pricing.kind === "Formula" ? `${label}: базовое значение` : label}
                        className={cn("w-[120px]", valueChanged && "border-amber-500 bg-amber-50")}
                        value={pricing.value}
                        onValueChange={(v) => onChange({ ...pricing, value: v ?? 0 })}
                    />
                    <span className="text-sm text-muted-foreground">{unit}</span>
                    {changed(before, pricing) && before && (
                        <span className="text-xs text-amber-800">
                            в версии {previous!.number}: {before.kind === pricing.kind ? formatNumber(before.value) : pricingKindLabels[before.kind].toLowerCase()}
                        </span>
                    )}
                </div>
                {pricing.kind === "Formula" && (
                    <p className="-mt-2 text-xs text-muted-foreground">
                        В формуле это переменная «{baseLabel}»: меняя её, вы меняете {priceKey === "rate" ? "ставку" : priceKey === "advance" ? "аванс" : "комиссию"} без правки формулы.
                    </p>
                )}
                {errors.length > 0 && (
                    <p role="alert" className="text-xs text-destructive">
                        {errors.join(" ")}
                    </p>
                )}
            </fieldset>

            {pricing.kind === "Formula" && (
                <>
                    <FormulaEditor
                        ref={editor}
                        id={`${priceKey}-formula`}
                        label="Формула"
                        value={pricing.expression ?? ""}
                        onChange={(expression) => onChange({ ...pricing, expression })}
                        catalog={catalog}
                        readOnly={readOnly}
                        error={problems[`${path}.expression`]}
                        placeholder="if([item.chr.age] > 5, 30, 10)"
                        selected={selection}
                        onSelect={onSelect}
                        ok={`✓ Формула проверена при сохранении · результат — число · переменных: ${usedVariables(pricing.expression).length}`}
                    />
                    <PriceSample priceKey={priceKey} version={version} previous={previous} terms={terms} catalog={catalog} />
                </>
            )}
        </div>
    );
}

function productValues(terms: ProductTerms): Record<string, unknown> {
    return {
        "product.baseRate": terms.rate.value,
        "product.baseAdvance": terms.advance.value,
        "product.baseCommission": terms.commission.value,
        "product.penaltyRate": terms.penaltyRatePerDay,
    };
}

function useSandbox(versionId: number | undefined, expression: string | null | undefined, values: Record<string, unknown>, enabled: boolean) {
    return useQuery({
        queryKey: [...apiKey`/api/product-versions/${versionId}/sandbox`, expression, values],
        queryFn: ({ signal }) => productVersionRunSandbox(versionId!, { expression: expression ?? "", resultType: "Decimal", values }, { signal }),
        enabled: enabled && versionId !== undefined && !!expression?.trim(),
        staleTime: Infinity,
    });
}

/** FRM-5 «Проверка на примере»: only the variables of this formula; the product's own values are taken as they are. */
function PriceSample({
    priceKey,
    version,
    previous,
    terms,
    catalog,
}: {
    priceKey: PriceKey;
    version: ProductVersion;
    previous?: ProductVersion;
    terms: ProductTerms;
    catalog?: VariableCatalog;
}) {
    const { has } = useSession();
    const canRun = has(Permissions.ProductWrite);
    const pricing = terms[priceKey];
    const used = usedVariables(pricing.expression).filter((n) => !n.startsWith("product."));
    const byName = new Map((catalog?.variables ?? []).map((v) => [v.name, v]));
    const names = useEntryNames(used.map((n) => byName.get(n)?.dictionaryCode));
    const [values, setValues] = React.useState<Record<string, unknown>>({});
    const sample = Object.fromEntries(used.map((n) => [n, values[n] ?? null]));
    const input = useDebounced({ expression: pricing.expression ?? "", values: { ...sample, ...productValues(terms) } });
    const result = useSandbox(version.id, input.expression, input.values, canRun);

    const was = previous?.terms[priceKey];
    const wasValues = previous ? { ...Object.fromEntries(usedVariables(was?.expression).filter((n) => !n.startsWith("product.")).map((n) => [n, sample[n] ?? null])), ...productValues(completeTerms(previous.terms)) } : {};
    const wasResult = useSandbox(previous?.id, was?.kind === "Formula" ? was.expression : null, wasValues, canRun);
    const wasText =
        !was || !previous
            ? null
            : was.kind === "Fixed"
              ? `${formatNumber(was.value)} %`
              : was.kind === "IndexMargin"
                ? `индекс + ${formatNumber(was.value)}`
                : typeof wasResult.data?.value === "number"
                  ? `${formatNumber(wasResult.data.value)} %`
                  : "—";

    if (!canRun) return null;
    const errors = result.data?.errors ?? [];
    const value = result.data?.value;

    return (
        <section aria-label="Проверка на примере" className="flex flex-col gap-3 border bg-card p-4">
            <div className="flex items-baseline justify-between gap-2">
                <h3 className="text-sm font-semibold">Проверка на примере</h3>
                <span className="text-xs text-muted-foreground">поля — только переменные этой формулы</span>
            </div>
            {used.length > 0 && (
                <div className="grid grid-cols-3 gap-3">
                    {used.map((name) => {
                        const variable = byName.get(name);
                        const id = `sample-${priceKey}-${name}`;
                        return (
                            <div key={name} className="flex flex-col gap-1.5">
                                <Label htmlFor={id} className="text-xs font-normal text-zinc-700" title={variable?.source}>
                                    {variable?.label ?? name}
                                </Label>
                                <VariableInput
                                    id={id}
                                    variable={variable}
                                    value={values[name]}
                                    entries={variable?.dictionaryCode ? names[variable.dictionaryCode] : undefined}
                                    onChange={(v) => setValues({ ...values, [name]: v })}
                                />
                            </div>
                        );
                    })}
                </div>
            )}
            <div aria-live="polite" className={cn("grid grid-cols-[minmax(0,1fr)_160px] items-center gap-4 border bg-zinc-50 px-3.5 py-3", result.isFetching && "opacity-70")}>
                <div className="flex flex-col gap-1 text-xs text-zinc-700">
                    {errors.length > 0 ? (
                        <span className="text-destructive">{errors.join(" ")}</span>
                    ) : result.data?.error ? (
                        <span className="text-amber-800">{result.data.error}</span>
                    ) : (
                        <FormulaInputs label="Из чего посчитано" inputs={result.data?.inputs?.filter((i) => !i.name.startsWith("product."))} />
                    )}
                    {!result.data && <span className="text-muted-foreground">Заполните значения — результат посчитается сам.</span>}
                </div>
                <div className="flex flex-col items-end gap-0.5">
                    <span className="text-xs text-muted-foreground">{priceTitles[priceKey]}</span>
                    <span data-testid={`sample-${priceKey}`} className="text-2xl font-semibold tracking-tight tabular">
                        {typeof value === "number" ? `${formatNumber(value)} %` : "—"}
                    </span>
                    {wasText && <span className="text-xs text-muted-foreground">в версии {previous!.number}: {wasText}</span>}
                </div>
            </div>
        </section>
    );
}
