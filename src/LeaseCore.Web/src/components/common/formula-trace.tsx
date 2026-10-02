import type { FormulaTrace } from "@/api/generated/model";
import { formatDate, formatNumber } from "@/lib/format";

/** FRM-9: invariant text of a formula input as the user reads it. */
export function traceValue(value: string | null): string {
    if (value === null) return "пусто";
    if (value === "true") return "да";
    if (value === "false") return "нет";
    if (/^\d{4}-\d{2}-\d{2}$/.test(value)) return formatDate(value);
    if (/^-?\d+(\.\d+)?$/.test(value)) return formatNumber(Number(value));
    return `«${value}»`;
}

/** FRM-9: the variables, index values and table rows a formula read, e.g. «[item.chr.age] = 3». */
export function FormulaInputs({ inputs, label = "Переменные формулы" }: { inputs: FormulaTrace[] | null | undefined; label?: string }) {
    if (!inputs || inputs.length === 0) return null;
    return (
        <ul aria-label={label} className="flex flex-col gap-0.5 font-mono text-[11px]">
            {inputs.map((i) => (
                <li key={i.name} className="flex justify-between gap-2">
                    <span className="truncate">{i.name.startsWith("lookup(") ? i.name : `[${i.name}]`}</span>
                    <span className="shrink-0 tabular">{traceValue(i.value)}</span>
                </li>
            ))}
        </ul>
    );
}
