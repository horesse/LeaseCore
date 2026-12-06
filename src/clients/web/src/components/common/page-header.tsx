import type { ComponentProps, ReactNode } from "react";
import { Breadcrumb, Card, Tabs, Typography } from "antd";
import { Link } from "@tanstack/react-router";
import { cn } from "@/lib/utils";
import type { Crumb } from "./page";

export function PageHeader({ crumbs, title, actions, children, titleTestId, decoration }: {
    crumbs: Crumb[];
    title: ReactNode;
    actions?: ReactNode;
    children?: ReactNode;
    titleTestId?: string;
    decoration?: ReactNode;
}) {
    return (
        <header className="aegis-page-header flex flex-wrap items-end justify-between gap-4">
            <div className="min-w-0 grow basis-[min(100%,32rem)]">
                <Breadcrumb aria-label="Хлебные крошки" items={crumbs.map((crumb) => ({
                    title: crumb.to ? <Link to={crumb.to} search={{}}>{crumb.label}</Link> : crumb.label,
                }))} />
                <Typography.Title level={1} className="!mb-0 !mt-1 wrap-anywhere" data-testid={titleTestId}>{title}</Typography.Title>
                {children && <div className="mt-1 text-[13px] text-muted-foreground">{children}</div>}
            </div>
            {decoration}
            {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
        </header>
    );
}

export function PageBody({ children, className }: { children: ReactNode; className?: string }) {
    return <div className={cn("aegis-page-body flex min-w-0 flex-col gap-4 px-6 pt-4 pb-8", className)}>{children}</div>;
}

export interface TabItem<K extends string> {
    key: K;
    label: ReactNode;
    count?: number;
}

export function UnderlineTabs<K extends string>({ items, current, onSelect, label }: {
    items: TabItem<K>[];
    current: K;
    onSelect: (key: K) => void;
    label: string;
}) {
    return (
        <Tabs
            className="aegis-tabs bg-card"
            activeKey={current}
            onChange={(key) => onSelect(key as K)}
            renderTabBar={(props, TabBar) => (
                <div ref={(node) => { node?.querySelector('[role="tablist"]')?.setAttribute("aria-label", label); }}>
                    <TabBar {...props} />
                </div>
            )}
            items={items.map((item) => ({
                key: item.key,
                label: <>{item.label}{item.count !== undefined && <span className="mono ml-2 text-xs text-muted-foreground">{item.count.toLocaleString("ru-RU")}</span>}</>,
            }))}
        />
    );
}

export function Box({ children, ...props }: ComponentProps<"div">) {
    return <Card variant="outlined" styles={{ body: { padding: 0 } }} {...props}>{children}</Card>;
}

export function SectionPanel({ title, action, label, children, className, id }: {
    title: ReactNode;
    action?: ReactNode;
    label?: string;
    children: ReactNode;
    className?: string;
    id?: string;
}) {
    return (
        <Card id={id} role="region" aria-label={label ?? (typeof title === "string" ? title : undefined)} variant="outlined" className={cn("min-w-0", className)}
            title={<h2 className="text-sm font-semibold">{title}</h2>} extra={action} classNames={{ body: "flex flex-col gap-3" }}>
            {children}
        </Card>
    );
}
