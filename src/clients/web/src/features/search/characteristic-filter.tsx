import * as React from "react";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { formatDate, parseNumber } from "@/lib/format";
import { useEntries } from "@/features/reference/api";
import type { CharacteristicFilter, FilterOperator, SearchableCharacteristic } from "@/api/generated/model";
import { operatorLabels } from "./api";

const isNumber = (c: SearchableCharacteristic) => c.type === "Integer" || c.type === "Decimal" || c.type === "Money";
const isDictionary = (c: SearchableCharacteristic) => c.type === "Dictionary" || c.type === "MultiDictionary";

/** «Цвет в списке: green, red» for the chip over the register. */
export function describeFilter(f: CharacteristicFilter, characteristics: SearchableCharacteristic[] | undefined): string {
    const c = characteristics?.find((x) => x.code === f.code);
    const name = c?.name ?? f.code;
    const show = (v: string | null | undefined) => (v == null ? "…" : c?.type === "Date" ? formatDate(v) : c?.type === "Boolean" ? (v === "true" ? "да" : "нет") : v);
    switch (f.operator) {
        case "Range":
            return `${name}: ${f.from != null ? `от ${show(f.from)}` : ""}${f.from != null && f.to != null ? " " : ""}${f.to != null ? `до ${show(f.to)}` : ""}${c?.unit ? ` ${c.unit}` : ""}`;
        case "In":
            return `${name} в списке: ${(f.values ?? []).join(", ")}`;
        case "Contains":
            return `${name} содержит «${f.value}»`;
        default:
            return `${name} = ${show(f.value)}${c?.unit && isNumber(c) ? ` ${c.unit}` : ""}`;
    }
}

