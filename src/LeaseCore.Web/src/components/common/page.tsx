import * as React from "react";
import { Link } from "@tanstack/react-router";
import { cn } from "@/lib/utils";

export interface Crumb {
    label: string;
    to?: string;
}

/** Breadcrumbs bar 56 px high over every page. */
export function Breadcrumbs({ items }: { items: Crumb[] }) {
    return (
        <header className="flex h-14 shrink-0 items-center gap-2 border-b px-6 text-[13px] text-muted-foreground">
            <nav aria-label="Хлебные крошки" className="flex items-center gap-2">
                {items.map((item, i) => (
                    <React.Fragment key={i}>
                        {i > 0 && <span aria-hidden>/</span>}
                        {i === items.length - 1 ? (
                            <span className="font-medium text-foreground">{item.label}</span>
                        ) : item.to ? (
                            <Link to={item.to} className="hover:text-foreground hover:underline">
                                {item.label}
                            </Link>
                        ) : (
                            <span>{item.label}</span>
                        )}
                    </React.Fragment>
                ))}
            </nav>
        </header>
    );
}

/** Page title with one main action on the right. */
export function PageTitle({ title, children, className }: { title: React.ReactNode; children?: React.ReactNode; className?: string }) {
    return (
        <div className={cn("flex items-end justify-between gap-4 px-6 pt-5 pb-4", className)}>
            <h1 className="text-[22px] font-semibold tracking-tight">{title}</h1>
            {children && <div className="flex items-center gap-2">{children}</div>}
        </div>
    );
}

/** Horizontal tabs as links (each tab has its own address). */
export function TabLinks({
    items,
    label = "Разделы",
}: {
    items: { label: React.ReactNode; to: string; params?: Record<string, string>; exact?: boolean }[];
    label?: string;
}) {
    return (
        <nav className="flex gap-1 border-b px-6" aria-label={label}>
            {items.map((item) => (
                <Link
                    key={item.to}
                    to={item.to}
                    params={item.params as never}
                    activeOptions={{ exact: item.exact ?? true }}
                    className="-mb-px flex items-center gap-1.5 border-b-2 border-transparent px-2.5 pt-1 pb-2.5 text-sm text-muted-foreground hover:text-foreground data-[status=active]:border-foreground data-[status=active]:font-medium data-[status=active]:text-foreground"
                >
                    {item.label}
                </Link>
            ))}
        </nav>
    );
}
