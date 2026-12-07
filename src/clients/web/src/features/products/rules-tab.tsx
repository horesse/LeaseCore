import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, Trash2 } from "lucide-react";
import { productVersionRunSandbox } from "@/api/generated/products/products";
import type { EligibilityRule, VariableDto as Variable, VariableCatalogDto as VariableCatalog } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { EmptyState } from "@/components/common/empty-state";
import { FormulaInputs } from "@/components/common/formula-trace";
import { cn } from "@/lib/utils";
import { useDebounced } from "@/lib/use-debounced";
import { useVariables, variablesOf } from "./api";
import { FormulaEditor, VariableDetails, VariableList, useEntryNames, type FormulaEditorHandle, type Selection } from "./formula-view";
import { VariableInput } from "./variable-input";
import type { EditorProps } from "./product-page";

const newRule = (index: number): EligibilityRule => ({ code: `rule_${index}`, name: "", condition: "", constraint: "", message: "" });

/** PRD-3 eligibility rules on formulas with the FRM-5 sandbox (mockup «E2: правило допустимости и песочница»). */
export function RulesTab({ version, value, onChange, readOnly, problems }: EditorProps) {
    const rules = value.rules;
    const [selected, setSelected] = React.useState(0);
    const variables = useVariables(version.id);
    const setRules = (next: EligibilityRule[]) => onChange({ ...value, rules: next });
    const rule = rules[selected];
    const errorsOf = (i: number) => Object.entries(problems).filter(([path]) => path.startsWith(`rules[${i}]`));
    const [selection, setSelection] = React.useState<Selection | null>(null);
    const [target, setTarget] = React.useState<"condition" | "constraint">("constraint");
    const condition = React.useRef<FormulaEditorHandle>(null);
    const constraint = React.useRef<FormulaEditorHandle>(null);

    // Same layout as «Цена и условия»: list on the left, the formula with its check below, variables on the right.
    return (
        <div className="grid grid-cols-[200px_minmax(0,1fr)_320px] gap-6">
            <div className="flex flex-col gap-2 self-start border bg-card p-3">
                <div className="flex items-center justify-between">
                    <h2 className="text-[15px] font-semibold">Правила</h2>
                    {!readOnly && (
                        <Button
                            variant="outline"
                            size="sm"
                            onClick={() => {
                                setRules([...rules, newRule(rules.length + 1)]);
                                setSelected(rules.length);
                            }}
                        >
                            <Plus />
                            Добавить
                        </Button>
                    )}
                </div>
                {problems.rules && <p className="text-xs text-destructive">{problems.rules.join(" ")}</p>}
                {rules.map((r, i) => {
                    const hasErrors = errorsOf(i).length > 0;
                    return (
                        <button
                            key={i}
                            type="button"
                            onClick={() => setSelected(i)}
                            className={cn(
                                "flex flex-col items-start gap-0.5 border px-3 py-2 text-left",
                                i === selected ? "border-blue-200 bg-secondary text-secondary-foreground" : "hover:bg-zinc-50",
                            )}
                        >
                            <span className="text-[13px] font-medium">{r.name || "Без названия"}</span>
                            <span className={cn("text-xs", hasErrors ? "text-destructive" : "text-green-700")}>{hasErrors ? "есть ошибки" : "✓ проверено"}</span>
                        </button>
                    );
                })}
                {rules.length === 0 && <p className="text-[13px] text-muted-foreground">Правил нет: продукт доступен при любых значениях в диапазонах.</p>}
            </div>

            {rule ? (
                <div className="flex min-w-0 flex-col gap-4">
                    <RuleEditor
                        key={selected}
                        rule={rule}
                        index={selected}
                        readOnly={readOnly}
                        problems={problems}
                        catalog={variables.data}
                        selection={selection}
                        onSelect={setSelection}
                        conditionRef={condition}
                        constraintRef={constraint}
                        onTarget={setTarget}
                        onChange={(r) => setRules(rules.map((x, i) => (i === selected ? r : x)))}
                        onRemove={() => {
                            setRules(rules.filter((_, i) => i !== selected));
                            setSelected(Math.max(0, selected - 1));
                        }}
                    />
                    <Sandbox versionId={version.id} rule={rule} variables={variables.data?.variables ?? []} />
                </div>
            ) : (
                <EmptyState title="Выберите или добавьте правило">Правило: «если условие, то должно выполняться ограничение», иначе заявление получает ошибку.</EmptyState>
            )}

            <aside aria-label="Переменные" className="flex max-h-[calc(100vh-220px)] min-h-[420px] min-w-0 flex-col gap-3 self-start border bg-card p-4">
                <h2 className="text-[15px] font-semibold">Переменные</h2>
                <VariableDetails catalog={variables.data} selection={selection} />
                <VariableList
                    className="grow"
                    catalog={variables.data}
                    selected={selection}
                    onSelect={setSelection}
                    onInsert={readOnly || !rule ? undefined : (text) => (target === "condition" ? condition : constraint).current?.insert(text)}
                />
                {!readOnly && rule && <p className="text-xs text-muted-foreground">Нажмите на переменную, чтобы вставить её в формулу.</p>}
            </aside>
        </div>
    );
}

