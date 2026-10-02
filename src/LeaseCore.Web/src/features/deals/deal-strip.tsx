import { Link } from "@tanstack/react-router";
import { AlarmClock, Bot } from "lucide-react";
import { formatDate, formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { elapsed, relative, useDeal } from "./api";

/**
 * DEAL-2–DEAL-4 on the application page: when the deal reminds the managers and when it closes the application by
 * itself, and what the deal's clock already did.
 */
export function DealStrip({ applicationId }: { applicationId: number }) {
    const deal = useDeal(applicationId);
    const d = deal.data?.deal;
    if (!d || d.stage === "Won" || d.stage === "Lost") return null;
    const automatic = (deal.data?.steps ?? []).filter((s) => s.automatic);
    const what = d.stage === "Contracted" ? "сообщим, что первого платежа нет" : d.stage === "Draft" ? "черновик закроется" : d.stage === "Review" ? "заявление будет отклонено" : "одобрение истечёт";
    return (
        <div
            data-testid="deal-strip"
            className={cn(
                "mx-8 mt-4 flex flex-wrap items-center gap-x-4 gap-y-1 rounded-lg border px-4 py-2.5 text-[13px]",
                d.stalled ? "border-amber-200 bg-amber-50 text-amber-900" : "bg-zinc-50 text-zinc-700",
            )}
        >
            <AlarmClock className="size-4 shrink-0" aria-hidden />
            {d.stalled ? <b className="font-medium">Сделка зависла</b> : <span>Сделка на этапе {elapsed(d.stageSince)}</span>}
            {!d.stalled && d.remindAt && <span>напоминание {relative(d.remindAt)}</span>}
            {d.dueAt && (
                <span title={formatMoment(d.dueAt)}>
                    {formatDate(d.dueAt.slice(0, 10))} {what}
                </span>
            )}
            {automatic.length > 0 && (
                <span className="flex items-center gap-1 text-xs text-muted-foreground">
                    <Bot className="size-3.5" aria-hidden />
                    {automatic[automatic.length - 1].title.toLowerCase()} {formatMoment(automatic[automatic.length - 1].at)}
                </span>
            )}
            <Link to="/deals" search={{ q: d.number } as never} className="ml-auto text-xs underline">
                Доска сделок
            </Link>
        </div>
    );
}