/** SRC-2: picks a characteristic, an operator its type allows and the value(s). */
export function CharacteristicFilterDialog({
    open,
    characteristics,
    onClose,
    onAdd,
}: {
    open: boolean;
    characteristics: SearchableCharacteristic[];
    onClose: () => void;
    onAdd: (filter: CharacteristicFilter) => void;
}) {
    const [code, setCode] = React.useState("");
    const [operator, setOperator] = React.useState<FilterOperator>("Equals");
    const [value, setValue] = React.useState("");
    const [from, setFrom] = React.useState("");
    const [to, setTo] = React.useState("");
    const [values, setValues] = React.useState<string[]>([]);
    const characteristic = characteristics.find((c) => c.code === code);
    const entries = useEntries(characteristic && isDictionary(characteristic) ? (characteristic.dictionaryCode ?? undefined) : undefined);

    React.useEffect(() => {
        if (!open) {
            setCode("");
            setValue("");
            setFrom("");
            setTo("");
            setValues([]);
        }
    }, [open]);

    React.useEffect(() => {
        setOperator(characteristic?.operators[0] ?? "Equals");
        setValue(characteristic?.type === "Boolean" ? "true" : "");
        setValues([]);
    }, [code]);

    const normalize = (text: string) => {
        if (!characteristic || !isNumber(characteristic)) return text.trim();
        const n = parseNumber(text);
        return n === null ? "" : String(n);
    };

    const build = (): CharacteristicFilter | null => {
        if (!characteristic) return null;
        if (operator === "Range") {
            const f = normalize(from);
            const t = normalize(to);
            return f || t ? { code, operator, from: f || undefined, to: t || undefined } : null;
        }
        if (operator === "In") {
            const list = isDictionary(characteristic)
                ? values
                : value
                      .split(/[;\n]|,(?!\d)/)
                      .map(normalize)
                      .filter(Boolean);
            return list.length ? { code, operator, values: list } : null;
        }
        const v = normalize(value);
        return v ? { code, operator, value: v } : null;
    };
    const filter = build();

    const dateInput = (label: string, v: string, set: (v: string) => void) => (
        <Field label={label}>
            <DateInput aria-label={label} value={v || undefined} onValueChange={(x) => set(x ?? "")} />
        </Field>
    );

    return (
        <Dialog open={open} onOpenChange={(o) => !o && onClose()}>
            <DialogContent className="max-w-lg" aria-describedby={undefined}>
                <DialogHeader>
                    <DialogTitle>Фильтр по характеристике</DialogTitle>
                </DialogHeader>
                <div className="flex flex-col gap-4">
                    <Field label="Характеристика" htmlFor="filter-characteristic">
                        <NativeSelect id="filter-characteristic" value={code} onChange={(e) => setCode(e.target.value)}>
                            <option value="">Выберите</option>
                            {characteristics.map((c) => (
                                <option key={c.code} value={c.code}>
                                    {c.name} ({c.code})
                                </option>
                            ))}
                        </NativeSelect>
                    </Field>
                    {characteristic && (
                        <Field label="Условие" htmlFor="filter-operator">
                            <NativeSelect id="filter-operator" value={operator} onChange={(e) => setOperator(e.target.value as FilterOperator)}>
                                {characteristic.operators.map((o) => (
                                    <option key={o} value={o}>
                                        {operatorLabels[o]}
                                    </option>
                                ))}
                            </NativeSelect>
                        </Field>
                    )}
                    {characteristic && operator === "Range" && (
                        <div className="grid grid-cols-2 gap-3">
                            {characteristic.type === "Date" ? (
                                <>
                                    {dateInput("От", from, setFrom)}
                                    {dateInput("До", to, setTo)}
                                </>
                            ) : (
                                <>
                                    <Field label={`От${characteristic.unit ? `, ${characteristic.unit}` : ""}`} htmlFor="filter-from">
                                        <Input id="filter-from" inputMode="decimal" value={from} onChange={(e) => setFrom(e.target.value)} />
                                    </Field>
                                    <Field label={`До${characteristic.unit ? `, ${characteristic.unit}` : ""}`} htmlFor="filter-to">
                                        <Input id="filter-to" inputMode="decimal" value={to} onChange={(e) => setTo(e.target.value)} />
                                    </Field>
                                </>
                            )}
                        </div>
                    )}
                    {characteristic && operator !== "Range" && isDictionary(characteristic) && (
                        operator === "In" ? (
                            <div className="flex max-h-60 flex-col gap-1.5 overflow-auto rounded-lg border p-3" role="group" aria-label="Значения">
                                {(entries.data ?? []).map((e) => (
                                    <label key={e.code} className="flex items-center gap-2 text-sm">
                                        <Checkbox
                                            checked={values.includes(e.code)}
                                            onCheckedChange={(v) => setValues(v === true ? [...values, e.code] : values.filter((x) => x !== e.code))}
                                        />
                                        {e.name} <span className="font-mono text-xs text-muted-foreground">{e.code}</span>
                                    </label>
                                ))}
                            </div>
                        ) : (
                            <Field label="Значение" htmlFor="filter-value">
                                <NativeSelect id="filter-value" value={value} onChange={(e) => setValue(e.target.value)}>
                                    <option value="">Выберите</option>
                                    {(entries.data ?? []).map((e) => (
                                        <option key={e.code} value={e.code}>
                                            {e.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </Field>
                        )
                    )}
                    {characteristic && operator !== "Range" && characteristic.type === "Boolean" && (
                        <Field label="Значение" htmlFor="filter-value">
                            <NativeSelect id="filter-value" value={value} onChange={(e) => setValue(e.target.value)}>
                                <option value="true">Да</option>
                                <option value="false">Нет</option>
                            </NativeSelect>
                        </Field>
                    )}
                    {characteristic && operator !== "Range" && characteristic.type === "Date" && dateInput("Значение", value, setValue)}
                    {characteristic && operator !== "Range" && !isDictionary(characteristic) && characteristic.type !== "Boolean" && characteristic.type !== "Date" && (
                        <Field label="Значение" htmlFor="filter-value" hint={operator === "In" ? "Несколько значений через точку с запятой." : undefined}>
                            <Input id="filter-value" value={value} inputMode={isNumber(characteristic) ? "decimal" : undefined} onChange={(e) => setValue(e.target.value)} />
                        </Field>
                    )}
                </div>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button disabled={!filter} onClick={() => filter && onAdd(filter)}>
                        Добавить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