function RuleEditor({
    rule,
    index,
    readOnly,
    problems,
    catalog,
    selection,
    onSelect,
    conditionRef,
    constraintRef,
    onTarget,
    onChange,
    onRemove,
}: {
    rule: EligibilityRule;
    index: number;
    readOnly: boolean;
    problems: Record<string, string[]>;
    catalog?: VariableCatalog;
    selection: Selection | null;
    onSelect: (selection: Selection) => void;
    conditionRef: React.Ref<FormulaEditorHandle>;
    constraintRef: React.Ref<FormulaEditorHandle>;
    onTarget: (target: "condition" | "constraint") => void;
    onChange: (rule: EligibilityRule) => void;
    onRemove: () => void;
}) {
    const error = (field: string) => problems[`rules[${index}].${field}`];
    return (
        <div className="flex flex-col gap-4">
            {/* Only the inputs are disabled on a published version: the formulas stay switchable between names and code. */}
            <fieldset disabled={readOnly} className="grid min-w-0 grid-cols-[minmax(0,1fr)_minmax(0,200px)] gap-4 border bg-card p-4">
                <div className="flex flex-col gap-2">
                    <Label htmlFor="rule-name">Название</Label>
                    <Input id="rule-name" value={rule.name} onChange={(e) => onChange({ ...rule, name: e.target.value })} />
                    {error("name") && <p className="text-xs text-destructive">{error("name")!.join(" ")}</p>}
                </div>
                <div className="flex flex-col gap-2">
                    <Label htmlFor="rule-code">Код</Label>
                    <Input id="rule-code" className="font-mono" value={rule.code} onChange={(e) => onChange({ ...rule, code: e.target.value })} />
                    {error("code") && <p className="text-xs text-destructive">{error("code")!.join(" ")}</p>}
                </div>
            </fieldset>
            <FormulaEditor
                ref={conditionRef}
                id="rule-condition"
                label="Если (условие; пусто: правило действует всегда)"
                value={rule.condition ?? ""}
                onChange={(value) => {
                    onTarget("condition");
                    onChange({ ...rule, condition: value });
                }}
                catalog={catalog}
                readOnly={readOnly}
                error={error("condition")}
                selected={selection}
                onSelect={onSelect}
            />
            <FormulaEditor
                ref={constraintRef}
                id="rule-constraint"
                label="То должно выполняться (ограничение)"
                value={rule.constraint}
                onChange={(value) => {
                    onTarget("constraint");
                    onChange({ ...rule, constraint: value });
                }}
                catalog={catalog}
                readOnly={readOnly}
                error={error("constraint")}
                selected={selection}
                onSelect={onSelect}
            />
            <ObjectCountLimit constraint={rule.constraint} readOnly={readOnly} onChange={(constraint, message) => {
                onChange({ ...rule, constraint, message: rule.message || message });
            }} />
            <fieldset disabled={readOnly} className="flex flex-col gap-2">
                <Label htmlFor="rule-message">Текст ошибки для менеджера</Label>
                <Input id="rule-message" value={rule.message} onChange={(e) => onChange({ ...rule, message: e.target.value })} />
                {error("message") && <p className="text-xs text-destructive">{error("message")!.join(" ")}</p>}
            </fieldset>
            {!readOnly && (
                <div>
                    <Button variant="ghost" size="sm" className="text-destructive" onClick={onRemove}>
                        <Trash2 />
                        Удалить правило
                    </Button>
                </div>
            )}
        </div>
    );
}

