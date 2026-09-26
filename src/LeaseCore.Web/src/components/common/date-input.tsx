import * as React from "react";
import { Input } from "@/components/ui/input";
import { formatDate, parseDate } from "@/lib/format";
import { cn } from "@/lib/utils";

/**
 * A date typed as ДД.ММ.ГГГГ whatever the browser's language (design rules «Деньги, даты, числа»),
 * kept as yyyy-MM-dd. While the text is not a real date the value is null.
 */
export function DateInput({
    value,
    onValueChange,
    className,
    onFocus,
    onBlur,
    ...props
}: Omit<React.ComponentProps<typeof Input>, "value" | "onChange" | "type"> & {
    value: string | null | undefined;
    onValueChange: (value: string | null) => void;
}) {
    const [text, setText] = React.useState(() => (value ? formatDate(value) : ""));
    const editing = React.useRef(false);

    // The text follows outside changes only while the user is not typing in the field.
    React.useEffect(() => {
        if (!editing.current) setText(value ? formatDate(value) : "");
    }, [value]);

    return (
        <Input
            inputMode="numeric"
            placeholder="ДД.ММ.ГГГГ"
            maxLength={10}
            className={cn("tabular w-[140px]", className)}
            value={text}
            onFocus={(e) => {
                editing.current = true;
                onFocus?.(e);
            }}
            onBlur={(e) => {
                editing.current = false;
                if (value) setText(formatDate(value));
                onBlur?.(e);
            }}
            onChange={(e) => {
                setText(e.target.value);
                onValueChange(parseDate(e.target.value));
            }}
            {...props}
        />
    );
}
