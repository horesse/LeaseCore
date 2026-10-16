import * as React from "react";
import { useParams } from "@tanstack/react-router";
import { Printer } from "lucide-react";
import { useInvoiceGet } from "@/api/generated/invoices/invoices";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { EMPTY, formatDate, formatMoney } from "@/lib/format";
import { useSession } from "@/lib/session";
import { CancelInvoiceDialog, PaymentDialog } from "./dialogs";
import { InvoiceBadge, formatMonth } from "./invoice-table";

/** B5: the invoice as the company gets it, printable from the browser (the sidebar and the bars do not print). */
export function InvoicePage() {
    const { number } = useParams({ from: "/invoices/$number" });
    const session = useSession();
    const invoice = useInvoiceGet(number);
    const [dialog, setDialog] = React.useState<"pay" | "cancel" | null>(null);
    const close = (open: boolean) => !open && setDialog(null);
    const i = invoice.data;

    return (
        <div className="flex flex-col pb-8">
            <div className="print:hidden">
                <Breadcrumbs items={[{ label: "Счета", to: "/invoices" }, { label: number }]} />
            </div>
            <div className="flex flex-col gap-4 px-6 pt-5">
                <ErrorBanner error={invoice.error} />
                {!i ? (
                    !invoice.error && <Skeleton className="h-[600px] max-w-[820px] rounded-xl" />
                ) : (
                    <>
                        <div className="flex max-w-[820px] items-center gap-2 print:hidden">
                            <InvoiceBadge invoice={i} />
                            {i.status === "Paid" && (
                                <span className="text-[13px] text-muted-foreground">
                                    {formatDate(i.paidOn)}
                                    {i.reference && ` · ${i.reference}`} · {i.closedBy}
                                </span>
                            )}
                            {i.status === "Void" && <span className="text-[13px] text-muted-foreground">{i.reference}</span>}
                            <span className="grow" />
                            {session.subscriptions && i.status === "Issued" && (
                                <>
                                    <Button variant="outline" onClick={() => setDialog("cancel")}>
                                        Аннулировать
                                    </Button>
                                    <Button onClick={() => setDialog("pay")}>Отметить оплату</Button>
                                </>
                            )}
                            <Button variant="outline" onClick={() => window.print()}>
                                <Printer aria-hidden />
                                Печать
                            </Button>
                        </div>
                        <article className="flex max-w-[820px] flex-col gap-6 rounded-xl border bg-card px-10 py-9 text-[13.5px] print:border-0 print:px-0">
                            <header className="flex items-start justify-between gap-6">
                                <div className="flex flex-col gap-1">
                                    <h1 className="text-xl font-semibold">Счёт № {i.number}</h1>
                                    <span className="text-muted-foreground">
                                        от {formatDate(i.issuedOn)} · за {formatMonth(i.period)}
                                    </span>
                                </div>
                                <div className="flex flex-col items-end gap-0.5 text-right">
                                    <span className="font-semibold">LeaseCore</span>
                                    <span className="text-muted-foreground">Оплата до {formatDate(i.dueOn)}</span>
                                </div>
                            </header>
                            <dl className="grid grid-cols-[140px_1fr] gap-x-4 gap-y-1.5">
                                <dt className="text-muted-foreground">Плательщик</dt>
                                <dd className="font-medium">{i.payer?.name ?? i.tenantName}</dd>
                                <dt className="text-muted-foreground">УНП</dt>
                                <dd>{i.payer?.unp ?? EMPTY}</dd>
                                <dt className="text-muted-foreground">Адрес</dt>
                                <dd>{i.payer?.address ?? EMPTY}</dd>
                                <dt className="text-muted-foreground">Расчётный счёт</dt>
                                <dd className="font-mono text-xs">{i.payer?.account ?? EMPTY}</dd>
                                <dt className="text-muted-foreground">Арендатор</dt>
                                <dd>
                                    {i.tenantName} <span className="font-mono text-xs text-muted-foreground">{i.tenantId}</span>
                                </dd>
                            </dl>
                            <table className="w-full border-collapse">
                                <thead>
                                    <tr className="border-b text-left text-xs text-muted-foreground">
                                        <th className="w-10 py-2 font-medium">№</th>
                                        <th className="py-2 font-medium">Наименование</th>
                                        <th className="py-2 text-right font-medium">Сумма без НДС, BYN</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {i.lines.map((l, n) => (
                                        <tr key={n} className="border-b">
                                            <td className="py-2 text-muted-foreground">{n + 1}</td>
                                            <td className="py-2">{l.text}</td>
                                            <td className="py-2 text-right font-mono text-[13px]">{formatMoney(l.amount)}</td>
                                        </tr>
                                    ))}
                                </tbody>
                                <tfoot>
                                    <tr>
                                        <td />
                                        <td className="pt-3 text-right text-muted-foreground">Итого без НДС</td>
                                        <td className="pt-3 text-right font-mono text-[13px]">{formatMoney(i.net)}</td>
                                    </tr>
                                    <tr>
                                        <td />
                                        <td className="py-1 text-right text-muted-foreground">НДС 20%</td>
                                        <td className="py-1 text-right font-mono text-[13px]">{formatMoney(i.vat)}</td>
                                    </tr>
                                    <tr>
                                        <td />
                                        <td className="text-right font-semibold">Всего к оплате</td>
                                        <td className="text-right font-mono font-semibold">{formatMoney(i.total)}</td>
                                    </tr>
                                </tfoot>
                            </table>
                            <p className="text-xs text-muted-foreground">
                                В назначении платежа укажите номер счёта. Если счёт не оплачен в срок, после льготного периода работа компании в LeaseCore
                                приостанавливается до оплаты; данные сохраняются.
                            </p>
                        </article>
                    </>
                )}
            </div>
            {i && dialog === "pay" && <PaymentDialog invoice={i} open onOpenChange={close} />}
            {i && dialog === "cancel" && <CancelInvoiceDialog invoice={i} open onOpenChange={close} />}
        </div>
    );
}