function ObjectCountLimit({ constraint, readOnly, onChange }: {
    constraint: string; readOnly: boolean; onChange: (expression: string, message: string) => void;
}) {
    const parse = (symbol: string) => new RegExp(`\\[app\\.itemCount\\] ${symbol}= (\\d+)`).exec(constraint)?.[1] ?? "";
    const [min, setMin] = React.useState(parse(">"));
    const [max, setMax] = React.useState(parse("<"));
    const valid = [min, max].every((value) => !value || /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value)))
        && (min || max) && (!min || !max || Number(min) <= Number(max));
    const apply = () => {
        const expression = [min && `[app.itemCount] >= ${min}`, max && `[app.itemCount] <= ${max}`].filter(Boolean).join(" and ");
        const message = min && max ? `Количество предметов должно быть от ${min} до ${max}.`
            : min ? `В заявлении должно быть не меньше ${min} предметов.` : `Допустимо не больше ${max} предметов в заявлении.`;
        onChange(expression, message);
    };
    if (readOnly) return null;
    return <details className="border bg-card p-3" open={!!(parse(">") || parse("<"))}>
        <summary className="cursor-pointer text-sm font-semibold">Ограничение по количеству предметов</summary>
        <p className="mt-2 text-xs text-muted-foreground">Задайте одну или обе границы. Кнопка подставит ограничение в поле формулы выше.</p>
        <div className="mt-2 flex flex-wrap items-end gap-2">
            <label className="flex w-28 flex-col gap-1 text-[13px]">Минимум
                <Input type="number" min={1} value={min} onChange={(event) => setMin(event.target.value)} />
            </label>
            <label className="flex w-28 flex-col gap-1 text-[13px]">Максимум
                <Input type="number" min={1} value={max} onChange={(event) => setMax(event.target.value)} />
            </label>
            <Button size="sm" variant="outline" disabled={!valid} onClick={apply}>{constraint ? "Заменить ограничение" : "Подставить ограничение"}</Button>
        </div>
    </details>;
}

function useFormula(versionId: number, expression: string | null | undefined, values: Record<string, unknown>) {
    return useQuery({
        queryKey: [...apiKey`/api/product-versions/${versionId}/sandbox`, expression, values],
        queryFn: ({ signal }) => productVersionRunSandbox(versionId, { expression: expression ?? "", resultType: "Boolean", values }, { signal }),
        enabled: !!expression?.trim(),
        staleTime: Infinity,
    });
}

