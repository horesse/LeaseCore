import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Plus, Send } from "lucide-react";
import { toast } from "sonner";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { useProducts } from "@/features/products/api";
import { EMPTY, formatMoment } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useSubscriptionList, useSubscriptionSummary } from "@/api/generated/informing/informing";
import type { InformingEvent } from "@/api/generated/model";
import { describeWhen, modeLabels, useCatalog, useLetterMutations } from "./api";
import { InformingHeader } from "./layout";

/** Groups of the filter over the table: the events a user thinks of together. */
const groups: { label: string; events: InformingEvent[] }[] = [
    { label: "Договор", events: ["ContractConcluded", "RevisionSigned", "ContractStatusChanged", "ContractEnds"] },
    { label: "Платежи", events: ["PaymentDue", "PaymentReceived", "AccountWentOverdue"] },
];

export function useCanManageInforming() {
    const { has } = useSession();
    return has(Roles.ReferenceAdmin) || has(Roles.ProductOwner);
}

function Card({ label, value, note, alert }: { label: string; value: React.ReactNode; note?: React.ReactNode; alert?: boolean }) {
    return (
        <div className={cn("flex flex-col gap-0.5 rounded-[10px] border px-4 py-3", alert && "border-red-200 bg-red-50")}>
            <span className="text-xs text-muted-foreground">{label}</span>
            <span className="text-xl font-semibold tabular">{value}</span>
            {note && <span className="text-xs text-muted-foreground">{note}</span>}
        </div>
    );
}

/**
 * Informing (Администрирование → Информирование): the subscriptions to the events of a contract that write to clients,
 * with the state of the queue over them. Staff read; a reference administrator or a product owner keeps them.
 */
