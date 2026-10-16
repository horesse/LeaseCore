import * as React from "react";
import { Check } from "lucide-react";
import { cn } from "@/lib/utils";

export interface FormSection {
    key: string;
    label: string;
    /** Its required fields are filled: the tab gets a green check. */
    done: boolean;
    /** The server rejected a field of this section. */
    invalid?: boolean;
}

/**
 * Design canvas «LeaseCore · новая навигация» (P6–P10): a long form as a page with vertical tabs on the left, one
 * section visible at a time, no steps and no «Далее». A filled section gets a check; the action bar sits under the
 * section and the right column carries checks and hints.
 */
export function FormTabsLayout({
    sections,
    current,
    onSelect,
    children,
    actions,
    aside,
    banner,
    doneLabel = "заполнено",
}: {
    sections: FormSection[];
    current: string;
    onSelect: (key: string) => void;
    /** The current section. */
    children: React.ReactNode;
    /** The action bar under the section. */
    actions: React.ReactNode;
    aside?: React.ReactNode;
    /** A full-width block above the sections, e.g. the date an edit takes effect from (design P10). */
    banner?: React.ReactNode;
    /** What a check in the list means: «заполнено» in a new record, «изменено» in an edit. */
    doneLabel?: string;
}) {
    return (
        <div className="flex flex-col gap-4">
        {banner}
        <div className="grid grid-cols-[220px_minmax(0,1fr)_300px] items-start gap-6">
            <div role="tablist" aria-orientation="vertical" aria-label="Разделы формы" className="sticky top-6 flex flex-col gap-0.5">
                {sections.map((s) => {
                    const selected = s.key === current;
                    return (
                        <button
                            key={s.key}
                            type="button"
                            role="tab"
                            aria-selected={selected}
                            onClick={() => onSelect(s.key)}
                            className={cn(
                                "flex h-10 items-center gap-2.5 rounded-lg px-3 text-left text-[13px]",
                                selected
                                    ? "bg-card font-semibold text-foreground shadow-[inset_2px_0_0_var(--color-orange-600),0_0_0_1px_var(--border)]"
                                    : "font-medium text-zinc-600 hover:bg-zinc-100",
                            )}
                        >
                            <span className="grow">{s.label}</span>
                            <span
                                role="img"
                                aria-label={s.invalid ? "есть ошибки" : s.done ? doneLabel : `не ${doneLabel}`}
                                className={cn(
                                    "flex size-[18px] items-center justify-center rounded-full",
                                    s.invalid ? "bg-red-600 text-[11px] font-bold text-white" : s.done ? "bg-green-700 text-white" : "border-[1.5px] border-zinc-300",
                                )}
                            >
                                {s.invalid ? "!" : s.done ? <Check className="size-3" strokeWidth={3} aria-hidden /> : null}
                            </span>
                        </button>
                    );
                })}
            </div>
            <div className="flex min-w-0 flex-col gap-4">
                {children}
                <div className="flex items-center justify-between gap-3 rounded-xl border bg-card px-[18px] py-3.5">{actions}</div>
            </div>
            <aside className="sticky top-6 flex flex-col gap-3">{aside}</aside>
        </div>
        </div>
    );
}

/** One form section: a white box with its title and an optional control on the right. */
export function FormSection({ title, hint, action, children }: { title: string; hint?: React.ReactNode; action?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section aria-label={title} className="flex flex-col gap-3.5 rounded-xl border bg-card px-5 py-[18px]">
            <div className="flex items-start justify-between gap-3">
                <div className="flex flex-col gap-0.5">
                    <h2 className="text-sm font-semibold">{title}</h2>
                    {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
                </div>
                {action}
            </div>
            {children}
        </section>
    );
}

/** A card in the right column: a note, a warning or a confirmation. */
export function SideNote({
    tone = "note",
    title,
    children,
    role,
}: {
    tone?: "note" | "warn" | "ok" | "box";
    title?: string;
    children: React.ReactNode;
    role?: "status" | "alert";
}) {
    return (
        <div
            role={role}
            className={cn(
                "rounded-[10px] px-4 py-3.5 text-[13px] leading-[1.45]",
                tone === "note" && "bg-zinc-100 text-zinc-700",
                tone === "warn" && "border border-orange-200 bg-orange-50 text-orange-800",
                tone === "ok" && "border border-green-200 bg-green-50 text-green-700",
                tone === "box" && "border bg-card",
            )}
        >
            {title && <div className="mb-2 font-semibold">{title}</div>}
            {children}
        </div>
    );
}

/** The segmented switch in a section's corner (Физлицо · ИП · Организация). */
export function Segmented<K extends string>({
    items,
    value,
    onChange,
    label,
    disabled,
}: {
    items: { key: K; label: string }[];
    value: K;
    onChange: (key: K) => void;
    label: string;
    disabled?: boolean;
}) {
    return (
        <div role="radiogroup" aria-label={label} className="inline-flex gap-0.5 rounded-lg bg-zinc-100 p-[3px]">
            {items.map((i) => (
                <button
                    key={i.key}
                    type="button"
                    role="radio"
                    aria-checked={value === i.key}
                    disabled={disabled && value !== i.key}
                    onClick={() => onChange(i.key)}
                    className={cn(
                        "flex h-[30px] items-center rounded-md px-3.5 text-[13px] font-medium disabled:opacity-50",
                        value === i.key ? "bg-card text-foreground shadow-sm" : "text-zinc-600 hover:text-foreground",
                    )}
                >
                    {i.label}
                </button>
            ))}
        </div>
    );
}
