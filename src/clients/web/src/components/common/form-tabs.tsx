import { Alert, Card, Tabs } from "antd";
import { FormActions } from "./form-page";
import * as React from "react";
import { Check, CircleCheck, Info, TriangleAlert } from "lucide-react";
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
        <div className="aegis-form-layout flex flex-1 flex-col gap-4">
            {banner}
        <div className="grid grid-cols-[220px_minmax(0,1fr)_300px] items-start gap-6">
            <Tabs tabPosition="left" className="aegis-form-tabs sticky top-4 border bg-card"
                activeKey={current} onChange={onSelect}
                renderTabBar={(props, TabBar) => (
                    <div className="w-full" ref={(node) => { node?.querySelector('[role="tablist"]')?.setAttribute("aria-label", "Разделы формы"); }}>
                        <TabBar {...props} />
                    </div>
                )}
                items={sections.map((section) => ({
                    key: section.key,
                    label: (
                        <span className="flex w-full items-center justify-between gap-2">
                            <span>{section.label}</span>
                            <span role="img" aria-label={section.invalid ? "есть ошибки" : section.done ? doneLabel : `не ${doneLabel}`}
                                className={cn("grid size-4 shrink-0 place-items-center border", section.invalid && "border-red-200 bg-red-50 text-red-700", section.done && !section.invalid && "border-green-200 bg-green-50 text-green-700")}>
                                {section.invalid ? "!" : section.done ? <Check size={12} aria-hidden /> : null}
                            </span>
                        </span>
                    ),
                }))}
            />
            <div className="flex min-w-0 flex-col gap-4">
                {children}

            </div>
            <aside className="sticky top-6 flex flex-col gap-3">{aside}</aside>
        </div>
            <FormActions><div className="flex w-full items-center justify-between gap-3">{actions}</div></FormActions>
        </div>
    );
}

/** One form section: a white box with its title and an optional control on the right. */
export function FormSection({ title, hint, action, children }: { title: string; hint?: React.ReactNode; action?: React.ReactNode; children: React.ReactNode }) {
    return (
        <Card variant="outlined" title={<h2 className="text-sm font-semibold">{title}</h2>} extra={action} aria-label={title}>
            <div className="flex flex-col gap-3.5">
                {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
                {children}
            </div>
        </Card>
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
    if (tone === "box") return <Card variant="outlined" title={title} role={role}>{children}</Card>;
    const Icon = tone === "warn" ? TriangleAlert : tone === "ok" ? CircleCheck : Info;
    return <Alert icon={<Icon size={16} />} type={tone === "warn" ? "warning" : tone === "ok" ? "success" : "info"} showIcon
        message={title ?? children} description={title ? children : undefined} role={role} />;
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
        <div role="radiogroup" aria-label={label} className="inline-flex gap-0.5 bg-zinc-100 p-[3px]">
            {items.map((i) => (
                <button
                    key={i.key}
                    type="button"
                    role="radio"
                    aria-checked={value === i.key}
                    disabled={disabled && value !== i.key}
                    onClick={() => onChange(i.key)}
                    className={cn(
                        "flex h-[30px] items-center px-3.5 text-[13px] font-medium disabled:opacity-50",
                        value === i.key ? "bg-card text-foreground " : "text-zinc-600 hover:text-foreground",
                    )}
                >
                    {i.label}
                </button>
            ))}
        </div>
    );
}
