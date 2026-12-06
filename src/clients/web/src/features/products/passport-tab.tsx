import * as React from "react";
import { CheckCircle2, CircleAlert } from "lucide-react";
import type { ApplicationTerms as ApplicationTermsInput, ClientType, EvaluatedFormula, Pricing, ProductTermsEvaluation, ScheduleType } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Switch } from "@/components/ui/switch";
import { SelectField } from "@/components/ui/select-field";
import { NumberInput } from "@/components/common/number-input";
import { formatNumber, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { cn } from "@/lib/utils";
import { useAssetTypeList } from "@/api/generated/catalog/catalog";
import { useProductVersions } from "@/api/generated/products/products";
import { typeLabels } from "@/features/catalog/api";
import { clientTypeLabels, completeTerms, pricingKindLabels, scheduleTypeLabels, sectionLabels, useEvaluation, useVariables, useVersionDiff } from "./api";
import { formulaUsage, useAssetSchemas } from "./assets-tab";
import { usedVariables } from "./formula";
import { FormulaText, useEntryNames } from "./formula-view";
import type { EditorProps, ProductTab } from "./product-page";
import { VariableInput } from "./variable-input";
import { pathLabel, showValue } from "./versions-tab";

function Card({ title, tab, onOpen, changes, children, className }: {
    title: string;
    tab: ProductTab;
    onOpen: (tab: ProductTab) => void;
    changes?: { path: string; before: string | null; after: string | null }[];
    children: React.ReactNode;
    className?: string;
}) {
    return (
        <section aria-label={title} className={cn("flex min-w-0 flex-col gap-3 border bg-card p-4", className)}>
            <div className="flex items-center justify-between gap-2">
                <h2 className="text-[15px] font-semibold">{title}</h2>
                <button type="button" className="text-[13px] text-zinc-700 underline underline-offset-2 hover:text-foreground" onClick={() => onOpen(tab)}>
                    {tab === "passport" ? "Открыть" : "Изменить"}
                </button>
            </div>
            {children}
            {changes && changes.length > 0 && (
                <ul aria-label="Что изменилось" className="flex flex-col gap-1 border-t pt-2 text-xs">
                    {changes.map((c) => (
                        <li key={c.path} className="flex flex-wrap items-baseline gap-1.5">
                            <span className="bg-amber-100 px-1.5 text-amber-900">изменено</span>
                            <span className="text-zinc-700">{pathLabel(c.path)}:</span>
                            <s className="text-muted-foreground">{showValue(c.before)}</s>
                            <span aria-hidden>→</span>
                            <span className="font-medium">{showValue(c.after)}</span>
                        </li>
                    ))}
                </ul>
            )}
        </section>
    );
}

function Facts({ rows }: { rows: [string, React.ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[130px_minmax(0,1fr)] gap-x-3 gap-y-1.5 text-[13px]">
            {rows.map(([k, v]) => (
                <React.Fragment key={k}>
                    <dt className="text-muted-foreground">{k}</dt>
                    <dd className="tabular">{v}</dd>
                </React.Fragment>
            ))}
        </dl>
    );
}

const range = (min: number, max: number, unit: string) => `${formatNumber(min)} – ${formatNumber(max)} ${unit}`;

/**
 * The version on one page, in words (вне ТЗ): what the product finances, to whom, on what terms and at what price,
 * with the changes against the previous version and a sample application priced by this version.
 */
export function PassportTab({
    version,
    previous,
    value,
    productCode,
    activeVersionId,
    dirty,
    onOpen,
}: EditorProps & { productCode: string; activeVersionId: number | null; dirty: boolean; onOpen: (tab: ProductTab) => void }) {
    const terms = value.terms;
    const types = useAssetTypeList();
    const variables = useVariables(version.id);
    const { schemas } = useAssetSchemas(terms.assetTypeIds);
    const diff = useVersionDiff(version.productId, previous?.number, version.status === "Draft" || previous ? version.number : undefined);
    const changes = diff.data ?? [];
    // Comparison is opt-in (вне ТЗ): an open version reads as it is; the changes show only when asked for.
    const [compare, setCompare] = React.useState(false);
    const changesOf = (...prefixes: string[]) => (compare ? changes.filter((c) => prefixes.some((p) => c.path.startsWith(p))) : []);
    const usage = formulaUsage(value);
    const nameOf = (id: number) => types.data?.find((t) => t.id === id)?.name ?? `Вид ${id}`;
    const problems = Object.values(version.problems).flat().length;
    const extraCount = value.form.extraFields.length;

    return (
        <div className="grid grid-cols-[minmax(0,1fr)_340px] gap-6">
            <div className="flex min-w-0 flex-col gap-3.5">
                {version.status === "Draft" && (
                    <div
                        role="status"
                        className={cn(
                            "flex items-center gap-2.5  border px-3.5 py-2.5 text-[13px]",
                            problems > 0 ? "border-amber-200 bg-amber-50 text-amber-900" : "border-amber-200 bg-amber-50 text-amber-900",
                        )}
                    >
                        <span className={cn("size-2 shrink-0 ", problems > 0 ? "bg-amber-600" : "bg-amber-500")} aria-hidden />
                        <span>
                            Черновик версии {version.number}
                            {previous ? ` из версии ${previous.number} · изменено параметров: ${changes.length}` : ""}
                            {" · "}
                            {problems > 0 ? `ошибок: ${problems}, до публикации их нужно исправить` : "ошибок нет, можно публиковать"}
                            {dirty ? " · есть несохранённые правки" : ""}
                        </span>
                        {previous && changes.length > 0 && (
                            <button type="button" className="ml-auto font-medium underline underline-offset-2" onClick={() => onOpen("versions")}>
                                Все отличия
                            </button>
                        )}
                    </div>
                )}

                {previous && (
                    <label className="flex w-fit items-center gap-2 text-[13px] text-zinc-700">
                        <Switch checked={compare} onCheckedChange={setCompare} aria-label={`Сравнить с версией ${previous.number}`} />
                        Сравнить с версией {previous.number}
                        {compare && <span className="text-xs text-muted-foreground">· отличий: {changes.length}</span>}
                    </label>
                )}

                <Card title="1. Что финансируем" tab="assets" onOpen={onOpen} changes={changesOf("terms.assetTypeIds")}>
                    {terms.assetTypeIds.length === 0 ? (
                        <p className="text-[13px] text-muted-foreground">Виды имущества не выбраны.</p>
                    ) : (
                        terms.assetTypeIds.map((id) => {
                            const items = schemas.get(id)?.items ?? [];
                            return (
                                <div key={id} className="flex flex-col gap-2">
                                    <div className="flex flex-wrap items-center gap-2">
                                        <span className="inline-flex h-6 items-center border border-blue-200 bg-blue-50 px-2 text-[13px] font-medium text-blue-800">
                                            {nameOf(id)}
                                        </span>
                                        <span className="text-xs text-muted-foreground">
                                            {items.length} характеристик{items.some((i) => i.inherited) ? ", часть унаследована от родительского вида" : ""}
                                        </span>
                                    </div>
                                    <div className="flex flex-wrap gap-1.5">
                                        {items.map((i) => {
                                            const used = usage.has(`item.chr.${i.code}`);
                                            return (
                                                <span
                                                    key={i.characteristicId}
                                                    title={used ? `Используется: ${usage.get(`item.chr.${i.code}`)!.join(", ")}` : typeLabels[i.type]}
                                                    className={cn(
                                                        "inline-flex h-6 items-center  border px-2 text-xs",
                                                        used ? "border-blue-300 bg-blue-100 font-medium text-blue-900" : "text-zinc-700",
                                                    )}
                                                >
                                                    {i.name}
                                                </span>
                                            );
                                        })}
                                    </div>
                                </div>
                            );
                        })
                    )}
                    <p className="text-xs text-muted-foreground">
                        Менеджер заполняет эти поля в заявлении. Выделены те, от которых зависят цена и правила этого продукта.
                    </p>
                </Card>

                <div className="grid grid-cols-2 gap-3.5">
                    <Card title="2. Кому и в какой валюте" tab="pricing" onOpen={onOpen} changes={changesOf("terms.clientTypes", "terms.currencies", "terms.amounts")}>
                        <Facts
                            rows={[
                                ["Клиенты", terms.clientTypes.map((c) => clientTypeLabels[c]).join(", ") || "—"],
                                [
                                    "Валюты и суммы",
                                    <span key="c" className="flex flex-col">
                                        {terms.currencies.map((c) => {
                                            const limit = terms.amounts.find((a) => a.currency === c);
                                            return <span key={c}>{limit ? `${c} ${range(limit.min, limit.max, "")}` : `${c}, сумма не ограничена`}</span>;
                                        })}
                                    </span>,
                                ],
                            ]}
                        />
                    </Card>
                    <Card title="3. Срок и аванс" tab="pricing" onOpen={onOpen} changes={changesOf("terms.termMonths", "terms.advancePercent.", "terms.buyoutPercent")}>
                        <Facts
                            rows={[
                                ["Срок", range(terms.termMonths.min, terms.termMonths.max, "мес.")],
                                ["Аванс", range(terms.advancePercent.min, terms.advancePercent.max, "% от стоимости")],
                                ["Выкуп", terms.buyoutPercent ? `${formatNumber(terms.buyoutPercent)} % с последним платежом` : "нет"],
                            ]}
                        />
                    </Card>
                </div>

                <Card title="4. Цена" tab="pricing" onOpen={onOpen} changes={changesOf("terms.rate", "terms.advance.", "terms.commission")}>
                    {(
                        [
                            ["Ставка", terms.rate, "% годовых"],
                            ["Минимальный аванс", terms.advance, "%"],
                            ["Комиссия", terms.commission, "% от финансирования"],
                        ] as [string, Pricing, string][]
                    ).map(([name, p, unit]) => (
                        <div key={name} className="grid grid-cols-[150px_minmax(0,1fr)] gap-3 border-t pt-2.5 first-of-type:border-t-0 first-of-type:pt-0">
                            <div className="flex flex-col gap-0.5">
                                <span className="text-[13px] font-medium">{name}</span>
                                <span className="text-xs text-muted-foreground">
                                    {pricingKindLabels[p.kind].toLowerCase()}
                                    {p.kind === "Formula" ? `, база ${formatNumber(p.value)}` : ""}
                                </span>
                            </div>
                            <div className="text-[13px]">
                                {p.kind === "Fixed" ? (
                                    `${formatNumber(p.value)} ${unit}`
                                ) : p.kind === "IndexMargin" ? (
                                    `индекс «${p.indexCode}» на дату заявления + ${formatNumber(p.value)}`
                                ) : (
                                    <FormulaText expression={p.expression} catalog={variables.data} />
                                )}
                            </div>
                        </div>
                    ))}
                </Card>

                <div className="grid grid-cols-2 gap-3.5">
                    <Card title={`5. Правила допустимости · ${value.rules.length}`} tab="rules" onOpen={onOpen} changes={changesOf("rules")}>
                        {value.rules.length === 0 ? (
                            <p className="text-[13px] text-muted-foreground">Правил нет: продукт доступен при любых значениях в диапазонах.</p>
                        ) : (
                            <ul className="flex list-disc flex-col gap-1.5 pl-5 text-[13px]">
                                {value.rules.map((r) => (
                                    <li key={r.code} title={[r.condition, r.constraint].filter(Boolean).join(" → ")}>
                                        <span className="font-medium">{r.name || r.code}.</span> {r.message}
                                    </li>
                                ))}
                            </ul>
                        )}
                    </Card>
                    <Card
                        title="6. Договор и платежи"
                        tab="pricing"
                        onOpen={onOpen}
                        changes={changesOf("terms.scheduleTypes", "terms.seasonal", "terms.vat", "terms.penalty", "terms.contractNumberMask", "terms.exchange", "terms.allocation", "terms.agent")}
                    >
                        <Facts
                            rows={[
                                ["Графики", terms.scheduleTypes.map((s) => scheduleTypeLabels[s]).join(", ")],
                                ["Пеня и НДС", `${formatNumber(terms.penaltyRatePerDay)} % в день · НДС ${formatNumber(terms.vatPercent)} %`],
                                ["Номер договора", <span key="m" className="font-mono text-xs">{maskPreview(terms.contractNumberMask, productCode)}</span>],
                                ["Форма заявления", `${value.form.sections.filter((s) => s.enabled).map((s) => sectionLabels[s.section]).join(", ")}${extraCount ? ` · доп. полей: ${extraCount}` : ""}`],
                            ]}
                        />
                    </Card>
                </div>
            </div>

            <SampleCheck version={version} activeVersionId={activeVersionId} compareActive={compare} dirty={dirty} extraCodes={value.form.extraFields.map((f) => f.code)} />
        </div>
    );
}

function maskPreview(mask: string | undefined, code: string): string {
    if (!mask) return "—";
    const now = new Date();
    return mask
        .replace(/\{ПРОДУКТ\}/g, code.toUpperCase())
        .replace(/\{ГГГГ\}/g, String(now.getFullYear()))
        .replace(/\{ГГ\}/g, String(now.getFullYear()).slice(2))
        .replace(/\{ММ\}/g, String(now.getMonth() + 1).padStart(2, "0"))
        .replace(/\{СЧ[ЁЕ]ТЧИК:(\d+)\}/g, (_, n: string) => "1".padStart(Number(n), "0"));
}

interface Sample {
    assetTypeId: number | null;
    clientType: ClientType | null;
    currency: string | null;
    scheduleType: ScheduleType | null;
    termMonths: number | null;
    advancePercent: number | null;
    cost: number | null;
    values: Record<string, unknown>;
}

/**
 * «Проверка на примере»: a typical application priced by this version (FRM-6 evaluation), next to what the version
 * in force gives the same application. Only the variables the formulas and rules use are asked for.
 */
function SampleCheck({
    version,
    activeVersionId,
    compareActive,
    dirty,
    extraCodes,
}: {
    version: EditorProps["version"];
    activeVersionId: number | null;
    /** Show what the version in force gives the same application. */
    compareActive: boolean;
    dirty: boolean;
    extraCodes: string[];
}) {
    const variables = useVariables(version.id);
    const versions = useProductVersions(version.productId);
    const saved = completeTerms(version.terms);
    const [sample, setSample] = React.useState<Sample>({
        assetTypeId: null,
        clientType: null,
        currency: null,
        scheduleType: null,
        termMonths: null,
        advancePercent: null,
        cost: 100_000,
        values: {},
    });
    const used = [...new Set(version.formulas.flatMap((f) => usedVariables(f.expression)))].filter((n) => n.startsWith("item.chr.") || n.startsWith("app.chr."));
    const byName = new Map((variables.data?.variables ?? []).map((v) => [v.name, v]));
    const names = useEntryNames(used.map((n) => byName.get(n)?.dictionaryCode));

    const assetTypeId = sample.assetTypeId ?? saved.assetTypeIds[0] ?? null;
    const input: ApplicationTermsInput | null =
        assetTypeId === null
            ? null
            : {
                  date: today(),
                  clientType: sample.clientType ?? saved.clientTypes[0] ?? "Organization",
                  currency: sample.currency ?? saved.currencies[0] ?? "BYN",
                  scheduleType: sample.scheduleType ?? saved.scheduleTypes[0] ?? "Annuity",
                  termMonths: sample.termMonths ?? Math.min(Math.max(36, saved.termMonths.min), saved.termMonths.max),
                  advancePercent: sample.advancePercent ?? Math.min(Math.max(20, saved.advancePercent.min), saved.advancePercent.max),
                  items: [
                      {
                          assetTypeId,
                          cost: sample.cost ?? 0,
                          characteristics: Object.fromEntries(used.filter((n) => n.startsWith("item.chr.")).map((n) => [n.slice(9), sample.values[n] ?? null])),
                      },
                  ],
                  extra: Object.fromEntries(extraCodes.map((c) => [c, sample.values[`app.chr.${c}`] ?? null])),
              };
    const debounced = useDebounced(input);
    const active = (versions.data ?? []).find((v) => v.id === activeVersionId);
    const published = version.status !== "Draft";
    const current = useEvaluation(published ? version.id : undefined, debounced);
    const compare = compareActive && active && active.id !== version.id ? active : undefined;
    const before = useEvaluation(compare?.id, published && compare ? debounced : null);
    const set = (patch: Partial<Sample>) => setSample({ ...sample, ...patch });

    const pick = <T extends string>(id: string, label: string, options: readonly T[], labels: Record<T, string> | null, selected: T | null, onPick: (v: T) => void) => (
        <div className="flex flex-col gap-1.5">
            <Label htmlFor={id} className="text-xs font-normal text-zinc-700">
                {label}
            </Label>
            <SelectField id={id} value={selected ?? ""} onChange={(selection) => onPick(selection as T)}>
                {options.map((o) => (
                    <option key={o} value={o}>
                        {labels ? labels[o] : o}
                    </option>
                ))}
            </SelectField>
        </div>
    );

    const result = current.data;
    const item = result?.items[0];
    const was = before.data?.items[0];
    const row = (name: string, f: EvaluatedFormula | undefined, w: EvaluatedFormula | undefined, testId: string) => (
        <div className="flex items-baseline justify-between gap-2 border-b px-3 py-2.5 last:border-b-0">
            <span className="text-[13px] text-zinc-700">{name}</span>
            <span className="flex items-baseline gap-2">
                {compare && <span className="text-xs text-muted-foreground" title={`версия ${compare.number}`}>{percent(w)}</span>}
                <span data-testid={testId} className="text-[15px] font-semibold tabular">
                    {percent(f)}
                </span>
            </span>
        </div>
    );

    return (
        <aside aria-label="Проверка на примере" className="flex flex-col gap-3.5 self-start border bg-zinc-50/70 p-4">
            <div className="flex flex-col gap-1">
                <h2 className="text-[15px] font-semibold">Проверка на примере</h2>
                <span className="text-xs text-muted-foreground">Типовое заявление: что получит клиент по этой версии. Меняйте значения, цена пересчитается.</span>
            </div>
            {!published ? (
                <p className="text-[13px] text-muted-foreground">Расчёт на примере доступен после публикации версии.</p>
            ) : saved.assetTypeIds.length === 0 ? (
                <p className="text-[13px] text-muted-foreground">Выберите вид имущества и сохраните черновик.</p>
            ) : (
                <>
                    <div className="grid grid-cols-2 gap-2.5">
                        {pick("sample-client", "Клиент", saved.clientTypes, clientTypeLabels, input?.clientType ?? null, (v) => set({ clientType: v }))}
                        {pick("sample-currency", "Валюта", saved.currencies, null, input?.currency ?? null, (v) => set({ currency: v }))}
                        <div className="flex flex-col gap-1.5">
                            <Label htmlFor="sample-term" className="text-xs font-normal text-zinc-700">
                                Срок, мес.
                            </Label>
                            <NumberInput id="sample-term" value={input?.termMonths ?? null} onValueChange={(v) => set({ termMonths: v })} />
                        </div>
                        <div className="flex flex-col gap-1.5">
                            <Label htmlFor="sample-advance" className="text-xs font-normal text-zinc-700">
                                Аванс, %
                            </Label>
                            <NumberInput id="sample-advance" value={input?.advancePercent ?? null} onValueChange={(v) => set({ advancePercent: v })} />
                        </div>
                        <div className="col-span-2 flex flex-col gap-1.5">
                            <Label htmlFor="sample-cost" className="text-xs font-normal text-zinc-700">
                                Стоимость предмета
                            </Label>
                            <NumberInput id="sample-cost" value={sample.cost} onValueChange={(v) => set({ cost: v })} />
                        </div>
                        {used.map((name) => {
                            const variable = byName.get(name);
                            const id = `sample-${name}`;
                            return (
                                <div key={name} className="flex flex-col gap-1.5">
                                    <Label htmlFor={id} className="truncate text-xs font-normal text-zinc-700" title={variable?.source}>
                                        {variable?.label ?? name}
                                    </Label>
                                    <VariableInput
                                        id={id}
                                        variable={variable}
                                        value={sample.values[name]}
                                        entries={variable?.dictionaryCode ? names[variable.dictionaryCode] : undefined}
                                        onChange={(v) => set({ values: { ...sample.values, [name]: v } })}
                                    />
                                </div>
                            );
                        })}
                    </div>
                    <div aria-live="polite" className={cn("flex flex-col  border bg-background", current.isFetching && "opacity-70")}>
                        {row("Ставка", item?.rate, was?.rate, "sample-rate")}
                        {row("Минимальный аванс", item?.minAdvance, was?.minAdvance, "sample-advance-min")}
                        {row("Комиссия", item?.commission, was?.commission, "sample-commission")}
                        <Verdict result={result} />
                    </div>
                    {compare && <p className="text-xs text-muted-foreground">Серым — действующая версия {compare.number} для того же заявления.</p>}
                    {dirty && <p className="text-xs text-muted-foreground">Считается по сохранённой версии: сохраните черновик, чтобы учесть правки.</p>}
                    {current.error && (
                        <Button variant="outline" size="sm" onClick={() => void current.refetch()}>
                            Посчитать ещё раз
                        </Button>
                    )}
                </>
            )}
        </aside>
    );
}

function percent(f: EvaluatedFormula | undefined): string {
    if (!f) return "—";
    if (f.error) return "ошибка";
    return f.value === null ? "—" : `${formatNumber(f.value)} %`;
}

function Verdict({ result }: { result?: ProductTermsEvaluation }) {
    if (!result) return null;
    return result.isEligible ? (
        <div className="flex items-center gap-2 bg-green-50 px-3 py-2.5 text-[13px] font-medium text-green-800">
            <CheckCircle2 className="size-4" aria-hidden />
            Все условия и правила выполнены
        </div>
    ) : (
        <ul className="flex flex-col gap-1 bg-amber-50 px-3 py-2.5 text-[13px] text-amber-900">
            {result.violations.map((v, i) => (
                <li key={i} className="flex gap-2">
                    <CircleAlert className="mt-0.5 size-4 shrink-0" aria-hidden />
                    {v.message}
                </li>
            ))}
        </ul>
    );
}
