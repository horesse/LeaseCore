import { Tag, type TagProps } from "antd";
import { cn } from "@/lib/utils";

const tones = {
    default: "border-blue-200 bg-blue-50 text-blue-700",
    secondary: "border-zinc-300 bg-background text-zinc-700",
    outline: "border-zinc-300 bg-background text-zinc-700",
    success: "border-green-200 bg-green-50 text-green-700",
    warning: "border-amber-200 bg-amber-50 text-amber-700",
    draft: "border-amber-200 bg-amber-50 text-amber-700",
    error: "border-red-200 bg-red-50 text-red-700",
    code: "border-zinc-300 bg-background text-zinc-700 mono",
};

export function Badge({ className, variant = "secondary", ...props }: Omit<TagProps, "variant"> & { variant?: keyof typeof tones }) {
    return <Tag variant="outlined" {...props} className={cn("aegis-tag inline-flex items-center gap-1 whitespace-nowrap", tones[variant], className)} />;
}
