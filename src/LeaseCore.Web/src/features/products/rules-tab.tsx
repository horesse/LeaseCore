import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, Trash2 } from "lucide-react";
import { post } from "@/api/client";
import type { EligibilityRule, LookupTable, SandboxResult, Variable } from "@/api/types";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { FormulaInputs } from "@/components/common/formula-trace";
import { NumberInput } from "@/components/common/number-input";
import { cn } from "@/lib/utils";
import { useDebounced } from "@/lib/use-debounced";
import { useVariables, variablesOf } from "./api";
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
                    variables={variables.data?.variables ?? []}
                    functions={variables.data?.functions ?? []}
                    tables={variables.data?.tables ?? []}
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
    variables,
    functions,
    tables,
    onChange,
    onRemove,
}: {
    rule: EligibilityRule;
    index: number;
    readOnly: boolean;
    problems: Record<string, string[]>;
    variables: Variable[];
    functions: string[];
    tables: LookupTable[];
    onChange: (rule: EligibilityRule) => void;
    onRemove: () => void;
}) {
    const error = (field: string) => problems[`rules[${index}].${field}`];
    return (
        <fieldset disabled={readOnly} className="flex flex-col gap-4">
            <div className="grid grid-cols-[1fr_200px] gap-4">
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
            </div>
            <FormulaInput
                id="rule-condition"
                label="Если"
                note="(условие, Boolean; пусто: всегда)"
                value={rule.condition ?? ""}
                onChange={(condition) => onChange({ ...rule, condition })}
                variables={variables}
                error={error("condition")}
            />
            <FormulaInput
                id="rule-constraint"
                label="То должно выполняться"
                note="(ограничение, Boolean)"
                value={rule.constraint}
                onChange={(constraint) => onChange({ ...rule, constraint })}
                variables={variables}
                error={error("constraint")}
            />
            <div className="flex flex-col gap-2">
                <Label htmlFor="rule-message">Текст ошибки для менеджера</Label>
                <Input id="rule-message" value={rule.message} onChange={(e) => onChange({ ...rule, message: e.target.value })} />
                {error("message") && <p className="text-xs text-destructive">{error("message")!.join(" ")}</p>}
            </div>
            <div className="flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground">
                Функции:
                {functions.map((f) => (
                    <span key={f} className="rounded border px-1.5 py-0.5 font-mono text-zinc-700">
                        {f}
                    </span>
                ))}
            </div>
            {tables.length > 0 && (
                <div className="flex flex-wrap items-center gap-1.5 text-xs text-muted-foreground" aria-label="Таблицы НСИ">
                    Таблицы НСИ:
                    {tables.map((t) => (
                        <span key={t.code} title={`${t.name}. Ключи: ${t.keys.join(", ") || "нет"}`} className="rounded border px-1.5 py-0.5 font-mono text-zinc-700">
                            lookup('{t.code}', …)
                        </span>
                    ))}
                </div>
            )}
            {!readOnly && (
                <div>
                    <Button variant="ghost" size="sm" className="text-destructive" onClick={onRemove}>
                        <Trash2 />
                        Удалить правило
                    </Button>
                </div>
            )}
        </fieldset>
    );
}

