import type { VariableDto as Variable } from "@/api/generated/model";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { NumberInput } from "@/components/common/number-input";

/**
 * A sample value of one formula variable: a number, yes/no, a date, or a dictionary entry chosen by name (the formula
 * sees its code).
 */
export function VariableInput({
    id,
    variable,
    value,
    onChange,
    entries,
}: {
    id: string;
    variable?: Variable;
    value: unknown;
    onChange: (value: unknown) => void;
    /** Entry names by code, for a dictionary variable. */
    entries?: Record<string, string>;
}) {
    if (variable?.type === "Boolean") {
        return (
            <label className="flex h-9 items-center gap-2 text-sm">
                <Checkbox id={id} checked={value === true} onCheckedChange={(v) => onChange(v === true)} />
                да
            </label>
        );
    }
    if (variable?.type === "Date") {
        return <DateInput id={id} value={(value as string) ?? null} onValueChange={onChange} />;
    }
    if (variable?.type === "String" && variable.dictionaryCode && entries && Object.keys(entries).length > 0) {
        return (
            <NativeSelect id={id} value={(value as string) ?? ""} onChange={(e) => onChange(e.target.value || null)}>
                <option value="">не выбрано</option>
                {Object.entries(entries).map(([code, name]) => (
                    <option key={code} value={code}>
                        {name}
                    </option>
                ))}
            </NativeSelect>
        );
    }
    if (variable?.type === "String") {
        return <Input id={id} value={(value as string) ?? ""} onChange={(e) => onChange(e.target.value || null)} />;
    }
    return <NumberInput id={id} value={(value as number) ?? null} onValueChange={onChange} />;
}
