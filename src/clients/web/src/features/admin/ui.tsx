import * as React from "react";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";
import type { AccountStatus } from "@/api/generated/model";

/** Design A1, A2: the state of an account as a pill. */
export const accountStatus: Record<AccountStatus, { label: string; tone: string }> = {
    Active: { label: "Активна", tone: "border-green-200 bg-green-50 text-green-800" },
    Blocked: { label: "Заблокирована", tone: "border-red-200 bg-red-50 text-red-800" },
    New: { label: "Не входил", tone: "bg-zinc-100 text-zinc-600" },
};

export function Badge({ className, children }: { className?: string; children: React.ReactNode }) {
    return (
        <span className={cn("inline-flex h-5 items-center rounded-full border bg-card px-2 text-xs font-medium whitespace-nowrap text-zinc-700", className)}>
            {children}
        </span>
    );
}

export function StatusPill({ status }: { status: AccountStatus }) {
    return <Badge className={accountStatus[status].tone}>{accountStatus[status].label}</Badge>;
}

/** Design A1: «Все · 78 | Сотрудники · 47 | Партнёры · 31», a segmented switch over a register. */
export function Segmented<K extends string>({
    items,
    current,
    onSelect,
    label,
}: {
    items: { key: K; label: string; count?: number }[];
    current: K;
    onSelect: (key: K) => void;
    label: string;
}) {
    return (
        <div role="tablist" aria-label={label} className="flex h-[38px] items-center gap-0.5 rounded-lg bg-zinc-100 p-1">
            {items.map((t) => (
                <button
                    key={t.key}
                    type="button"
                    role="tab"
                    aria-selected={t.key === current}
                    onClick={() => onSelect(t.key)}
                    className={cn(
                        "h-[30px] rounded-[5px] px-3 text-[13px] font-medium whitespace-nowrap text-zinc-600",
                        t.key === current && "bg-card text-foreground shadow-[0_1px_2px_rgba(0,0,0,0.08)]",
                    )}
                >
                    {t.label}
                    {t.count !== undefined && ` · ${t.count}`}
                </button>
            ))}
        </div>
    );
}

/** Design A1: «1–12 из 78» and «Назад», «Вперёд». */
export function PrevNext({ total, page, size, onPage }: { total: number; page: number; size: number; onPage: (page: number) => void }) {
    const from = total === 0 ? 0 : (page - 1) * size + 1;
    const to = Math.min(total, page * size);
    return (
        <div className="flex items-center justify-between text-[13px] text-muted-foreground">
            <span className="tabular-nums">
                {from}–{to} из {total}
            </span>
            <div className="flex gap-1.5">
                <Button variant="outline" disabled={page <= 1} onClick={() => onPage(page - 1)}>
                    Назад
                </Button>
                <Button variant="outline" disabled={to >= total} onClick={() => onPage(page + 1)}>
                    Вперёд
                </Button>
            </div>
        </div>
    );
}

/** Design A2, A6: a card with a header line and its actions. */
export function Card({
    title,
    actions,
    children,
    className,
}: {
    title: React.ReactNode;
    actions?: React.ReactNode;
    children: React.ReactNode;
    className?: string;
}) {
    return (
        <section className={cn("flex flex-col overflow-hidden rounded-xl border bg-card", className)}>
            <div className="flex min-h-[52px] items-center justify-between gap-3 border-b px-4 py-2.5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {actions && <div className="flex items-center gap-2">{actions}</div>}
            </div>
            {children}
        </section>
    );
}

/** A selectable card of a modal (design A3, A4, A8): a radio with its title and lines under it. */
export function ChoiceCard({
    name,
    checked,
    onSelect,
    children,
    className,
}: {
    name: string;
    checked: boolean;
    onSelect: () => void;
    children: React.ReactNode;
    className?: string;
}) {
    return (
        <label
            className={cn(
                "flex cursor-pointer items-start gap-3 rounded-[10px] border bg-card px-3.5 py-3 text-[13px] leading-[1.4]",
                checked && "border-foreground ring-1 ring-foreground",
                className,
            )}
        >
            <input type="radio" name={name} className="mt-[3px]" checked={checked} onChange={onSelect} />
            <span className="flex min-w-0 flex-col gap-0.5">{children}</span>
        </label>
    );
}

/** A note on a beige panel under the fields of a modal. */
export function Note({ children }: { children: React.ReactNode }) {
    return <div className="rounded-[10px] bg-zinc-100 px-3.5 py-3 text-[13px] leading-[1.45] text-zinc-700">{children}</div>;
}