export function SubscriptionsPage() {
    const subscriptions = useSubscriptionList();
    const summary = useSubscriptionSummary();
    const catalog = useCatalog();
    const products = useProducts();
    const navigate = useNavigate();
    const canManage = useCanManageInforming();
    const { sendQueue } = useLetterMutations();
    const [group, setGroup] = React.useState<string | null>(null);
    const definitions = new Map((catalog.data?.events ?? []).map((e) => [e.event, e]));
    const productNames = new Map((products.data ?? []).map((p) => [p.id, p.name]));
    const rows = (subscriptions.data ?? []).filter((s) => !group || groups.find((g) => g.label === group)!.events.includes(s.event));
    const s = summary.data;

    return (
        <>
            <InformingHeader title="Подписки на события" note="Кому, когда и что отправлять по почте при событиях договора">
                {canManage && (
                    <>
                        <Button
                            variant="outline"
                            pending={sendQueue.isPending}
                            disabled={!s?.waitingBatch}
                            onClick={() => sendQueue.mutate(undefined, { onSuccess: (r) => toast.success(`Отправляем писем из очереди: ${r.released}`) })}
                        >
                            <Send aria-hidden /> Отправить очередь сейчас
                        </Button>
                        <Button asChild>
                            <Link to="/informing/subscriptions/new">
                                <Plus aria-hidden /> Новая подписка
                            </Link>
                        </Button>
                    </>
                )}
            </InformingHeader>
            <div className="flex flex-col gap-4 px-6 pt-5 pb-6">
                <ErrorBanner error={subscriptions.error ?? summary.error ?? sendQueue.error} />
                <div className="grid grid-cols-4 gap-3" aria-label="Сводка">
                    <Card label="Активных подписок" value={s ? `${s.enabled} из ${s.subscriptions}` : EMPTY} note={s && s.subscriptions > s.enabled ? `выключено: ${s.subscriptions - s.enabled}` : undefined} />
                    <Card label="Отправлено сегодня" value={s?.sentToday ?? EMPTY} />
                    <Card label="В очереди пакета" value={s?.waitingBatch ?? EMPTY} note={s?.nextBatchAt ? `следующая рассылка ${formatMoment(s.nextBatchAt)}` : undefined} />
                    <Card
                        label="Ошибки отправки"
                        value={s?.failed ?? EMPTY}
                        alert={!!s?.failed}
                        note={
                            s?.failed ? (
                                <Link to="/informing/letters" search={{ status: "Failed" }} className="underline">
                                    смотреть в журнале
                                </Link>
                            ) : undefined
                        }
                    />
                </div>
                <div className="flex items-center gap-2" role="group" aria-label="События">
                    {[{ label: "Все", count: subscriptions.data?.length ?? 0 }, ...groups.map((g) => ({ label: g.label, count: (subscriptions.data ?? []).filter((x) => g.events.includes(x.event)).length }))].map((chip) => {
                        const active = (chip.label === "Все" && !group) || chip.label === group;
                        return (
                            <button
                                key={chip.label}
                                type="button"
                                aria-pressed={active}
                                onClick={() => setGroup(chip.label === "Все" ? null : chip.label)}
                                className={cn(
                                    "h-[30px] rounded-full border px-3 text-[13px]",
                                    active ? "border-zinc-900 bg-zinc-900 text-zinc-50" : "bg-background hover:bg-accent",
                                )}
                            >
                                {chip.label} <span className={active ? "text-zinc-400" : "text-muted-foreground"}>{chip.count}</span>
                            </button>
                        );
                    })}
                </div>
                {subscriptions.isLoading ? (
                    <Skeleton className="h-40" />
                ) : rows.length === 0 ? (
                    <EmptyState title={group ? "В этой группе подписок нет" : "Подписок пока нет"}>
                        {canManage && <span>Создайте подписку: выберите событие, условие и шаблон письма.</span>}
                    </EmptyState>
                ) : (
                    <Table aria-label="Подписки">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Подписка</TableHead>
                                <TableHead>Когда</TableHead>
                                <TableHead className="w-24">Режим</TableHead>
                                <TableHead>Продукты</TableHead>
                                <TableHead>Вложения</TableHead>
                                <TableHead className="w-40">Последняя отправка</TableHead>
                                <TableHead className="w-28">Статус</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((r) => (
                                <TableRow
                                    key={r.id}
                                    className="cursor-pointer"
                                    onClick={() => void navigate({ to: "/informing/subscriptions/$subscriptionId", params: { subscriptionId: String(r.id) } })}
                                >
                                    <TableCell>
                                        <Link
                                            to="/informing/subscriptions/$subscriptionId"
                                            params={{ subscriptionId: String(r.id) }}
                                            className="font-medium hover:underline"
                                            onClick={(e) => e.stopPropagation()}
                                        >
                                            {r.name}
                                        </Link>
                                        <div className="text-xs text-muted-foreground">{r.eventName}</div>
                                    </TableCell>
                                    <TableCell>
                                        {describeWhen(definitions.get(r.event), r.offsetDays, r.workingDaysOnly)}
                                        {r.condition && <div className="text-xs text-muted-foreground">если {r.condition}</div>}
                                    </TableCell>
                                    <TableCell>
                                        <Badge variant={r.mode === "Urgent" ? "warning" : "outline"}>{modeLabels[r.mode]}</Badge>
                                    </TableCell>
                                    <TableCell className="text-[13px]">
                                        {r.productIds.length === 0 ? "Все продукты" : r.productIds.map((id) => productNames.get(id) ?? `№${id}`).join(", ")}
                                        {r.excludedProductIds.length > 0 && <div className="text-xs text-muted-foreground">кроме {r.excludedProductIds.map((id) => productNames.get(id) ?? `№${id}`).join(", ")}</div>}
                                    </TableCell>
                                    <TableCell className="text-[13px]">{r.attachments ? `${r.attachments} ${r.attachments === 1 ? "файл" : "файла"}` : EMPTY}</TableCell>
                                    <TableCell className="text-[13px] tabular">
                                        {r.lastSentAt ? formatMoment(r.lastSentAt) : EMPTY}
                                        {r.sent > 0 && <div className="text-xs text-muted-foreground">всего {r.sent}</div>}
                                    </TableCell>
                                    <TableCell>{r.enabled ? <Badge variant="success">Включена</Badge> : <Badge>Выключена</Badge>}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
                <p className="text-[13px] text-muted-foreground">
                    Письма уходят клиентам договоров. Условия проверяются в момент отправки: оплаченный платёж напоминания не получит. Срочные письма уходят сразу,
                    пакетные копятся до ближайшей рассылки.
                </p>
            </div>
        </>
    );
}

