import { Children, cloneElement, isValidElement, useId, type ReactElement, type ReactNode } from "react";
import { LockKeyhole, TriangleAlert } from "lucide-react";
import { Label } from "@/components/ui/label";
import { cn } from "@/lib/utils";

interface ControlFeedback {
    required?: boolean;
    readOnly?: boolean;
    "aria-invalid"?: boolean | "true" | "false";
    "aria-describedby"?: string;
}

export function Field({ label, htmlFor, hint, error, className, children }: {
    label: ReactNode;
    htmlFor?: string;
    hint?: ReactNode;
    error?: string | string[] | null;
    className?: string;
    children: ReactNode;
}) {
    const feedbackId = useId();
    const message = Array.isArray(error) ? error.join(" ") : error;
    const controls = Children.toArray(children);
    const child = controls.length === 1 && isValidElement<ControlFeedback>(controls[0]) ? controls[0] as ReactElement<ControlFeedback> : null;
    const childProps = child?.props;
    const hasStar = typeof label === "string" && label.endsWith(" *");
    return (
        <div className={cn("flex min-w-0 flex-col gap-1.5", className)}>
            <Label htmlFor={htmlFor} className="flex items-center gap-1">
                {hasStar ? label.slice(0, -2) : label}
                {(hasStar || childProps?.required) && <span className="text-destructive" aria-hidden>*</span>}
                {childProps?.readOnly && <LockKeyhole size={13} className="text-muted-foreground" aria-label="Только для чтения" />}
            </Label>
            {child && (message || hint) ? cloneElement(child, {
                "aria-invalid": message ? true : childProps?.["aria-invalid"],
                "aria-describedby": [childProps?.["aria-describedby"], feedbackId].filter(Boolean).join(" "),
            }) : children}
            {hint && !message && <p id={feedbackId} className="text-xs text-muted-foreground">{hint}</p>}
            {message && (
                <p id={feedbackId} role="alert" className="flex items-start gap-1.5 text-xs text-destructive">
                    <TriangleAlert size={14} className="shrink-0" aria-hidden />
                    {message}
                </p>
            )}
        </div>
    );
}
