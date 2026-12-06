import type { ComponentProps } from "react";

export function Checkbox({ onCheckedChange, className, ...props }: Omit<ComponentProps<"input">, "type"> & {
    onCheckedChange?: (checked: boolean) => void;
}) {
    return <input {...props} type="checkbox" className={`size-4 shrink-0 align-middle ${className ?? ""}`} onChange={(event) => {
        props.onChange?.(event);
        onCheckedChange?.(event.currentTarget.checked);
    }} />;
}
