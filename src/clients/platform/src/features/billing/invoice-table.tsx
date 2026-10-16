import * as React from "react";
import { Link } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import type { InvoiceDto } from "@/api/generated/model";
import { EmptyState } from "@/components/common/empty-state";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney } from "@/lib/format";
import { invoiceStatusNames } from "@/lib/labels";
import { cn } from "@/lib/utils";
import { CancelInvoiceDialog, PaymentDialog } from "./dialogs";

const monthNames = ["январь", "февраль", "март", "апрель", "май", "июнь", "июль", "август", "сентябрь", "октябрь", "ноябрь", "декабрь"];

/** «октябрь 2026» of a month's first day. */
export function formatMonth(iso: string) {
    const [y, m] = iso.split("-").map(Number);
    return `${monthNames[m - 1]} ${y}`;
}

/** Выставлен, просрочен, оплачен, аннулирован: the state finance acts on. */
export function InvoiceBadge({ invoice }: { invoice: Pick<InvoiceDto, "status" | "overdue"> }) {
    const overdue = invoice.status === "Issued" && invoice.overdue;
    return (
        <span
            className={cn(
                "inline-flex h-[22px] items-center rounded-full px-2 text-xs font-medium",
                overdue && "bg-red-100 text-red-800 dark:bg-red-950 dark:text-red-200",
                invoice.status === "Issued" && !overdue && "bg-amber-100 text-amber-900 dark:bg-amber-950 dark:text-amber-200",
                invoice.status === "Paid" && "bg-emerald-100 text-emerald-800 dark:bg-emerald-950 dark:text-emerald-200",
                invoice.status === "Void" && "bg-muted text-muted-foreground line-through",
            )}
        >
            {overdue ? "Просрочен" : invoiceStatusNames[invoice.status]}
        </span>
    );
}

type Action = { kind: "pay" | "cancel"; invoice: InvoiceDto };

/** The invoices of one company (T7) or of all (the list of finance), with the payment and the cancellation. */
export function InvoiceTable({ invoices, showTenant, canPay }: { invoices: InvoiceDto[]; showTenant: boolean; canPay: boolean }) {
    const [action, setAction] = React.useState<Action | null>(null);
    const close = (open: boolean) => !open && setAction(null);

    if (invoices.length === 0) {
        return <EmptyState title="Счетов нет">Первый счёт выставится после пробного периода, дальше 1-го числа каждого месяца.</EmptyState>;
    }

    return (
        <>
            <Table>
                <TableHeader>
                    <TableRow>
                        <TableHead>Счёт</TableHead>
                        {showTenant && <TableHead>Арендатор</TableHead>}
                        <TableHead>Период</TableHead>
                        <TableHead>Выставлен</TableHead>
                        <TableHead>Срок</TableHead>
                        <TableHead className="text-right">Сумма с НДС</TableHead>
                        <TableHead>Статус</TableHead>
                        {canPay && <TableHead className="w-12" />}
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {invoices.map((i) => (
                        <TableRow key={i.number} data-invoice={i.number} className="h-12">
                            <TableCell>
                                <Link to="/invoices/$number" params={{ number: i.number }} className="font-mono text-[13px] font-medium hover:underline">
                                    {i.number}
                                </Link>
                            </TableCell>
                            {showTenant && (
                                <TableCell>
                                    <Link to="/tenants/$id" params={{ id: i.tenantId }} search={{ tab: "subscription" }} className="hover:underline">
                                        {i.tenantName}
                                    </Link>
                                </TableCell>
                            )}
                            <TableCell>{formatMonth(i.period)}</TableCell>
                            <TableCell>{formatDate(i.issuedOn)}</TableCell>
                            <TableCell className={cn(i.overdue && i.status === "Issued" && "font-medium text-red-700")}>{formatDate(i.dueOn)}</TableCell>
                            <TableCell className="text-right font-mono text-[13px]">{formatMoney(i.total)}</TableCell>
                            <TableCell>
                                <span className="flex flex-col gap-0.5">
                                    <InvoiceBadge invoice={i} />
                                    {i.status === "Paid" && (
                                        <span className="text-xs text-muted-foreground">
                                            {formatDate(i.paidOn)}
                                            {i.reference && ` · ${i.reference}`}
                                        </span>
                                    )}
                                </span>
                            </TableCell>
                            {canPay && (
                                <TableCell className="text-right">
                                    {i.status === "Issued" && (
                                        <DropdownMenu>
                                            <DropdownMenuTrigger asChild>
                                                <Button variant="ghost" size="icon" aria-label={`Действия со счётом ${i.number}`}>
                                                    <MoreHorizontal aria-hidden />
                                                </Button>
                                            </DropdownMenuTrigger>
                                            <DropdownMenuContent align="end">
                                                <DropdownMenuItem
                                                    onSelect={() =>
                                                        setAction({
                                                            kind: "pay",
                                                            invoice: i,
                                                        })
                                                    }
                                                >
                                                    Отметить оплату
                                                </DropdownMenuItem>
                                                <DropdownMenuItem
                                                    className="text-destructive"
                                                    onSelect={() =>
                                                        setAction({
                                                            kind: "cancel",
                                                            invoice: i,
                                                        })
                                                    }
                                                >
                                                    Аннулировать
                                                </DropdownMenuItem>
                                            </DropdownMenuContent>
                                        </DropdownMenu>
                                    )}
                                </TableCell>
                            )}
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            {action?.kind === "pay" && <PaymentDialog invoice={action.invoice} open onOpenChange={close} />}
            {action?.kind === "cancel" && <CancelInvoiceDialog invoice={action.invoice} open onOpenChange={close} />}
        </>
    );
}
