import { Input as AntInput, type InputProps } from "antd";
import type { ComponentProps } from "react";

export function Input({ size, ...props }: Omit<ComponentProps<"input">, "size" | "prefix" | "ref"> & {
    size?: InputProps["size"];
    prefix?: InputProps["prefix"];
    suffix?: InputProps["suffix"];
    addonAfter?: InputProps["addonAfter"];
}) {
    return <AntInput {...props} size={size} status={props["aria-invalid"] === true || props["aria-invalid"] === "true" ? "error" : undefined} />;
}
