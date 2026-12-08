import { Children, Fragment, isValidElement, type ReactNode } from "react";
import { Select, type SelectProps } from "antd";
import { ChevronDown } from "lucide-react";
import { cn } from "@/lib/utils";

interface Option {
    value?: string;
    label: ReactNode;
    disabled?: boolean;
    options?: Option[];
}

function optionsFrom(children: ReactNode): Option[] {
    return Children.toArray(children).flatMap((node) => {
        if (!isValidElement<{ children?: ReactNode; value?: string | number; label?: string; disabled?: boolean }>(node)) return [];
        const { children: content, value, label, disabled } = node.props;
        if (node.type === Fragment) return optionsFrom(content);
        if (node.type === "optgroup") return [{ label, options: optionsFrom(content) }];
        if (node.type !== "option") return [];
        return [{ value: String(value ?? content ?? ""), label: content, disabled }];
    });
}

/** Keeps dynamic form options and normalizes their values to the strings consumed by the editors. */
export function SelectField({ children, value, onChange, className, dense, showSearch, "aria-invalid": invalid, ...props }:
    Pick<SelectProps, "id" | "disabled" | "aria-label" | "aria-describedby"> & {
        children?: ReactNode;
        value?: string | number | null;
        onChange?: (value: string) => void;
        className?: string;
        dense?: boolean;
        showSearch?: boolean;
        "aria-invalid"?: boolean | "true" | "false";
    }) {
    return (
        <Select<string, Option> {...props} className={cn("w-full", className)} value={value == null ? undefined : String(value)}
            onChange={onChange} options={optionsFrom(children)} size={dense ? "small" : "middle"} showSearch={showSearch} optionFilterProp="label"
            status={invalid === true || invalid === "true" ? "error" : undefined} aria-invalid={invalid}
            suffixIcon={<ChevronDown size={16} aria-hidden />} virtual={false}
            optionRender={(option) => <span data-option-value={option.data.value}>{option.label}</span>}
        />
    );
}
