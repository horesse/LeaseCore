import type { ReactNode } from "react";
import { Breadcrumb, Typography } from "antd";
import { Link } from "@tanstack/react-router";
import { cn } from "@/lib/utils";

export interface Crumb {
    label: string;
    to?: string;
}

export function Breadcrumbs({ items }: { items: Crumb[] }) {
    return (
        <Breadcrumb className="aegis-breadcrumb bg-card px-6 pt-4" aria-label="Хлебные крошки"
            items={items.map((item) => ({
                title: item.to ? <Link to={item.to} search={{}}>{item.label}</Link> : item.label,
            }))} />
    );
}

export function PageTitle({ title, children, className }: { title: ReactNode; children?: ReactNode; className?: string }) {
    return (
        <div className={cn("aegis-page-title flex items-end justify-between gap-4 border-b bg-card px-6 pt-4 pb-4", className)}>
            <Typography.Title level={1} className="!m-0">{title}</Typography.Title>
            {children && <div className="flex items-center gap-2">{children}</div>}
        </div>
    );
}

export function TabLinks({ items, label = "Разделы" }: {
    items: { label: ReactNode; to: string; params?: Record<string, string>; exact?: boolean }[];
    label?: string;
}) {
    return (
        <nav className="flex border-b bg-card px-6" aria-label={label}>
            {items.map((item) => (
                <Link
                    key={item.to}
                    to={item.to}
                    params={item.params as never}
                    activeOptions={{ exact: item.exact ?? true }}
                    className="-mb-px flex h-9 items-center gap-1.5 border-b-2 border-transparent px-3.5 text-[13px] text-muted-foreground hover:text-primary data-[status=active]:border-primary data-[status=active]:font-medium data-[status=active]:text-foreground"
                >
                    {item.label}
                </Link>
            ))}
        </nav>
    );
}
