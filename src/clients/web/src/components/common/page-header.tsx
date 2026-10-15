import * as React from "react";
import { Link } from "@tanstack/react-router";
import { cn } from "@/lib/utils";
import type { Crumb } from "./page";

/**
 * Design canvas «LeaseCore · новая навигация»: the page's path in small text over its title, the main actions on the
 * right, the page's facts or tabs under it. The header of the shell already carries search and the user, so there is
 * no separate breadcrumbs bar.
 */
export function PageHeader({
    crumbs,
    title,
    actions,
    children,
    titleTestId,
}: {
    crumbs: Crumb[];
    title: React.ReactNode;
    actions?: React.ReactNode;
    /** Under the title: the record's kind, badges, facts. */
    children?: React.ReactNode;
    titleTestId?: string;
}) {
    return (
        <div className="flex flex-col gap-1.5">
            <nav aria-label="Хлебные крошки" className="flex flex-wrap items-center gap-1.5 text-[13px] text-muted-foreground">
                {crumbs.map((c, i) => (
                    <React.Fragment key={i}>
                        {i > 0 && <span aria-hidden>/</span>}
                        {c.to ? (
                            <Link to={c.to} search={{} as never} className="hover:text-foreground hover:underline">
                                {c.label}
                            </Link>
                        ) : (
                            <span>{c.label}</span>
                        )}
                    </React.Fragment>
                ))}
            </nav>
            <div className="flex flex-wrap items-start justify-between gap-4">
                <div className="flex min-w-0 flex-col gap-2">
                    <h1 className="text-2xl font-semibold tracking-[-0.015em]" data-testid={titleTestId}>
                        {title}
                    </h1>
                    {children}
                </div>
                {actions && <div className="flex items-center gap-2">{actions}</div>}
            </div>
        </div>
    );
}

/** The page body under the shell header: 24 px on top, 32 px on the sides, 16 px between blocks. */
export function PageBody({ children, className }: { children: React.ReactNode; className?: string }) {
    return <div className={cn("flex flex-col gap-4 px-8 pt-6 pb-8", className)}>{children}</div>;
}

export interface TabItem<K extends string> {
    key: K;
    label: string;
    count?: number;
}

/** Tabs with an orange underline (registers by kind, card sections); the state lives in the address. */
export function UnderlineTabs<K extends string>({
    items,
    current,
    onSelect,
    label,
}: {
    items: TabItem<K>[];
    current: K;
    onSelect: (key: K) => void;
    label: string;
}) {
    return (
        <div role="tablist" aria-label={label} className="flex gap-6 overflow-x-auto border-b">
            {items.map((t) => {
                const selected = t.key === current;
                return (
                    <button
                        key={t.key}
                        type="button"
                        role="tab"
                        aria-selected={selected}
                        onClick={() => onSelect(t.key)}
                        className={cn(
                            "-mb-px flex h-[38px] shrink-0 items-center border-b-2 text-[13px] font-medium whitespace-nowrap",
                            selected ? "border-orange-600 text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
                        )}
                    >
                        {t.label}
                        {t.count !== undefined && <span className="tabular ml-1 font-normal text-muted-foreground">· {t.count.toLocaleString("ru-RU")}</span>}
                    </button>
                );
            })}
        </div>
    );
}

/** A white box with a thin border: tables and form sections sit in one. */
export function Box({ children, className, ...props }: React.ComponentProps<"div">) {
    return (
        <div className={cn("rounded-xl border bg-card", className)} {...props}>
            {children}
        </div>
    );
}
