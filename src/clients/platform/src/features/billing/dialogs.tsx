import * as React from "react";
import { toast } from "sonner";
import { useInvoiceCancel, useInvoicePay } from "@/api/generated/invoices/invoices";
import { useSubscriptionAddCharge, useSubscriptionSetPayer } from "@/api/generated/subscriptions/subscriptions";
import type { InvoiceDto, Payer } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Textarea } from "@/components/ui/textarea";
import { formatDate, formatMoney, parseDate, parseNumber, today } from "@/lib/format";

/** A payment or a correction changes the subscription, the invoices, the company's status and the overview. */
export function useBillingRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/tenants", "/api/invoices", "/api/overview", "/api/journal");
}

interface Props {
    open: boolean;
    onOpenChange: (open: boolean) => void;
}

/** W5 «Оплата»: the money came on a day; a company held for this invoice works again. */
export function PaymentDialog({ invoice, open, onOpenChange }: Props & { invoice: InvoiceDto }) {
    const refresh = useBillingRefresh();
    const pay = useInvoicePay({ mutation: { onSuccess: refresh } });
    const [date, setDate] = React.useState(formatDate(today()));
    const [reference, setReference] = React.useState("");
    const paidOn = parseDate(date);

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Оплата счёта {invoice.number}</DialogTitle>
                    <DialogDescription>
                        {invoice.tenantName} · {formatMoney(invoice.total)} BYN с НДС, срок {formatDate(invoice.dueOn)}. Если компания приостановлена из-за
                        этого счёта и других просроченных нет, она снова заработает.
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="payment-form"
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (!paidOn) return;
                        pay.mutate(
                            {
                                number: invoice.number,
                                data: {
                                    paidOn,
                                    reference: reference.trim() || null,
                                },
                            },
                            {
                                onSuccess: () => (toast.success(`Счёт ${invoice.number} оплачен`), onOpenChange(false)),
                            },
                        );
                    }}
                >
                    <Field
                        label="Дата оплаты"
                        htmlFor="paid-on"
                        hint="ДД.ММ.ГГГГ, не позже сегодняшней."
                        error={date && !paidOn ? "Нет такой даты." : pay.error?.fieldErrors.paidOn}
                    >
                        <Input id="paid-on" value={date} onChange={(e) => setDate(e.target.value)} placeholder="ДД.ММ.ГГГГ" required />
                    </Field>
                    <Field label="Платёжное поручение" htmlFor="payment-reference" hint="Номер и дата из выписки банка, попадёт в журнал.">
                        <Input
                            id="payment-reference"
                            value={reference}
                            onChange={(e) => setReference(e.target.value)}
                            maxLength={200}
                            placeholder="п/п 128 от 14.10.2026"
                        />
                    </Field>
                    <ErrorBanner error={pay.error && !pay.error.fieldErrors.paidOn ? pay.error : null} />
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="payment-form" disabled={!paidOn} pending={pay.isPending}>
                        Отметить оплату
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** An invoice issued by mistake: nothing to pay; the correction goes into the next one. */
export function CancelInvoiceDialog({ invoice, open, onOpenChange }: Props & { invoice: InvoiceDto }) {
    const refresh = useBillingRefresh();
    const cancel = useInvoiceCancel({ mutation: { onSuccess: refresh } });
    const [reason, setReason] = React.useState("");

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Аннулировать счёт {invoice.number}?</DialogTitle>
                    <DialogDescription>
                        Счёт остаётся в истории со статусом «Аннулирован», платить по нему не нужно. Ежедневный биллинг выставит счёт за этот месяц заново.
                    </DialogDescription>
                </DialogHeader>
                <Field label="Причина" htmlFor="cancel-reason" hint="Попадёт в журнал платформы." error={cancel.error?.fieldErrors.reason}>
                    <Textarea id="cancel-reason" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
                </Field>
                <ErrorBanner error={cancel.error && !cancel.error.fieldErrors.reason ? cancel.error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        variant="destructive"
                        disabled={reason.trim().length === 0}
                        pending={cancel.isPending}
                        onClick={() =>
                            cancel.mutate(
                                {
                                    number: invoice.number,
                                    data: { reason: reason.trim() },
                                },
                                {
                                    onSuccess: () => (toast.success(`Счёт ${invoice.number} аннулирован`), onOpenChange(false)),
                                },
                            )
                        }
                    >
                        Аннулировать
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** A correction of finance into the next invoice: a discount with a minus, a charge with a plus. */
export function ChargeDialog({ tenantId, open, onOpenChange }: Props & { tenantId: string }) {
    const refresh = useBillingRefresh();
    const add = useSubscriptionAddCharge({ mutation: { onSuccess: refresh } });
    const [text, setText] = React.useState("");
    const [amountText, setAmountText] = React.useState("");
    const amount = parseNumber(amountText);

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Корректировка в следующий счёт</DialogTitle>
                    <DialogDescription>
                        Строка войдёт в ближайший счёт без НДС, НДС посчитается на итог. Пока счёт не выставлен, её можно убрать.
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="charge-form"
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (amount === null) return;
                        add.mutate(
                            {
                                id: tenantId,
                                data: { text: text.trim(), amount },
                            },
                            {
                                onSuccess: () => (toast.success("Корректировка добавлена"), onOpenChange(false)),
                            },
                        );
                    }}
                >
                    <Field label="Строка счёта" htmlFor="charge-text" error={add.error?.fieldErrors.text}>
                        <Input
                            id="charge-text"
                            value={text}
                            onChange={(e) => setText(e.target.value)}
                            maxLength={200}
                            placeholder="Скидка за простой 12.10.2026"
                            required
                        />
                    </Field>
                    <Field
                        label="Сумма, BYN без НДС"
                        htmlFor="charge-amount"
                        hint="Скидка со знаком минус."
                        error={amountText && amount === null ? "Число, например −100 или 250,50." : add.error?.fieldErrors.amount}
                    >
                        <Input
                            id="charge-amount"
                            inputMode="decimal"
                            value={amountText}
                            onChange={(e) => setAmountText(e.target.value.replace("−", "-"))}
                            required
                        />
                    </Field>
                    <ErrorBanner error={add.error && !add.error.fieldErrors.text && !add.error.fieldErrors.amount ? add.error : null} />
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="charge-form" disabled={amount === null || amount === 0 || text.trim() === ""} pending={add.isPending}>
                        Добавить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The requisites invoices are made out to. */
export function PayerDialog({ tenantId, payer, open, onOpenChange }: Props & { tenantId: string; payer: Payer | null | undefined }) {
    const refresh = useBillingRefresh();
    const save = useSubscriptionSetPayer({ mutation: { onSuccess: refresh } });
    const [form, setForm] = React.useState({
        name: payer?.name ?? "",
        unp: payer?.unp ?? "",
        address: payer?.address ?? "",
        account: payer?.account ?? "",
        email: payer?.email ?? "",
    });
    const set = (key: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [key]: e.target.value });
    const errors = save.error?.fieldErrors ?? {};

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[560px]">
                <DialogHeader>
                    <DialogTitle>Плательщик</DialogTitle>
                    <DialogDescription>Реквизиты попадают в новые счета. Выставленные счета не меняются.</DialogDescription>
                </DialogHeader>
                <form
                    id="payer-form"
                    className="grid grid-cols-2 gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        save.mutate(
                            {
                                id: tenantId,
                                data: {
                                    name: form.name.trim(),
                                    unp: form.unp || null,
                                    address: form.address || null,
                                    account: form.account || null,
                                    email: form.email || null,
                                },
                            },
                            {
                                onSuccess: () => (toast.success("Плательщик сохранён"), onOpenChange(false)),
                            },
                        );
                    }}
                >
                    <Field label="Организация" htmlFor="payer-name" error={errors.name} className="col-span-2">
                        <Input id="payer-name" value={form.name} onChange={set("name")} maxLength={300} required placeholder="ООО «Брест Лизинг»" />
                    </Field>
                    <Field label="УНП" htmlFor="payer-unp" error={errors.unp}>
                        <Input id="payer-unp" value={form.unp} onChange={set("unp")} inputMode="numeric" maxLength={9} placeholder="9 цифр" />
                    </Field>
                    <Field label="Почта для счетов" htmlFor="payer-email" error={errors.email}>
                        <Input id="payer-email" type="email" value={form.email} onChange={set("email")} maxLength={200} />
                    </Field>
                    <Field label="Юридический адрес" htmlFor="payer-address" error={errors.address} className="col-span-2">
                        <Input id="payer-address" value={form.address} onChange={set("address")} maxLength={500} />
                    </Field>
                    <Field label="Расчётный счёт" htmlFor="payer-account" error={errors.account} className="col-span-2">
                        <Input
                            id="payer-account"
                            value={form.account}
                            onChange={set("account")}
                            maxLength={100}
                            placeholder="BY00 XXXX 0000 0000 0000 0000 0000"
                        />
                    </Field>
                </form>
                <ErrorBanner error={save.error && Object.keys(errors).length === 0 ? save.error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="payer-form" pending={save.isPending}>
                        Сохранить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
