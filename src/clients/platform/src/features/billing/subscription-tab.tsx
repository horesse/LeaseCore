import * as React from "react";
import { toast } from "sonner";
import { X } from "lucide-react";
import { useSubscriptionGet, useSubscriptionRemoveCharge } from "@/api/generated/subscriptions/subscriptions";
import type { QuotaExtraDto, QuotaUseDto, SubscriptionDto } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { EMPTY, formatDate, formatMoment, formatMoney } from "@/lib/format";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { ChargeDialog, PayerDialog, QuotaExtraDialog, RemoveQuotaExtraDialog, useBillingRefresh } from "./dialogs";
import { InvoiceTable, formatMonth } from "./invoice-table";
import { QuotaActions, QuotaGrid } from "./quotas";

function Panel({ title, action, children, className }: { title: string; action?: React.ReactNode; children: React.ReactNode; className?: string }) {
    return (
        <section className={cn("flex flex-col rounded-xl border bg-card", className)}>
            <header className="flex h-12 items-center justify-between border-b px-5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {action}
            </header>
            {children}
        </section>
    );
}

function Rows({ rows }: { rows: [string, React.ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[170px_1fr] gap-x-4 gap-y-2.5 px-5 py-4 text-[13px]">
            {rows.map(([label, value]) => (
                <React.Fragment key={label}>
                    <dt className="text-muted-foreground">{label}</dt>
                    <dd className="min-w-0 break-words">{value ?? EMPTY}</dd>
                </React.Fragment>
            ))}
        </dl>
    );
}

/** The invoice the daily billing will issue next: its lines and totals as they stand today. */
function ExpectedInvoice({ s }: { s: SubscriptionDto }) {
    const e = s.expected;
    if (!e) return <p className="px-5 py-4 text-[13px] text-muted-foreground">Счетов не будет: компания не платит в своём статусе.</p>;
    return (
        <div className="flex flex-col px-5 py-4 text-[13px]">
            <p className="mb-2 text-muted-foreground">
                За {formatMonth(e.month)}, выставится {formatDate(e.month)}, оплата в течение {s.paymentTermDays} дней.
            </p>
            {e.lines.map((l, i) => (
                <div key={i} className="flex justify-between gap-4 border-b border-dashed py-1.5 last:border-0">
                    <span>{l.text}</span>
                    <span className="font-mono text-xs">{formatMoney(l.amount)}</span>
                </div>
            ))}
            <div className="mt-2 flex justify-between text-muted-foreground">
                <span>НДС 20%</span>
                <span className="font-mono text-xs">{formatMoney(e.vat)}</span>
            </div>
            <div className="flex justify-between font-semibold">
                <span>Итого с НДС</span>
                <span className="font-mono">{formatMoney(e.total)} BYN</span>
            </div>
        </div>
    );
}

type Dialog = "payer" | "charge" | { kind: "quota"; quota: QuotaUseDto; extra?: QuotaExtraDto } | { kind: "quota-remove"; extra: QuotaExtraDto };

/**
 * T7 «Подписка»: the plan and its period, the payer, the next invoice and its corrections, the invoices, the quotas with
 * the company's additions to them (<c>quotaExtras</c> of its card).
 */
export function SubscriptionTab({ tenantId, quotaExtras = [] }: { tenantId: string; quotaExtras?: QuotaExtraDto[] }) {
    const session = useSession();
    const subscription = useSubscriptionGet(tenantId);
    const refresh = useBillingRefresh();
    const remove = useSubscriptionRemoveCharge({
        mutation: { onSuccess: refresh },
    });
    const [dialog, setDialog] = React.useState<Dialog | null>(null);
    const close = (open: boolean) => !open && setDialog(null);
    const s = subscription.data;

    if (subscription.error) return <ErrorBanner error={subscription.error} />;
    if (!s) return <Skeleton className="h-96 rounded-xl" />;

    const canEdit = session.subscriptions && s.status !== "Deleted";
    const unpaid = s.invoices.filter((i) => i.status === "Issued");

    return (
        <div className="flex flex-col gap-4">
            {s.hold && (
                <div
                    role="alert"
                    className="rounded-xl border border-red-200 bg-red-50 px-5 py-3.5 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950 dark:text-red-200"
                >
                    <span className="font-medium">Не оплачен счёт {s.hold.number}</span> на {formatMoney(s.hold.total)} BYN, срок был {formatDate(s.hold.dueOn)}
                    . После {s.graceDays} дней льготного периода компания приостанавливается, оплата возвращает её в работу сама.
                </div>
            )}
            <div className="grid grid-cols-3 items-start gap-4">
                <Panel title="Тариф">
                    <Rows
                        rows={[
                            ["Тариф", `${s.planName} · ${s.priceFrom ? "от " : ""}${formatMoney(s.planPrice)} BYN`],
                            ["Докуплено", s.addOns.length === 0 ? EMPTY : s.addOns.map((a) => `${a.name} (${formatMoney(a.monthlyPrice)})`).join(", ")],
                            ["В месяц без НДС", <span className="font-medium">{formatMoney(s.monthlyAmount)} BYN</span>],
                            ["Период", `${formatDate(s.periodStart)} – ${formatDate(s.periodEnd)}`],
                            ["Платит с", s.payingSince ? formatDate(s.payingSince) : s.trialEndsOn ? `после пробного, ${formatDate(s.trialEndsOn)}` : EMPTY],
                            ["Льготный период", `${s.graceDays} дн. после срока оплаты`],
                        ]}
                    />
                </Panel>
                <Panel
                    title="Плательщик"
                    action={
                        canEdit && (
                            <Button size="sm" variant="ghost" onClick={() => setDialog("payer")}>
                                {s.payer ? "Изменить" : "Указать"}
                            </Button>
                        )
                    }
                >
                    {s.payer ? (
                        <Rows
                            rows={[
                                ["Организация", s.payer.name],
                                ["УНП", s.payer.unp],
                                ["Адрес", s.payer.address],
                                ["Расчётный счёт", s.payer.account && <span className="font-mono text-xs">{s.payer.account}</span>],
                                ["Почта для счетов", s.payer.email],
                            ]}
                        />
                    ) : (
                        <p className="px-5 py-4 text-[13px] text-muted-foreground">Реквизитов нет: счета выставляются на название компании.</p>
                    )}
                </Panel>
                <Panel
                    title="Следующий счёт"
                    action={
                        canEdit && (
                            <Button size="sm" variant="ghost" onClick={() => setDialog("charge")}>
                                Корректировка
                            </Button>
                        )
                    }
                >
                    <ExpectedInvoice s={s} />
                    {s.charges.length > 0 && (
                        <ul className="flex flex-col border-t px-5 py-3 text-[13px]">
                            <li className="pb-1 text-xs text-muted-foreground">Войдут в него</li>
                            {s.charges.map((c) => (
                                <li key={c.id} className="flex items-center justify-between gap-2 py-1" data-charge={c.id}>
                                    <span className="min-w-0">
                                        {c.text}
                                        <span className="block text-xs text-muted-foreground">
                                            {formatMoment(c.at)} · {c.by}
                                        </span>
                                    </span>
                                    <span className="flex items-center gap-1">
                                        <span className="font-mono text-xs">{formatMoney(c.amount)}</span>
                                        {canEdit && (
                                            <Button
                                                size="icon"
                                                variant="ghost"
                                                className="size-7"
                                                aria-label={`Убрать «${c.text}»`}
                                                onClick={() =>
                                                    remove.mutate(
                                                        {
                                                            id: tenantId,
                                                            chargeId: c.id,
                                                        },
                                                        {
                                                            onSuccess: () => toast.success("Корректировка убрана"),
                                                        },
                                                    )
                                                }
                                            >
                                                <X className="size-3.5" aria-hidden />
                                            </Button>
                                        )}
                                    </span>
                                </li>
                            ))}
                        </ul>
                    )}
                    <ErrorBanner error={remove.error} />
                </Panel>
            </div>
            <Panel title={unpaid.length > 0 ? `Счета · к оплате ${formatMoney(unpaid.reduce((sum, i) => sum + i.total, 0))} BYN` : "Счета"}>
                <div className="p-4">
                    <InvoiceTable invoices={s.invoices} showTenant={false} canPay={canEdit} />
                </div>
            </Panel>
            <Panel title={`Квоты · ${s.measuredAt ? `замер ${formatMoment(s.measuredAt)}` : "ещё не измерены"}`}>
                {s.quotas.length > 0 ? (
                    <QuotaGrid
                        quotas={s.quotas}
                        extras={quotaExtras}
                        actions={
                            canEdit
                                ? (quota, extra) => (
                                      <QuotaActions
                                          extra={extra}
                                          onAdd={() => setDialog({ kind: "quota", quota, extra })}
                                          onRemove={() => extra && setDialog({ kind: "quota-remove", extra })}
                                      />
                                  )
                                : undefined
                        }
                    />
                ) : (
                    <p className="px-5 py-4 text-[13px] text-muted-foreground">Тариф ничего не ограничивает.</p>
                )}
            </Panel>

            {dialog === "payer" && <PayerDialog tenantId={tenantId} payer={s.payer} open onOpenChange={close} />}
            {dialog === "charge" && <ChargeDialog tenantId={tenantId} open onOpenChange={close} />}
            {typeof dialog === "object" && dialog?.kind === "quota" && (
                <QuotaExtraDialog tenantId={tenantId} quota={dialog.quota} extra={dialog.extra} open onOpenChange={close} />
            )}
            {typeof dialog === "object" && dialog?.kind === "quota-remove" && <RemoveQuotaExtraDialog tenantId={tenantId} extra={dialog.extra} open onOpenChange={close} />}
        </div>
    );
}
