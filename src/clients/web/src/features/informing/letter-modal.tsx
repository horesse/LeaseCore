import { Link } from "@tanstack/react-router";
import { Download } from "lucide-react";
import { toast } from "sonner";
import { download } from "@/api/client";
import { getLetterDownloadFileUrl, useLetterGet, useLetterGetSettings } from "@/api/generated/informing/informing";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { EMPTY, formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useLetterMutations } from "./api";
import { formatSize } from "./layout";
import { useCanManageInforming } from "./subscriptions-page";

/** «07.10 09:00». */
function short(iso: string): string {
    const d = new Date(iso);
    return `${d.toLocaleDateString("ru-RU", { day: "2-digit", month: "2-digit" })} ${d.toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" })}`;
}

/**
 * Design I6: one letter of the journal in a modal, exactly as it went to the client: why it did not go, the letter, what
 * happened to it step by step, and what it is about.
 */
export function LetterModal({ letterId, onClose }: { letterId: number; onClose: () => void }) {
    const letter = useLetterGet(letterId);
    const settings = useLetterGetSettings();
    const { resend } = useLetterMutations();
    const canManage = useCanManageInforming();
    const l = letter.data;
    const again = !!l && canManage && (l.status === "Failed" || (l.status === "Skipped" && l.awaitingEmail));

    return (
        <Modal
            open
            onClose={onClose}
            size="wide"
            title={l ? `Письмо от ${formatMoment(l.sentAt ?? l.sendAt)}` : "Письмо"}
            footer={
                <>
                    {again && (
                        <Button
                            variant="outline"
                            className="mr-auto"
                            pending={resend.isPending}
                            onClick={() => resend.mutate({ id: l.id }, { onSuccess: () => (toast.success("Письмо поставлено в отправку"), onClose()) })}
                        >
                            Отправить повторно
                        </Button>
                    )}
                    {l && (l.awaitingEmail || l.status === "Failed") && (
                        <Button variant="outline" asChild>
                            <Link to="/parties/$partyId" params={{ partyId: String(l.clientId) }}>
                                Исправить адрес клиента
                            </Link>
                        </Button>
                    )}
                    <Button onClick={onClose}>Закрыть</Button>
                </>
            }
        >
            <ErrorBanner error={letter.error ?? resend.error} />
            {!l ? (
                !letter.error && <Skeleton className="h-72" />
            ) : (
                <div className="grid grid-cols-[minmax(0,1fr)_240px] gap-5">
                    <div className="flex min-w-0 flex-col gap-3">
                        {l.reason && l.status !== "Sent" && (
                            <div
                                className={cn(
                                    "rounded-[10px] border px-3.5 py-2.5 text-[13px] leading-[1.45]",
                                    l.status === "Failed" ? "border-orange-200 bg-orange-50 text-orange-900" : "bg-zinc-50 text-zinc-700",
                                )}
                            >
                                {l.status === "Queued" ? "Последняя попытка не удалась: " : l.status === "Failed" ? "Не доставлено: " : "Отменено: "}
                                {l.reason}
                                {l.status === "Skipped" && l.awaitingEmail && (
                                    <div className="mt-1 text-muted-foreground">
                                        Письмо уйдёт само, если почта у клиента появится в срок из настроек. Позже его можно отправить повторно: оно соберётся заново, условие
                                        подписки проверится ещё раз.
                                    </div>
                                )}
                            </div>
                        )}
                        {l.subject ? (
                            <article aria-label="Письмо" className="flex flex-col overflow-hidden rounded-[10px] border bg-card">
                                <div className="flex flex-col gap-0.5 border-b px-4 py-3 text-xs text-muted-foreground">
                                    <span>От: {settings.data ? `${settings.data.senderName} <${settings.data.senderAddress}>` : EMPTY}</span>
                                    <span>Кому: {l.recipient ?? EMPTY}</span>
                                    <span className="pt-1 text-sm font-semibold text-foreground">{l.subject}</span>
                                </div>
                                <div className="flex flex-col gap-3 px-4 py-4 text-[13px] leading-relaxed">
                                    {(l.body ?? "").split(/\n\s*\n/).map((p, i) => (
                                        <p key={i} className="whitespace-pre-wrap">
                                            {p}
                                        </p>
                                    ))}
                                </div>
                                {l.files.length > 0 && (
                                    <div className="flex flex-wrap gap-2 border-t px-4 py-2.5">
                                        {l.files.map((f) => (
                                            <button
                                                key={f.index}
                                                type="button"
                                                onClick={() => void download(getLetterDownloadFileUrl(l.id, f.index), f.name)}
                                                className="flex items-center gap-1.5 text-xs text-muted-foreground hover:text-foreground"
                                            >
                                                <Download className="size-3.5" aria-hidden />
                                                {f.name} · {formatSize(f.size)}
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
                        <p className="text-xs text-muted-foreground">Письмо хранится так, как ушло клиенту, и не меняется при правках шаблона. Адрес скрыт без права «pii.read».</p>
                    </div>
                    <aside className="flex flex-col gap-4 text-[13px]">
                        <section aria-label="Ход письма" className="flex flex-col gap-1.5">
                            <h3 className="text-xs text-muted-foreground">Что было</h3>
                            <ol className="flex list-decimal flex-col gap-1.5 pl-5">
                                {l.history.map((s, i) => (
                                    <li key={i} className={cn(l.status === "Failed" && i === l.history.length - 1 && "text-red-700")}>
                                        <span className="tabular">{short(s.at)}</span> · {s.text}
                                    </li>
                                ))}
                            </ol>
                        </section>
                        <section aria-label="Связано" className="flex flex-col gap-1.5">
                            <h3 className="text-xs text-muted-foreground">Связано</h3>
                            <Link to="/contracts/$contractId" params={{ contractId: String(l.contractId) }} className="underline">
                                Договор {l.contractNumber}
                            </Link>
                            <Link to="/parties/$partyId" params={{ partyId: String(l.clientId) }} className="underline">
                                {l.clientName}
                            </Link>
                            <Link to="/informing/subscriptions/$subscriptionId" params={{ subscriptionId: String(l.subscriptionId) }} className="underline">
                                Подписка «{l.subscriptionName}»
                            </Link>
                            <span className="text-xs text-muted-foreground">
                                {l.eventName}
                                {l.repeat > 0 && `, повтор ${l.repeat}`}
                                {l.attempts > 1 && ` · попыток ${l.attempts}`}
                            </span>
                        </section>
                    </aside>
                </div>
            )}
        </Modal>
    );
}
