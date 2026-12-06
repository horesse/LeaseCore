import * as React from "react";
import { Input } from "@/components/ui/input";
import { formatNumber, parseNumber } from "@/lib/format";
import { cn } from "@/lib/utils";

/**
 * A number typed the Russian way (12,5) and kept as a number. Right-aligned (design rules «Деньги, даты, числа»).
 * While the text is not a number the value is null. The text follows outside changes only while the field
 * is not being edited, so the user's typing is never overwritten.
 */
export function NumberInput({
    value,
    onValueChange,
    className,
    currency,
    onFocus,
    onBlur,
    ...props
}: Omit<React.ComponentProps<typeof Input>, "value" | "onChange"> & {
    value: number | null | undefined;
    currency?: string;
    onValueChange: (value: number | null) => void;
}) {
    const show = (v: number | null | undefined) => (v === null || v === undefined ? "" : formatNumber(v));
    const [text, setText] = React.useState(() => show(value));
    const editing = React.useRef(false);

    React.useEffect(() => {
        if (!editing.current) setText(show(value));
    }, [value]);

    return (
        <Input
            inputMode="decimal"
            className={cn("aegis-amount text-right mono", className)} addonAfter={currency ? <span className="mono text-xs text-muted-foreground">{currency}</span> : undefined}
            value={text}
            onFocus={(e) => {
                editing.current = true;
                onFocus?.(e);
            }}
            onBlur={(e) => {
                editing.current = false;
                if (parseNumber(text) !== null || value === null || value === undefined) setText(show(value));
                onBlur?.(e);
            }}
            onChange={(e) => {
                setText(e.target.value);
                onValueChange(parseNumber(e.target.value));
            }}
            {...props}
        />
    );
}
