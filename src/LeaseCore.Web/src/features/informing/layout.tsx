import * as React from "react";
import { Badge } from "@/components/ui/badge";
import { Breadcrumbs, TabLinks, type Crumb } from "@/components/common/page";
import { cn } from "@/lib/utils";
import type { LetterStatus } from "@/api/generated/model";
import { statusLabels } from "./api";

/** Administration → Информирование: the four sections of the module under one header. */
export function InformingHeader({ crumbs, title, note, children }: { crumbs?: Crumb[]; title: string; note?: string; children?: React.ReactNode }) {
    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Информирование", to: "/informing" }, ...(crumbs ?? [])]} />
            <div className="flex items-end justify-between gap-4 px-6 pt-5 pb-4">
                <div className="flex flex-col gap-1">
                    <h1 className="text-[22px] font-semibold tracking-tight">{title}</h1>
                    {note && <p className="text-[13px] text-muted-foreground">{note}</p>}
                </div>
                {children && <div className="flex items-center gap-2">{children}</div>}
            </div>
            <TabLinks
                label="Разделы информирования"
                items={[
                    { label: "Подписки", to: "/informing" },
                    { label: "Шаблоны писем", to: "/informing/templates" },
                    { label: "Журнал отправок", to: "/informing/letters" },
                    { label: "Настройки", to: "/informing/settings" },
                ]}
            />
        </>
    );
}

const tones: Record<LetterStatus, string> = {
    Queued: "bg-sky-50 text-sky-800 border border-sky-200",
    Sent: "bg-green-50 text-green-800 border border-green-200",
    Skipped: "bg-zinc-100 text-zinc-700",
    Failed: "bg-red-50 text-red-800 border border-red-200",
};

export function LetterStatusBadge({ status }: { status: LetterStatus }) {
    return <Badge className={cn(tones[status])}>{statusLabels[status]}</Badge>;
}

/** «1,2 МБ», «61 КБ». */
export function formatSize(bytes: number): string {
    if (bytes >= 1024 * 1024) return `${(bytes / 1024 / 1024).toLocaleString("ru-RU", { maximumFractionDigits: 1 })} МБ`;
    return `${Math.max(1, Math.round(bytes / 1024))} КБ`;
}
