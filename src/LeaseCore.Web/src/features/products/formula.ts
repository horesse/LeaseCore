import type { LookupTableDto as LookupTable, VariableDto as Variable, VariableGroup } from "@/api/generated/model";

/** One piece of a formula as the editor shows it (вне ТЗ): variables and tables become named chips. */
export type FormulaToken =
    | { kind: "variable"; name: string }
    | { kind: "table"; code: string }
    | { kind: "function"; name: string }
    | { kind: "string"; value: string; variable: string | null }
    | { kind: "number"; value: string }
    | { kind: "operator"; value: string }
    | { kind: "punctuation"; value: string }
    | { kind: "space" }
    | { kind: "text"; value: string };

/** FRM-3 functions in words. */
export const functionLabels: Record<string, string> = {
    if: "если",
    in: "одно из",
    min: "меньшее",
    max: "большее",
    abs: "модуль",
    round: "округлить",
    year: "год",
    monthsBetween: "месяцев между",
    coalesce: "если пусто",
    lookup: "таблица",
};

/** What each function does, for the function menu. */
export const functionHints: Record<string, string> = {
    if: "if(условие, если да, если нет)",
    in: "in(значение, 'a', 'b', …): совпадает с одним из",
    min: "min(a, b): меньшее из двух",
    max: "max(a, b): большее из двух",
    abs: "abs(x): модуль числа",
    round: "round(x, 2): округление до знаков",
    year: "year(дата): год даты",
    monthsBetween: "monthsBetween(с, по): целых месяцев между датами",
    coalesce: "coalesce(x, 0): x, а если пусто — 0",
    lookup: "lookup('таблица', ключ): коэффициент из таблицы НСИ",
};

const operatorLabels: Record<string, string> = {
    "==": "=",
    "=": "=",
    "!=": "≠",
    "<>": "≠",
    ">=": "≥",
    "<=": "≤",
    "&&": "и",
    and: "и",
    "||": "или",
    or: "или",
    "!": "не",
    not: "не",
    "*": "×",
};

const wordOperators = new Set(["and", "or", "not"]);

/**
 * Splits an NCalc formula into tokens without evaluating it. A string after a variable (a comparison or `in`) keeps
 * that variable, so a dictionary code can be shown as the entry's name; the first string of `lookup(` is the table.
 */
export function tokenize(expression: string): FormulaToken[] {
    const tokens: FormulaToken[] = [];
    let lastVariable: string | null = null;
    let expectTable = false;
    let i = 0;
    while (i < expression.length) {
        const c = expression[i];
        const rest = expression.slice(i);
        if (/\s/.test(c)) {
            while (i < expression.length && /\s/.test(expression[i])) i++;
            tokens.push({ kind: "space" });
            continue;
        }
        if (c === "[") {
            const end = expression.indexOf("]", i);
            if (end < 0) {
                tokens.push({ kind: "text", value: rest });
                break;
            }
            const name = expression.slice(i + 1, end);
            tokens.push({ kind: "variable", name });
            lastVariable = name;
            i = end + 1;
            continue;
        }
        if (c === "'") {
            let end = i + 1;
            let value = "";
            while (end < expression.length) {
                if (expression[end] === "'" && expression[end + 1] === "'") {
                    value += "'";
                    end += 2;
                } else if (expression[end] === "'") {
                    break;
                } else {
                    value += expression[end++];
                }
            }
            if (expectTable) {
                tokens.push({ kind: "table", code: value });
                expectTable = false;
            } else {
                tokens.push({ kind: "string", value, variable: lastVariable });
            }
            i = end + 1;
            continue;
        }
        const number = /^\d+(\.\d+)?/.exec(rest);
        if (number) {
            tokens.push({ kind: "number", value: number[0] });
            i += number[0].length;
            continue;
        }
        const word = /^[A-Za-z_][A-Za-z0-9_]*/.exec(rest);
        if (word) {
            const name = word[0];
            const next = expression.slice(i + name.length).trimStart();
            if (next.startsWith("(")) {
                tokens.push({ kind: "function", name });
                expectTable = name.toLowerCase() === "lookup";
                if (name.toLowerCase() !== "in" && name.toLowerCase() !== "coalesce") lastVariable = null;
            } else if (wordOperators.has(name.toLowerCase())) {
                tokens.push({ kind: "operator", value: name.toLowerCase() });
            } else {
                tokens.push({ kind: "text", value: name });
            }
            i += name.length;
            continue;
        }
        const operator = /^(==|!=|<>|>=|<=|&&|\|\||[-+*/%<>=!])/.exec(rest);
        if (operator) {
            const value = operator[0];
            tokens.push({ kind: "operator", value });
            if (["&&", "||", "+", "-", "*", "/"].includes(value)) lastVariable = null;
            i += value.length;
            continue;
        }
        if (c === "(" || c === ")" || c === ",") {
            tokens.push({ kind: "punctuation", value: c });
            if (c === ")") lastVariable = null;
            i++;
            continue;
        }
        tokens.push({ kind: "text", value: c });
        i++;
    }
    return tokens;
}

export function operatorLabel(value: string): string {
    return operatorLabels[value] ?? value;
}

/** Numbers with a decimal comma, as the rest of the UI writes them. */
export function numberLabel(value: string): string {
    return value.replace(".", ",");
}

/** Variables a formula uses, in order of first use. */
export function usedVariables(expression: string | null | undefined): string[] {
    return [...new Set(tokenize(expression ?? "").flatMap((t) => (t.kind === "variable" ? [t.name] : [])))];
}

/** Tables a formula reads with lookup(). */
export function usedTables(expression: string | null | undefined): string[] {
    return [...new Set(tokenize(expression ?? "").flatMap((t) => (t.kind === "table" ? [t.code] : [])))];
}

export const groupLabels: Record<VariableGroup | "Table", string> = {
    Application: "Заявление",
    Item: "Предмет лизинга",
    Client: "Клиент",
    Product: "Этот продукт",
    Table: "Таблицы коэффициентов",
};

export const groupNotes: Record<VariableGroup | "Table", string> = {
    Application: "условия сделки и доп. поля",
    Item: "поля предмета и характеристики",
    Client: "карточка клиента",
    Product: "значения этой версии",
    Table: "из НСИ, по коду значения",
};

/** Chip colors per group: they differ in lightness too, not only in hue. */
export const groupChip: Record<VariableGroup | "Table" | "Unknown", string> = {
    Application: "border-blue-200 bg-blue-50 text-blue-800",
    Item: "border-violet-200 bg-violet-50 text-violet-800",
    Client: "border-emerald-200 bg-emerald-50 text-emerald-800",
    Product: "border-zinc-300 bg-zinc-100 text-zinc-800",
    Table: "border-orange-200 bg-orange-50 text-orange-800",
    Unknown: "border-red-300 bg-red-50 text-red-800",
};

export const groupOrder: (VariableGroup | "Table")[] = ["Application", "Item", "Client", "Product", "Table"];

/** Variables and tables that match a search by label, code or source. */
export function searchVariables(variables: Variable[], tables: LookupTable[], term: string) {
    const q = term.trim().toLowerCase();
    const match = (...parts: (string | null | undefined)[]) => !q || parts.some((p) => p?.toLowerCase().includes(q));
    return {
        variables: variables.filter((v) => match(v.label, v.name, v.source)),
        tables: tables.filter((t) => match(t.name, t.code)),
    };
}
