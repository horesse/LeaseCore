import type { ComponentProps } from "react";
import { Button as AntButton, type ButtonProps as AntButtonProps } from "antd";
import { createLink } from "@tanstack/react-router";

type Variant = "default" | "destructive" | "outline" | "secondary" | "ghost" | "dashed" | "link";
type Size = "default" | "sm" | "xs" | "icon";

const types: Record<Variant, AntButtonProps["type"]> = {
    default: "primary",
    destructive: "primary",
    outline: "default",
    secondary: "default",
    ghost: "text",
    dashed: "dashed",
    link: "link",
};

interface Appearance {
    variant?: Variant;
    size?: Size;
}

export interface ButtonProps extends Omit<ComponentProps<"button">, "color">, Appearance {
    pending?: boolean;
}

export function Button({ variant = "default", size, pending, disabled, type, ...props }: ButtonProps) {
    return (
        <AntButton
            {...props}
            type={types[variant]}
            danger={variant === "destructive"}
            size={size && size !== "default" ? "small" : "middle"}
            shape={size === "icon" ? "default" : undefined}
            className={size === "icon" ? `aegis-icon-button ${props.className ?? ""}` : props.className}
            disabled={disabled || pending}
            aria-busy={pending || undefined}
            htmlType={type}
        />
    );
}

function AnchorButton({ variant = "default", size, type, ...props }: Omit<ComponentProps<"a">, "color"> & Appearance) {
    return <AntButton {...props} type={types[variant]} danger={variant === "destructive"} size={size && size !== "default" ? "small" : "middle"} />;
}

export const LinkButton = createLink(AnchorButton);