/** FRM-5: substitute values and see whether the rule holds, before publishing. */
function Sandbox({ versionId, rule, variables }: { versionId: number; rule?: EligibilityRule; variables: Variable[] }) {
    const used = [...new Set([...variablesOf(rule?.condition), ...variablesOf(rule?.constraint)])];
    const [values, setValues] = React.useState<Record<string, unknown>>({});
    const entries = useEntryNames(used.map((u) => variables.find((v) => v.name === u)?.dictionaryCode));
    const input = useDebounced({ condition: rule?.condition ?? "", constraint: rule?.constraint ?? "", values: Object.fromEntries(used.map((u) => [u, values[u] ?? null])) });
    const condition = useFormula(versionId, input.condition, input.values);
    const constraint = useFormula(versionId, input.constraint, input.values);

    const errors = [...(condition.data?.errors ?? []), ...(constraint.data?.errors ?? [])];
    const runtime = condition.data?.error ?? constraint.data?.error;
    const hasCondition = !!input.condition.trim();
    const conditionValue = hasCondition ? condition.data?.value : true;
    const constraintValue = constraint.data?.value;
    const loading = condition.isFetching || constraint.isFetching;

    let tone: "ok" | "bad" | "idle" = "idle";
    let title = "Заполните значения";
    let text = "Подставьте значения переменных правила.";
    if (!rule || !input.constraint.trim()) {
        title = "Нет ограничения";
        text = "Задайте, что должно выполняться.";
    } else if (errors.length > 0) {
        tone = "bad";
        title = "Формула с ошибкой";
        text = errors.join(" ");
    } else if (runtime) {
        title = "Не удалось вычислить";
        text = runtime;
    } else if (conditionValue === false) {
        tone = "ok";
        title = "Правило не применяется";
        text = "Условие не выполнено, ограничения нет.";
    } else if (conditionValue === true && constraintValue === true) {
        tone = "ok";
        title = "Правило выполнено";
        text = "Заявление проходит это правило.";
    } else if (conditionValue === true && constraintValue === false) {
        tone = "bad";
        title = "Правило нарушено";
        text = rule.message || "Заявление не проходит это правило.";
    }

    return (
        <section aria-label="Проверка на примере" className="flex flex-col gap-3 border bg-card p-4">
            <div className="flex items-baseline justify-between gap-2">
                <h3 className="text-sm font-semibold">Проверка на примере</h3>
                <span className="text-xs text-muted-foreground">поля — только переменные этого правила</span>
            </div>
            {used.length > 0 && (
            <div className="grid grid-cols-3 gap-3">
            {used.map((name) => {
                const variable = variables.find((v) => v.name === name);
                const id = `sandbox-${name}`;
                return (
                    <div key={name} className="flex flex-col gap-1.5">
                        <Label htmlFor={id} className="flex flex-col items-start gap-0.5 text-xs font-normal">
                            <span className="font-medium text-zinc-800">{variable?.label ?? name}</span>
                            <span className="font-mono text-[11px] text-muted-foreground">[{name}]</span>
                        </Label>
                        <VariableInput
                            id={id}
                            variable={variable}
                            value={values[name]}
                            onChange={(v) => setValues({ ...values, [name]: v })}
                            entries={variable?.dictionaryCode ? entries[variable.dictionaryCode] : undefined}
                        />
                        {!variable && variables.length > 0 && <span className="text-xs text-destructive">Такой переменной нет в каталоге этой версии</span>}
                    </div>
                );
            })}
            </div>
            )}
            <div
                data-testid="sandbox-result"
                aria-live="polite"
                className={cn(
                    "flex flex-col gap-1.5  border px-3.5 py-3",
                    tone === "ok" && "border-green-200 bg-green-50 text-green-800",
                    tone === "bad" && "border-amber-200 bg-amber-50 text-amber-900",
                    tone === "idle" && "bg-zinc-50 text-zinc-700",
                    loading && "opacity-70",
                )}
            >
                <span className="text-sm font-semibold">{title}</span>
                <span className="text-[13px]">{text}</span>
                {errors.length === 0 && !runtime && constraintValue !== undefined && (
                    <span className="font-mono text-[11px] opacity-80">
                        условие = {String(hasCondition ? (conditionValue ?? "—") : "нет")} · ограничение = {String(constraintValue ?? "—")}
                    </span>
                )}
                <FormulaInputs
                    label="Коэффициенты из НСИ"
                    inputs={[...(condition.data?.inputs ?? []), ...(constraint.data?.inputs ?? [])].filter(
                        (i, n, all) => i.name.startsWith("lookup(") && all.findIndex((x) => x.name === i.name) === n,
                    )}
                />
            </div>
            <p className="text-xs text-muted-foreground">
                Переменные характеристик берутся из сохранённой версии: после добавления вида имущества сохраните черновик. Версию нельзя опубликовать, пока хоть одна формула не проходит проверку.
            </p>
        </section>
    );
}
