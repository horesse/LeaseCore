import * as React from "react";
import { useQueries } from "@tanstack/react-query";
import { Plus } from "lucide-react";
import { get } from "@/api/client";
import type { DictionaryEntry, LookupTable, Variable, VariableCatalog } from "@/api/types";
import { Button } from "@/components/ui/button";
import { Popover, PopoverContent, PopoverTrigger } from "@/components/ui/popover";
import { SearchInput } from "@/components/common/search-input";
import { Textarea } from "@/components/ui/textarea";
import { formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";
import {
    functionHints,
    functionLabels,
    groupChip,
    groupLabels,
    groupNotes,
    groupOrder,
    numberLabel,
    operatorLabel,
    searchVariables,
    tokenize,
    usedVariables,
} from "./formula";

/** Entry names of the dictionaries behind dictionary variables: code → name, per dictionary. */
export function useEntryNames(dictionaryCodes: (string | null | undefined)[]): Record<string, Record<string, string>> {
    const codes = [...new Set(dictionaryCodes.filter((c): c is string => !!c))].sort();
    const results = useQueries({
        queries: codes.map((code) => ({
            queryKey: ["dictionaries", code, "entries", "all"],
            queryFn: () => get<DictionaryEntry[]>(`/api/dictionaries/${encodeURIComponent(code)}/entries`),
            staleTime: 5 * 60_000,
        })),
    });
    return Object.fromEntries(codes.map((code, i) => [code, Object.fromEntries((results[i].data ?? []).map((e) => [e.code, e.name]))]));
}

export function VariableChip({ variable, name, selected, onClick }: { variable?: Variable; name: string; selected?: boolean; onClick?: () => void }) {
    const tone = variable ? groupChip[variable.group] : groupChip.Unknown;
    const title = variable ? `${variable.label}\n${variable.source}\n[${variable.name}]` : `Переменной [${name}] нет в этой версии`;
    const className = cn(
        "mx-0.5 inline-flex h-6 items-center rounded-md border px-1.5 align-middle font-sans text-[13px] font-medium whitespace-nowrap",
        tone,
        selected && "ring-2 ring-zinc-400",
        onClick && "cursor-pointer hover:brightness-95",
    );
    return onClick ? (
        <button type="button" title={title} className={className} onClick={onClick}>
            {variable?.label ?? name}
        </button>
    ) : (
        <span title={title} className={className}>
            {variable?.label ?? name}
        </span>
    );
}

function TableChip({ table, code, onClick }: { table?: LookupTable; code: string; onClick?: () => void }) {
    const className = cn(
        "mx-0.5 inline-flex h-6 items-center rounded-md border px-1.5 align-middle font-sans text-[13px] font-medium whitespace-nowrap",
        table ? groupChip.Table : groupChip.Unknown,
        onClick && "cursor-pointer hover:brightness-95",
    );
    const title = table ? `Таблица «${table.name}» из НСИ, код ${code}` : `Таблицы «${code}» нет`;
    return onClick ? (
        <button type="button" title={title} className={className} onClick={onClick}>
            {table?.name ?? code}
        </button>
    ) : (
        <span title={title} className={className}>
            {table?.name ?? code}
        </span>
    );
}

export type Selection = { kind: "variable"; name: string } | { kind: "table"; code: string };

/**
 * A formula in words (вне ТЗ): variables and tables as named chips, functions and operators in Russian, dictionary
 * codes as entry names. The code itself stays the source of truth and is shown on demand.
 */
export function FormulaText({
    expression,
    catalog,
    className,
    selected,
    onSelect,
}: {
    expression: string | null | undefined;
    catalog?: VariableCatalog;
    className?: string;
    selected?: Selection | null;
    onSelect?: (selection: Selection) => void;
}) {
    const tokens = tokenize(expression ?? "");
    const byName = new Map((catalog?.variables ?? []).map((v) => [v.name, v]));
    const tables = new Map((catalog?.tables ?? []).map((t) => [t.code, t]));
    const names = useEntryNames(usedVariables(expression).map((n) => byName.get(n)?.dictionaryCode));

    if (!expression?.trim()) return <span className="text-[13px] text-muted-foreground">Формула не задана</span>;

    return (
        <span className={cn("font-mono text-[13px] leading-8 text-zinc-700", className)}>
            {tokens.map((t, i) => {
                switch (t.kind) {
                    case "variable":
                        return (
                            <VariableChip
                                key={i}
                                name={t.name}
                                variable={byName.get(t.name)}
                                selected={selected?.kind === "variable" && selected.name === t.name}
                                onClick={onSelect && (() => onSelect({ kind: "variable", name: t.name }))}
                            />
                        );
                    case "table":
                        return <TableChip key={i} code={t.code} table={tables.get(t.code)} onClick={onSelect && (() => onSelect({ kind: "table", code: t.code }))} />;
                    case "function":
                        return (
                            <span key={i} className="text-muted-foreground" title={functionHints[t.name]}>
                                {functionLabels[t.name] ?? t.name}
                            </span>
                        );
                    case "string": {
                        const dictionary = t.variable ? byName.get(t.variable)?.dictionaryCode : null;
                        const label = dictionary ? names[dictionary]?.[t.value] : undefined;
                        return (
                            <span key={i} title={label ? `код ${t.value}` : undefined} className="rounded bg-zinc-100 px-1 font-sans text-foreground">
                                {label ?? `«${t.value}»`}
                            </span>
                        );
                    }
                    case "number":
                        return (
                            <span key={i} className="text-foreground">
                                {numberLabel(t.value)}
                            </span>
                        );
                    case "operator":
                        return (
                            <span key={i} className="px-0.5 text-foreground">
                                {operatorLabel(t.value)}
                            </span>
                        );
                    case "punctuation":
                        return (
                            <span key={i} className="text-muted-foreground">
                                {t.value === "," ? "; " : t.value}
                            </span>
                        );
                    case "space":
                        return " ";
                    default:
                        return <span key={i}>{t.value}</span>;
                }
            })}
        </span>
    );
}

/** The variable panel: grouped by where the value comes from, searchable by name, code or source. */
export function VariableList({
    catalog,
    selected,
    onSelect,
    onInsert,
    className,
}: {
    catalog?: VariableCatalog;
    selected?: Selection | null;
    onSelect?: (selection: Selection) => void;
    onInsert?: (text: string) => void;
    className?: string;
}) {
    const [term, setTerm] = React.useState("");
    const found = searchVariables(catalog?.variables ?? [], catalog?.tables ?? [], term);
    const pick = (selection: Selection, text: string) => {
        onSelect?.(selection);
        onInsert?.(text);
    };
    return (
        <div className={cn("flex min-h-0 flex-col gap-2", className)}>
            <SearchInput aria-label="Поиск переменной" placeholder="Название, код или источник" value={term} onChange={(e) => setTerm(e.target.value)} />
            <div className="flex min-h-0 flex-col gap-2 overflow-auto">
                {groupOrder.map((group) => {
                    const rows =
                        group === "Table"
                            ? found.tables.map((t) => ({
                                  key: t.code,
                                  label: t.name,
                                  hint: `${t.keys.length} знач.`,
                                  active: selected?.kind === "table" && selected.code === t.code,
                                  pick: () => pick({ kind: "table", code: t.code }, `lookup('${t.code}', )`),
                              }))
                            : found.variables
                                  .filter((v) => v.group === group)
                                  .map((v) => ({
                                      key: v.name,
                                      label: v.label,
                                      hint: typeLabel(v),
                                      active: selected?.kind === "variable" && selected.name === v.name,
                                      pick: () => pick({ kind: "variable", name: v.name }, `[${v.name}]`),
                                  }));
                    if (rows.length === 0) return null;
                    return (
                        <div key={group} role="group" aria-label={groupLabels[group]} className="flex flex-col gap-px">
                            <div className="flex items-center gap-2 px-2 pt-1 pb-1">
                                <span className={cn("size-2.5 rounded-sm border", groupChip[group])} aria-hidden />
                                <span className="text-xs font-semibold text-zinc-800">{groupLabels[group]}</span>
                                <span className="truncate text-xs text-muted-foreground">{groupNotes[group]}</span>
                            </div>
                            {rows.map((r) => (
                                <button
                                    key={r.key}
                                    type="button"
                                    onClick={r.pick}
                                    className={cn(
                                        "flex h-8 items-center justify-between gap-2 rounded-md px-2 text-left text-[13px] hover:bg-zinc-100",
                                        r.active && "bg-zinc-100 ring-1 ring-zinc-300",
                                    )}
                                >
                                    <span className="truncate">{r.label}</span>
                                    <span className="shrink-0 text-xs text-muted-foreground">{r.hint}</span>
                                </button>
                            ))}
                        </div>
                    );
                })}
                {found.variables.length === 0 && found.tables.length === 0 && <p className="px-2 text-[13px] text-muted-foreground">Ничего не нашлось</p>}
            </div>
        </div>
    );
}

function typeLabel(v: Variable): string {
    if (v.dictionaryCode) return "справочник";
    return { Decimal: "число", Boolean: "да / нет", String: "текст", Date: "дата" }[v.type];
}

/** «Откуда берётся» card of the selected variable or table. */
export function VariableDetails({ catalog, selection }: { catalog?: VariableCatalog; selection: Selection | null }) {
    const variable = selection?.kind === "variable" ? catalog?.variables.find((v) => v.name === selection.name) : undefined;
    const table = selection?.kind === "table" ? catalog?.tables.find((t) => t.code === selection.code) : undefined;
    const names = useEntryNames([variable?.dictionaryCode, table?.code]);

    if (!selection) {
        return <p className="rounded-lg border border-dashed px-3 py-2.5 text-[13px] text-muted-foreground">Нажмите на переменную в формуле или в списке: здесь будет видно, откуда берётся её значение.</p>;
    }
    if (!variable && !table) {
        return <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2.5 text-[13px] text-red-800">Этой переменной нет в версии: проверьте виды имущества и дополнительные поля.</p>;
    }
    const sample = variable?.dictionaryCode
        ? Object.entries(names[variable.dictionaryCode] ?? {})
              .slice(0, 3)
              .map(([code, name]) => `${code} (${name})`)
              .join(", ")
        : null;
    return (
        <div aria-label="Откуда берётся" className="flex flex-col gap-2 rounded-lg border bg-zinc-50 px-3 py-2.5">
            <div className="flex items-center justify-between gap-2">
                {variable ? <VariableChip variable={variable} name={variable.name} /> : <TableChip table={table} code={table!.code} />}
                <span className="text-xs text-muted-foreground">{variable ? typeLabel(variable) : "таблица"}</span>
            </div>
            <dl className="grid grid-cols-[64px_minmax(0,1fr)] gap-x-2 gap-y-1 text-xs">
                <dt className="text-muted-foreground">Откуда</dt>
                <dd className="text-zinc-800">{variable ? variable.source : `НСИ › Справочники › «${table!.name}»: коэффициент по коду значения`}</dd>
                {sample && (
                    <>
                        <dt className="text-muted-foreground">Коды</dt>
                        <dd className="text-zinc-800">{sample}</dd>
                    </>
                )}
                {table && (
                    <>
                        <dt className="text-muted-foreground">Значения</dt>
                        <dd className="text-zinc-800">
                            {Object.entries(table.rows)
                                .slice(0, 6)
                                .map(([key, value]) => `${names[table.code]?.[key] ?? key} ${formatNumber(value)}`)
                                .join(" · ") || "пока нет"}
                        </dd>
                    </>
                )}
                <dt className="text-muted-foreground">Код</dt>
                <dd className="font-mono break-all text-zinc-600">{variable ? `[${variable.name}]` : `lookup('${table!.code}', …)`}</dd>
            </dl>
        </div>
    );
}

export interface FormulaEditorHandle {
    insert: (text: string) => void;
}

/**
 * FRM-1 formula field (вне ТЗ: redesigned). «Названия» shows the formula in words; «Код» is the NCalc text, where
 * «[» suggests variables by name or code. Variables and functions are also inserted from the toolbar.
 */
export const FormulaEditor = React.forwardRef<
    FormulaEditorHandle,
    {
        id: string;
        label: string;
        value: string;
        onChange: (value: string) => void;
        catalog?: VariableCatalog;
        readOnly?: boolean;
        error?: string[];
        placeholder?: string;
        selected?: Selection | null;
        onSelect?: (selection: Selection) => void;
        /** Shown under the formula when it has no errors, e.g. the check result. */
        ok?: React.ReactNode;
    }
>(function FormulaEditor({ id, label, value, onChange, catalog, readOnly, error, placeholder, selected, onSelect, ok }, ref) {
    const textarea = React.useRef<HTMLTextAreaElement>(null);
    const [mode, setMode] = React.useState<"names" | "code">(value.trim() && !error ? "names" : "code");
    const [caret, setCaret] = React.useState(value.length);
    const [open, setOpen] = React.useState(false);
    const [active, setActive] = React.useState(0);
    const variables = catalog?.variables ?? [];

    const insertAt = (text: string, position: number, replaceFrom = position) => {
        const next = `${value.slice(0, replaceFrom)}${text}${value.slice(position)}`;
        onChange(next);
        setMode("code");
        const at = replaceFrom + text.length - (text.endsWith(", )") ? 2 : 0);
        requestAnimationFrame(() => {
            textarea.current?.focus();
            textarea.current?.setSelectionRange(at, at);
            setCaret(at);
        });
    };
    React.useImperativeHandle(ref, () => ({ insert: (text) => insertAt(text, caret) }));

    const before = value.slice(0, caret);
    const start = before.lastIndexOf("[");
    const token = start >= 0 && !before.slice(start).includes("]") ? before.slice(start + 1).toLowerCase() : null;
    const suggestions = token === null ? [] : variables.filter((v) => v.name.toLowerCase().includes(token) || v.label.toLowerCase().includes(token)).slice(0, 8);
    const showList = open && token !== null && suggestions.length > 0;
    const pickSuggestion = (v: Variable) => {
        const after = value.slice(caret);
        const end = after.startsWith("]") ? caret + 1 : caret;
        const next = `${value.slice(0, start)}[${v.name}]${value.slice(end)}`;
        onChange(next);
        setOpen(false);
        const at = start + v.name.length + 2;
        requestAnimationFrame(() => {
            textarea.current?.focus();
            textarea.current?.setSelectionRange(at, at);
            setCaret(at);
        });
    };

    const segment = (on: boolean) => cn("h-6 rounded px-2 text-xs", on ? "bg-background font-medium shadow-sm" : "text-muted-foreground hover:text-foreground");

    return (
        <div className={cn("flex flex-col rounded-lg border", error ? "border-destructive/60" : "focus-within:border-zinc-500")}>
            <div className="flex flex-wrap items-center gap-1.5 rounded-t-lg border-b bg-zinc-50 px-2 py-1.5">
                <label htmlFor={mode === "code" ? id : undefined} className="mr-1 text-[13px] font-medium">
                    {label}
                </label>
                {!readOnly && (
                    <>
                        <Popover>
                            <PopoverTrigger asChild>
                                <Button variant="outline" size="xs">
                                    <Plus />
                                    Переменная
                                </Button>
                            </PopoverTrigger>
                            <PopoverContent className="flex h-[420px] w-[360px] flex-col">
                                <VariableList catalog={catalog} onSelect={onSelect} onInsert={(text) => insertAt(text, caret)} />
                            </PopoverContent>
                        </Popover>
                        <Popover>
                            <PopoverTrigger asChild>
                                <Button variant="outline" size="xs">
                                    ƒ Функция
                                </Button>
                            </PopoverTrigger>
                            <PopoverContent className="w-[360px] p-1">
                                {Object.entries(functionHints).map(([name, hint]) => (
                                    <button
                                        key={name}
                                        type="button"
                                        onClick={() => insertAt(`${name}(`, caret)}
                                        className="flex w-full flex-col items-start gap-0.5 rounded-md px-2 py-1.5 text-left hover:bg-zinc-100"
                                    >
                                        <span className="text-[13px] font-medium">{functionLabels[name]}</span>
                                        <span className="font-mono text-[11px] text-muted-foreground">{hint}</span>
                                    </button>
                                ))}
                            </PopoverContent>
                        </Popover>
                    </>
                )}
                <div role="radiogroup" aria-label={`${label}: вид`} className="ml-auto flex gap-0.5 rounded-md bg-zinc-200/70 p-0.5">
                    <button type="button" role="radio" aria-checked={mode === "names"} className={segment(mode === "names")} onClick={() => setMode("names")}>
                        Названия
                    </button>
                    <button type="button" role="radio" aria-checked={mode === "code"} className={segment(mode === "code")} onClick={() => setMode("code")}>
                        Код
                    </button>
                </div>
            </div>
            {mode === "names" ? (
                <div
                    className={cn("min-h-12 px-3 py-2", !readOnly && "cursor-text")}
                    onDoubleClick={() => !readOnly && setMode("code")}
                    aria-label={`${label}: в названиях`}
                >
                    <FormulaText expression={value} catalog={catalog} selected={selected} onSelect={onSelect} />
                </div>
            ) : (
                <div className="relative">
                    <Textarea
                        ref={textarea}
                        id={id}
                        rows={Math.min(8, Math.max(2, value.split("\n").length))}
                        readOnly={readOnly}
                        placeholder={placeholder}
                        className="rounded-none border-0 font-mono text-[13px] shadow-none focus-visible:ring-0"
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
                                pickSuggestion(suggestions[active]);
                            } else if (e.key === "Escape") {
                                setOpen(false);
                            }
                        }}
                    />
                    {showList && (
                        <div role="listbox" aria-label="Переменные" className="absolute top-full left-2 z-20 mt-1 w-[460px] rounded-lg border bg-popover p-1 shadow-md">
                            {suggestions.map((v, i) => (
                                <div
                                    key={v.name}
                                    role="option"
                                    aria-selected={i === active}
                                    onMouseDown={(e) => {
                                        e.preventDefault();
                                        pickSuggestion(v);
                                    }}
                                    className={cn("flex h-9 cursor-pointer items-center justify-between gap-3 rounded-md px-2 text-[13px]", i === active && "bg-zinc-100")}
                                >
                                    <VariableChip variable={v} name={v.name} />
                                    <span className="truncate font-mono text-[11px] text-muted-foreground">[{v.name}]</span>
                                </div>
                            ))}
                            <div className="border-t px-2 pt-1.5 pb-0.5 text-[11px] text-muted-foreground">↑↓ выбрать · Enter вставить · Esc закрыть</div>
                        </div>
                    )}
                </div>
            )}
            {error ? (
                <p role="alert" className="rounded-b-lg border-t bg-red-50 px-3 py-1.5 text-xs text-destructive">
                    {error.join(" ")}
                </p>
            ) : (
                ok &&
                value.trim() && <div className="rounded-b-lg border-t bg-green-50 px-3 py-1.5 text-xs text-green-800">{ok}</div>
            )}
        </div>
    );
});
