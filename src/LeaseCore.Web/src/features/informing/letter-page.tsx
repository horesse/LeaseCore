import type { ReactNode } from "react";
import { Link } from "@tanstack/react-router";
import { Download, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { download } from "@/api/client";
import { getLetterDownloadFileUrl, useLetterGet, useLetterGetSettings } from "@/api/generated/informing/informing";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Breadcrumbs } from "@/components/common/page";
import { ErrorBanner } from "@/components/common/error-banner";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { modeLabels, useLetterMutations } from "./api";
import { formatSize, LetterStatusBadge } from "./layout";
import { useCanManageInforming } from "./subscriptions-page";

/** One letter of the journal, exactly as it went to the client, with its way: queued, composed, attempts, sent. */
export function LetterPage({ letterId }: { letterId: number }) {
    const letter = useLetterGet(letterId);
    const settings = useLetterGetSettings();
    const { resend } = useLetterMutations();
    const canManage = useCanManageInforming();
    if (letter.error) {
        return (
            <div className="p-6">
                <ErrorBanner error={letter.error} />
            </div>
        );
    }
    const l = letter.data;
    if (!l) {
        return (
            <div className="p-6">
                <Skeleton className="h-96" />
            </div>
        );
    }
    const facts: [string, ReactNode][] = [
        ["Событие", l.eventName],
        ["Подписка", <Link to="/informing/subscriptions/$subscriptionId" params={{ subscriptionId: String(l.subscriptionId) }} className="underline">{l.subscriptionName}</Link>],
        ["Договор", <Link to="/contracts/$contractId" params={{ contractId: String(l.contractId) }} className="font-mono underline">{l.contractNumber}</Link>],
        ["Клиент", <Link to="/parties/$partyId" params={{ partyId: String(l.clientId) }} className="underline">{l.clientName}</Link>],
        ["Дата события", formatDate(l.eventDate)],
        ["Режим", modeLabels[l.mode]],
        ["Запланировано", formatMoment(l.sendAt)],
        ["Отправлено", formatMoment(l.sentAt)],
        ["Попыток", l.attempts || EMPTY],
    ];

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs
                items={[
                    { label: "Администрирование" },
                    { label: "Информирование", to: "/informing" },
                    { label: "Журнал отправок", to: "/informing/letters" },
                    { label: `Письмо по договору ${l.contractNumber}` },
                ]}
            />
            <div className="flex items-center justify-between gap-4 px-6 pt-5 pb-4">
                <div className="flex items-center gap-3">
                    <h1 className="text-[22px] font-semibold tracking-tight">{l.subject ?? l.subscriptionName}</h1>
                    <LetterStatusBadge status={l.status} />
                </div>
                {canManage && (l.status === "Failed" || (l.status === "Skipped" && l.awaitingEmail)) && (
                    <Button variant="outline" pending={resend.isPending} onClick={() => resend.mutate({ id: l.id }, { onSuccess: () => toast.success("Письмо поставлено в отправку") })}>
                        <RotateCw aria-hidden /> Отправить снова
                    </Button>
                )}
            </div>
            <div className="grid grid-cols-[minmax(0,1fr)_340px] gap-6 px-6 pb-8">
                <div className="flex flex-col gap-4">
                    <ErrorBanner error={resend.error} />
                    {l.reason && l.status !== "Sent" && (
                        <div className={l.status === "Failed" ? "rounded-lg border border-red-200 bg-red-50 px-3.5 py-2.5 text-[13px] text-red-800" : "rounded-lg border bg-zinc-50 px-3.5 py-2.5 text-[13px]"}>
                            {l.status === "Queued" ? "Последняя попытка не удалась: " : l.status === "Failed" ? "Не отправлено: " : "Пропущено: "}
                            {l.reason}
                            {l.status === "Skipped" && l.awaitingEmail && (
                                <div className="mt-1 text-muted-foreground">
                                    Письмо уйдёт само, если email у клиента появится в срок из настроек информирования. Позже его можно отправить кнопкой «Отправить снова»: письмо
                                    соберётся заново, условие подписки проверится ещё раз.
                                </div>
                            )}
                        </div>
                    )}
                    {l.subject ? (
                        <article className="flex flex-col gap-3 rounded-[10px] border p-5" aria-label="Письмо">
                            <div className="flex flex-col gap-0.5 border-b pb-3 text-[13px] text-muted-foreground">
                                <span>От: {settings.data ? `${settings.data.senderName} <${settings.data.senderAddress}>` : EMPTY}</span>
                                <span>Кому: {l.recipient ?? EMPTY}</span>
                            </div>
                            <h2 className="text-base font-semibold">{l.subject}</h2>
                            <div className="flex flex-col gap-3 text-sm leading-relaxed">
                                {(l.body ?? "").split(/\n\s*\n/).map((p, i) => (
                                    <p key={i} className="whitespace-pre-wrap">
                                        {p}
                                    </p>
                                ))}
                            </div>
                            {l.files.length > 0 && (
                                <div className="flex flex-wrap gap-2 border-t pt-3">
                                    {l.files.map((f) => (
                                        <button
                                            key={f.index}
                                            type="button"
                                            onClick={() => void download(getLetterDownloadFileUrl(l.id, f.index), f.name)}
                                            className="flex items-center gap-2 rounded-md border px-2.5 py-1.5 text-[13px] hover:bg-accent"
                                        >
                                            <Download className="size-3.5" aria-hidden />
                                            {f.name} <span className="text-muted-foreground">{formatSize(f.size)}</span>
                                        </button>
                                    ))}
                                </div>
                            )}
                        </article>
                    ) : (
                        <p className="text-[13px] text-muted-foreground">
                            {l.status === "Queued" ? "Письмо соберётся в момент отправки: тогда проверятся условия и сформируются вложения." : "Письмо не собиралось."}
                        </p>
                    )}
                    <p className="text-xs text-muted-foreground">Письмо хранится ровно в том виде, как ушло клиенту, и не меняется при правках шаблона. Адрес замаскирован без права «pii.read».</p>
                </div>
                <aside className="flex flex-col gap-4">
                    <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 rounded-[10px] border p-4 text-[13px]" aria-label="Отправка">
                        {facts.map(([k, v]) => (
                            <div key={k} className="contents">
                                <dt className="text-muted-foreground">{k}</dt>
                                <dd>{v}</dd>
                            </div>
                        ))}
                    </dl>
                    <section className="flex flex-col gap-2 rounded-[10px] border p-4" aria-label="Ход письма">
                        <h2 className="text-sm font-semibold">Ход письма</h2>
                        <ol className="flex flex-col gap-2 text-[13px]">
                            {l.history.map((s, i) => (
                                <li key={i} className="flex flex-col">
                                    <span className="text-xs text-muted-foreground tabular">{formatMoment(s.at)}</span>
                                    <span>{s.text}</span>
                                </li>
                            ))}
                        </ol>
                    </section>
                </aside>
            </div>
        </div>
    );
}
