import * as React from "react";
import { Label } from "@/components/ui/label";
import { cn } from "@/lib/utils";

/** Label over the control, hint and error under it (design rules «Формы»). */
export function Field({
    label,
    htmlFor,
    hint,
    error,
    className,
    children,
}: {
    label: React.ReactNode;
    htmlFor?: string;
    hint?: React.ReactNode;
    error?: string | string[] | null;
    className?: string;
    children: React.ReactNode;
}) {
    const message = Array.isArray(error) ? error.join(" ") : error;
    return (
        <div className={cn("flex flex-col gap-2", className)}>
            <Label htmlFor={htmlFor}>{label}</Label>
            {children}
            {hint && !message && <p className="text-xs text-muted-foreground">{hint}</p>}
            {message && (
                <p role="alert" className="text-xs text-destructive">
                    {message}
                </p>
            )}
        </div>
    );
}