/** A formula field that suggests variables after «[» (↑↓ choose, Enter insert, Esc close). */
function FormulaInput({
    id,
    label,
    note,
    value,
    onChange,
    variables,
    error,
}: {
    id: string;
    label: string;
    note: string;
    value: string;
    onChange: (value: string) => void;
    variables: Variable[];
    error?: string[];
}) {
    const ref = React.useRef<HTMLTextAreaElement>(null);
    const [open, setOpen] = React.useState(false);
    const [active, setActive] = React.useState(0);
    const [caret, setCaret] = React.useState(0);

    const before = value.slice(0, caret);
    const start = before.lastIndexOf("[");
    const token = start >= 0 && !before.slice(start).includes("]") ? before.slice(start + 1) : null;
    const suggestions = token === null ? [] : variables.filter((v) => v.name.toLowerCase().includes(token.toLowerCase())).slice(0, 8);
    const showList = open && token !== null && suggestions.length > 0;

    const insert = (variable: Variable) => {
        const after = value.slice(caret);
        const rest = after.startsWith("]") ? after.slice(1) : after;
        const next = `${value.slice(0, start)}[${variable.name}]${rest}`;
        onChange(next);
        setOpen(false);
        const position = start + variable.name.length + 2;
        requestAnimationFrame(() => {
            ref.current?.focus();
            ref.current?.setSelectionRange(position, position);
            setCaret(position);
        });
    };

    return (
        <div className="relative flex flex-col gap-2">
            <Label htmlFor={id}>
                {label} <span className="font-normal text-muted-foreground">{note}</span>
            </Label>
            <Textarea
                ref={ref}
                id={id}
                rows={2}
                className="font-mono text-[13px]"
                value={value}
                aria-invalid={!!error}
                onChange={(e) => {
                    onChange(e.target.value);
                    setCaret(e.target.selectionStart);
                    setOpen(true);
                    setActive(0);
                }}
                onSelect={(e) => setCaret(e.currentTarget.selectionStart)}
                onBlur={() => setTimeout(() => setOpen(false), 150)}
                onKeyDown={(e) => {
                    if (!showList) return;
                    if (e.key === "ArrowDown") {
                        e.preventDefault();
                        setActive((active + 1) % suggestions.length);
                    } else if (e.key === "ArrowUp") {
                        e.preventDefault();
                        setActive((active - 1 + suggestions.length) % suggestions.length);
                    } else if (e.key === "Enter" || e.key === "Tab") {
                        e.preventDefault();
                        insert(suggestions[active]);
                    } else if (e.key === "Escape") {
                        setOpen(false);
                    }
                }}
            />
            {showList && (
                <div role="listbox" aria-label="Переменные" className="absolute top-full z-10 mt-1 w-[440px] rounded-lg border bg-popover p-1 shadow-md">
                    {suggestions.map((v, i) => (
                        <div
                            key={v.name}
                            role="option"
                            aria-selected={i === active}
                            onMouseDown={(e) => {
                                e.preventDefault();
                                insert(v);
                            }}
                            className={cn("flex h-8 cursor-pointer items-center justify-between rounded-md px-2 text-[13px]", i === active && "bg-zinc-100")}
                        >
                            <span className="font-mono">[{v.name}]</span>
                            <span className="truncate pl-3 text-xs text-muted-foreground">
                                {v.description} · {v.type}
                            </span>
                        </div>
                    ))}
                    <div className="border-t px-2 pt-1.5 pb-0.5 text-[11px] text-muted-foreground">↑↓ выбрать · Enter вставить · Esc закрыть</div>
                </div>
            )}
            {error && <p className="text-xs text-destructive">{error.join(" ")}</p>}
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
                const label = `[${name}]${variable ? ` · ${variable.description}` : ""}`;
                return (
                    <div key={name} className="flex flex-col gap-1.5">
                        <Label htmlFor={id} className="font-mono text-xs font-normal">
                            {label}
                        </Label>
                        {variable?.type === "Boolean" ? (
                            <label className="flex items-center gap-2 text-sm">
                                <Checkbox id={id} checked={values[name] === true} onCheckedChange={(v) => setValues({ ...values, [name]: v === true })} />
                                да
                            </label>
                        ) : variable?.type === "Date" ? (
                            <DateInput id={id} value={(values[name] as string) ?? null} onValueChange={(v) => setValues({ ...values, [name]: v })} />
                        ) : variable?.type === "String" ? (
                            <Input id={id} value={(values[name] as string) ?? ""} onChange={(e) => setValues({ ...values, [name]: e.target.value || null })} />
                        ) : (
                            <NumberInput id={id} value={(values[name] as number) ?? null} onValueChange={(v) => setValues({ ...values, [name]: v })} />
                        )}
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
