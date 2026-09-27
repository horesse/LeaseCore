import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, Trash2 } from "lucide-react";
import { post } from "@/api/client";
import type { EligibilityRule, SandboxResult, Variable, VariableCatalog } from "@/api/types";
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

    return (
        <div className="grid grid-cols-[260px_minmax(0,1fr)_340px] gap-6">
            <div className="flex flex-col gap-2">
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
                                "flex flex-col items-start gap-0.5 rounded-lg border px-3 py-2 text-left",
                                i === selected ? "border-zinc-400 bg-zinc-50" : "hover:bg-zinc-50",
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
                <RuleEditor
                    key={selected}
                    rule={rule}
                    index={selected}
                    readOnly={readOnly}
                    problems={problems}
                    catalog={variables.data}
                    onChange={(r) => setRules(rules.map((x, i) => (i === selected ? r : x)))}
                    onRemove={() => {
                        setRules(rules.filter((_, i) => i !== selected));
                        setSelected(Math.max(0, selected - 1));
                    }}
                />
            ) : (
                <EmptyState title="Выберите или добавьте правило">Правило: «если условие, то должно выполняться ограничение», иначе заявление получает ошибку.</EmptyState>
            )}

            <Sandbox versionId={version.id} rule={rule} variables={variables.data?.variables ?? []} />
        </div>
    );
}

function RuleEditor({
    rule,
    index,
    readOnly,
    problems,
    catalog,
    onChange,
    onRemove,
}: {
    rule: EligibilityRule;
    index: number;
    readOnly: boolean;
    problems: Record<string, string[]>;
    catalog?: VariableCatalog;
    onChange: (rule: EligibilityRule) => void;
    onRemove: () => void;
}) {
    const error = (field: string) => problems[`rules[${index}].${field}`];
    const [selection, setSelection] = React.useState<Selection | null>(null);
    const [target, setTarget] = React.useState<"condition" | "constraint">("constraint");
    const condition = React.useRef<FormulaEditorHandle>(null);
    const constraint = React.useRef<FormulaEditorHandle>(null);
    return (
        <div className="flex flex-col gap-4">
            {/* Only the inputs are disabled on a published version: the formulas stay switchable between names and code. */}
            <fieldset disabled={readOnly} className="grid grid-cols-[1fr_200px] gap-4">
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
                ref={condition}
                id="rule-condition"
                label="Если (условие; пусто: правило действует всегда)"
                value={rule.condition ?? ""}
                onChange={(value) => {
                    setTarget("condition");
                    onChange({ ...rule, condition: value });
                }}
                catalog={catalog}
                readOnly={readOnly}
                error={error("condition")}
                selected={selection}
                onSelect={setSelection}
            />
            <FormulaEditor
                ref={constraint}
                id="rule-constraint"
                label="То должно выполняться (ограничение)"
                value={rule.constraint}
                onChange={(value) => {
                    setTarget("constraint");
                    onChange({ ...rule, constraint: value });
                }}
                catalog={catalog}
                readOnly={readOnly}
                error={error("constraint")}
                selected={selection}
                onSelect={setSelection}
            />
            <fieldset disabled={readOnly} className="flex flex-col gap-2">
                <Label htmlFor="rule-message">Текст ошибки для менеджера</Label>
                <Input id="rule-message" value={rule.message} onChange={(e) => onChange({ ...rule, message: e.target.value })} />
                {error("message") && <p className="text-xs text-destructive">{error("message")!.join(" ")}</p>}
            </fieldset>
            <div className="grid grid-cols-2 gap-4">
                <VariableDetails catalog={catalog} selection={selection} />
                <VariableList
                    className="max-h-72"
                    catalog={catalog}
                    selected={selection}
                    onSelect={setSelection}
                    onInsert={readOnly ? undefined : (text) => (target === "condition" ? condition : constraint).current?.insert(text)}
                />
            </div>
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

function useFormula(versionId: number, expression: string | null | undefined, values: Record<string, unknown>) {
    return useQuery({
        queryKey: ["sandbox", versionId, expression, values],
        queryFn: () => post<SandboxResult>(`/api/product-versions/${versionId}/sandbox`, { expression, resultType: "Boolean", values }),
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
        <aside aria-label="Песочница" className="flex flex-col gap-4 rounded-xl border bg-zinc-50/60 p-4">
            <div className="flex flex-col gap-0.5">
                <h2 className="text-[15px] font-semibold">Песочница</h2>
                <span className="text-xs text-muted-foreground">Подставьте значения и проверьте правило</span>
            </div>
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
            <div
                data-testid="sandbox-result"
                aria-live="polite"
                className={cn(
                    "flex flex-col gap-1.5 rounded-lg border px-3.5 py-3",
                    tone === "ok" && "border-green-200 bg-green-50 text-green-800",
                    tone === "bad" && "border-orange-200 bg-orange-50 text-orange-900",
                    tone === "idle" && "bg-background text-zinc-700",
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
        </aside>
    );
}
