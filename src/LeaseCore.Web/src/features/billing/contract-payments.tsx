import * as React from "react";
import { MoreHorizontal } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Pagination, paginate } from "@/components/common/pagination";
import { formatDate, formatMoney, formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Roles, useSession } from "@/lib/session";
import { PaymentStateBadge } from "./payments-page";
import { describeCharge, matchLabels, useAccount, usePaymentMutations, type AccountView, type AllocationView, type ChargeState, type ChargeView, type PaymentView } from "./api";

const chargeStates: Record<ChargeState, { label: string; tone: string }> = {
    Paid: { label: "Оплачено", tone: "bg-green-100 text-green-800" },
    Future: { label: "Будущее", tone: "bg-zinc-100 text-zinc-700" },
    Due: { label: "К оплате сегодня", tone: "bg-amber-50 text-amber-800 border border-amber-200" },
    Overdue: { label: "Просрочено", tone: "bg-red-50 text-red-800 border border-red-200" },
};

/** «16.10–14.11.2026» for a run of days, one date for a single day. */
function formatRange(from: string, to: string): string {
    if (from === to) return formatDate(from);
    const a = formatDate(from);
    const b = formatDate(to);
    return from.slice(0, 4) === to.slice(0, 4) ? `${a.slice(0, 5)}–${b}` : `${a}–${b}`;
}

const nextDay = (iso: string) => {
    const d = new Date(`${iso}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() + 1);
    return d.toISOString().slice(0, 10);
};

interface AllocationLine {
    key: string;
    what: string;
    note: string;
    amount: number;
}

/** A payment's allocations as the design shows them: a run of daily penalties is one line. */
function allocationLines(allocations: AllocationView[], penaltyRate: number): AllocationLine[] {
    const lines: AllocationLine[] = [];
    let run: { from: string; to: string; amount: number; id: number } | null = null;
    const flush = () => {
        if (!run) return;
        lines.push({ key: `p${run.id}`, what: `Пеня ${formatRange(run.from, run.to)}`, note: `${formatNumber(penaltyRate)} % в день от просроченного`, amount: run.amount });
        run = null;
    };
    for (const a of allocations) {
        if (a.chargeKind === "Penalty") {
            if (run && nextDay(run.to) === a.chargeDue) {
                run.to = a.chargeDue;
                run.amount += a.amount;
            } else {
                flush();
                run = { from: a.chargeDue, to: a.chargeDue, amount: a.amount, id: a.id };
            }
            continue;
        }
        flush();
        const late = a.chargeDue < a.date;
        const what = a.chargeKind === "Lease" ? `Платёж № ${a.chargeNumber} от ${formatDate(a.chargeDue)}` : describeCharge(a.chargeKind, a.chargeNumber, a.chargeDue, formatDate);
        const note = a.fromAdvance ? `зачтено из аванса ${formatDate(a.date)}` : late ? "просроченный остаток" : a.chargeDue > a.date ? "досрочно, по назначению" : "";
        lines.push({ key: String(a.id), what, note, amount: a.amount });
    }
    flush();
    return lines.map((l) => ({ ...l, amount: Math.round(l.amount * 100) / 100 }));
}

interface ChargeRow {
    key: string;
    what: string;
    note: string;
    dueLabel: string;
    amount: number;
    outstanding: number;
    state: ChargeState;
}

/** Charges for the table: a run of daily penalties in one state is one row. */
function chargeRows(charges: ChargeView[]): ChargeRow[] {
    const rows: (ChargeRow & { from: string; to: string; amounts: Set<number> })[] = [];
    for (const c of charges) {
        const last = rows.at(-1);
        if (c.kind === "Penalty" && last && last.key.startsWith("p") && last.state === c.state && nextDay(last.to) === c.dueDate) {
            last.to = c.dueDate;
            last.amount += c.amount;
            last.outstanding += c.outstanding;
            last.amounts.add(c.amount);
            continue;
        }
        rows.push({
            key: c.kind === "Penalty" ? `p${c.id}` : String(c.id),
            what: c.kind === "Penalty" ? "Пеня" : describeCharge(c.kind, c.number, c.dueDate, formatDate),
            note: c.kind === "Penalty" && c.penaltyBase !== null ? `${formatNumber(c.penaltyRate)} % от ${formatMoney(c.penaltyBase)}` : "",
            dueLabel: formatDate(c.dueDate),
            amount: c.amount,
            outstanding: c.outstanding,
            state: c.state,
            from: c.dueDate,
            to: c.dueDate,
            amounts: new Set([c.amount]),
        });
    }
    return rows.map((r) => {
        if (!r.key.startsWith("p") || r.from === r.to) return r;
        const days = Math.round((Date.parse(r.to) - Date.parse(r.from)) / 86_400_000) + 1;
        const note = r.amounts.size === 1 ? `ежедневно по ${formatMoney([...r.amounts][0])}, ${days} дн.` : `${days} дн.`;
        return { ...r, what: "Пени", note, amount: Math.round(r.amount * 100) / 100, outstanding: Math.round(r.outstanding * 100) / 100, dueLabel: formatRange(r.from, r.to) };
    });
}

/**
 * PAY-4, PAY-5, PAY-7, PAY-8 (design G5Pay): the balance on any date, each payment with where its money went, and the
 * charges. Nothing here is deleted: a reversal is a new record (PAY-7).
 */
export function ContractPayments({ contractId }: { contractId: number }) {
    const [on, setOn] = React.useState<string | null>(null);
    const account = useAccount(contractId, on);

    if (account.error) return <ErrorBanner error={account.error} />;
    if (account.isLoading) return <Skeleton className="h-64" />;
    if (!account.data) {
        return <EmptyState title="Лицевой счёт ещё не открыт">Счёт открывается, когда договор подписан; начисления берутся из графика платежей.</EmptyState>;
    }
    return <AccountPanel account={account.data} on={on} onDate={setOn} />;
}

function AccountPanel({ account, on, onDate }: { account: AccountView; on: string | null; onDate: (date: string | null) => void }) {
    const { balance } = account;
    const { has } = useSession();
    const [reversing, setReversing] = React.useState<PaymentView | null>(null);
    const [page, setPage] = React.useState(1);
    const date = balance.date;
    const payments = account.payments.filter((p) => p.valueDate <= date);
    const rows = React.useMemo(() => chargeRows(account.charges), [account.charges]);
    const nextDue = account.charges.find((c) => c.dueDate > date && c.kind !== "Penalty" && c.outstanding > 0)?.dueDate;
    const byn = (value: number | null) => (value === null ? "нет курса" : `(${formatMoney(value)} BYN)`);

    const cards = [
        { label: "Начислено", value: balance.charged, note: byn(balance.chargedByn), testId: "balance-charged" },
        { label: "Оплачено", value: balance.paid, note: `поступило ${formatMoney(balance.paidByn)} BYN`, testId: "balance-paid" },
        {
            label: "Просрочено",
            value: balance.overdue,
            note: balance.overdueSince ? `с ${formatDate(balance.overdueSince)} ${byn(balance.overdueByn)}` : byn(balance.overdueByn),
            testId: "balance-overdue",
            alert: balance.overdue > 0,
        },
        { label: "Аванс на лицевом счёте", value: balance.advance, note: byn(balance.advanceByn), testId: "balance-advance", highlight: true },
    ];

    return (
        <div className="flex max-w-[1100px] flex-col gap-6">
            <section aria-label="Сальдо" className="flex flex-col gap-3">
                <div className="flex items-center gap-3">
                    <label className="flex items-center gap-2 text-sm font-medium">
                        Сальдо на
                        <DateInput aria-label="Сальдо на дату" value={on ?? date} onValueChange={(v) => v && v !== date && onDate(v)} />
                    </label>
                    {on && (
                        <Button variant="ghost" size="sm" onClick={() => onDate(null)}>
                            На сегодня
                        </Button>
                    )}
                    <span className="text-[13px] text-muted-foreground">
                        суммы в {account.currency}
                        {account.currency !== "BYN" && (balance.rate !== null ? `, в скобках BYN по курсу ${formatNumber(balance.rate)} на ${formatDate(balance.rateDate)}` : ", курса на эту дату нет")}
                    </span>
                </div>
                <div className="grid grid-cols-4 gap-3">
                    {cards.map((c) => (
                        <div
                            key={c.label}
                            data-testid={c.testId}
                            className={cn("flex flex-col gap-1 rounded-lg border px-4 py-3.5", c.highlight && "border-indigo-200 bg-indigo-50", c.alert && "border-red-200 bg-red-50")}
                        >
                            <span className="text-[13px] text-muted-foreground">{c.label}</span>
                            <span className="tabular text-xl font-semibold" data-testid="amount">
                                {formatMoney(c.value)}
                            </span>
                            <span className="tabular text-xs text-muted-foreground">{c.note}</span>
                        </div>
                    ))}
                </div>
                {balance.debt > balance.overdue && balance.debt > 0 && (
                    <p className="text-[13px] text-muted-foreground" data-testid="balance-debt">
                        Всего к оплате на эту дату, с пенями: {formatMoney(balance.debt)} {account.currency}
                    </p>
                )}
            </section>

            <section aria-label="Платежи и разнесение" className="flex flex-col gap-3">
                <h2 className="text-base font-semibold">Платежи и разнесение</h2>
                {payments.length === 0 ? (
                    <p className="text-[13px] text-muted-foreground">Платежей по договору на эту дату нет.</p>
                ) : (
                    <ul className="flex flex-col gap-2">
                        {payments.map((p) => {
                            const allocations = p.allocations.filter((a) => a.date <= date);
                            const lines = allocationLines(allocations, account.penaltyRatePerDay);
                            const advance = p.reversedAt || p.contractAmount === null ? 0 : Math.round((p.contractAmount - allocations.reduce((s, a) => s + a.amount, 0)) * 100) / 100;
                            return (
                                <li key={p.id} className={cn("rounded-lg border", p.reversedAt && "bg-zinc-50")} data-testid="account-payment">
                                    <div className="flex items-center gap-3 px-4 py-2.5">
                                        <span className="tabular w-24 text-sm font-medium">{formatDate(p.valueDate)}</span>
                                        <span className={cn("tabular text-sm font-medium", p.reversedAt && "line-through")}>
                                            {formatMoney(p.amount)} {p.currency}
                                        </span>
                                        {p.contractAmount !== null && p.currency !== account.currency && p.contractRate && p.paymentRate && (
                                            <span className="tabular text-[13px] text-muted-foreground" title={`${p.currency} за 1 ${account.currency} по курсам НБ РБ на ${formatDate(p.rateDate)}`}>
                                                курс {formatNumber(Math.round((p.contractRate / p.paymentRate) * 10_000) / 10_000)} → {formatMoney(p.contractAmount)} {account.currency}
                                            </span>
                                        )}
                                        <span className="grow truncate text-[13px] text-muted-foreground" title={p.purpose}>
                                            {p.payerName}
                                            {p.matchedBy ? `, ${matchLabels[p.matchedBy]}` : ""}
                                        </span>
                                        <PaymentStateBadge state={p.state} />
                                        {has(Roles.Accountant) && !p.reversedAt && (
                                            <DropdownMenu>
                                                <DropdownMenuTrigger asChild>
                                                    <Button variant="ghost" size="icon" aria-label="Действия с платежом">
                                                        <MoreHorizontal />
                                                    </Button>
                                                </DropdownMenuTrigger>
                                                <DropdownMenuContent align="end">
                                                    <DropdownMenuItem onSelect={() => setReversing(p)}>Сторнировать</DropdownMenuItem>
                                                </DropdownMenuContent>
                                            </DropdownMenu>
                                        )}
                                    </div>
                                    {p.reversedAt ? (
                                        <p className="border-t px-4 py-2 text-[13px] text-muted-foreground">
                                            Сторнирован {formatDate(p.reversedAt)}
                                            {p.reversedByName ? `, ${p.reversedByName}` : ""}: {p.reversalReason}. Разнесение отменено сторнирующими записями ({p.reversals}).
                                        </p>
                                    ) : p.state === "AwaitingRate" ? (
                                        <p className="border-t px-4 py-2 text-[13px] text-amber-800">Нет курса {p.currency} на {formatDate(p.valueDate)}: платёж разнесётся, когда курс появится в НСИ.</p>
                                    ) : (
                                        <ul className="border-t py-1" aria-label="Разнесение">
                                            {lines.map((l) => (
                                                <li key={l.key} className="flex items-baseline gap-2 px-4 py-1 pl-8 text-[13px]" data-testid="allocation-line">
                                                    <span className="text-muted-foreground">↳</span>
                                                    <span>{l.what}</span>
                                                    <span className="grow text-xs text-muted-foreground">{l.note}</span>
                                                    <span className="tabular">{formatMoney(l.amount)}</span>
                                                </li>
                                            ))}
                                            {advance > 0 && (
                                                <li className="flex items-baseline gap-2 px-4 py-1 pl-8 text-[13px]" data-testid="allocation-line">
                                                    <span className="text-muted-foreground">↳</span>
                                                    <span>Аванс на лицевой счёт</span>
                                                    <span className="grow text-xs text-muted-foreground">{nextDue ? `будет зачтён ${formatDate(nextDue)}` : "зачтётся в следующий платёж"}</span>
                                                    <span className="tabular">{formatMoney(advance)}</span>
                                                </li>
                                            )}
                                        </ul>
                                    )}
                                </li>
                            );
                        })}
                    </ul>
                )}
                <p className="text-[13px] text-muted-foreground">
                    Очерёдность: {account.strategy === "ByPurpose" ? "сначала начисление из назначения платежа, затем " : ""}пени → просроченные → текущие. Переплата уходит в аванс и
                    зачитывается при наступлении следующего срока. Разнесения не удаляются: отмена оформляется сторнирующей записью из меню «⋯».
                </p>
            </section>

            <section aria-label="Начисления" className="flex flex-col gap-3">
                <h2 className="text-base font-semibold">Начисления</h2>
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead>Начисление</TableHead>
                            <TableHead className="w-44">Срок</TableHead>
                            <TableHead className="w-36 text-right">Сумма</TableHead>
                            <TableHead className="w-36 text-right">Остаток</TableHead>
                            <TableHead className="w-40">Статус</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {paginate(rows, page).map((r) => (
                            <TableRow key={r.key} data-testid="charge-row">
                                <TableCell>
                                    {r.what}
                                    {r.note && <span className="ml-2 text-xs text-muted-foreground">{r.note}</span>}
                                </TableCell>
                                <TableCell className="tabular">{r.dueLabel}</TableCell>
                                <TableCell className="tabular text-right">{formatMoney(r.amount)}</TableCell>
                                <TableCell className="tabular text-right">{r.outstanding > 0 ? formatMoney(r.outstanding) : "—"}</TableCell>
                                <TableCell>
                                    <Badge className={chargeStates[r.state].tone}>{chargeStates[r.state].label}</Badge>
                                </TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
                <Pagination total={rows.length} page={page} onPage={setPage} />
            </section>
            <ReverseDialog payment={reversing} onClose={() => setReversing(null)} />
        </div>
    );
}

/** PAY-7: a reversal needs a reason; the allocations get reversing records and the account is replayed. */
function ReverseDialog({ payment, onClose }: { payment: PaymentView | null; onClose: () => void }) {
    const { reverse } = usePaymentMutations();
    const [reason, setReason] = React.useState("");
    const errors = reverse.error instanceof ApiError ? reverse.error.fieldErrors : {};

    React.useEffect(() => {
        setReason("");
        reverse.reset();
    }, [payment?.id]);

    return (
        <Dialog open={payment !== null} onOpenChange={(open) => !open && onClose()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Сторнировать платёж?</DialogTitle>
                    <DialogDescription>
                        {payment && `${formatDate(payment.valueDate)} · ${payment.payerName} · ${formatMoney(payment.amount)} ${payment.currency}. `}
                        Его разнесение отменится сторнирующими записями, остальные платежи договора разнесутся заново. Записи не удаляются.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={reverse.error instanceof ApiError && reverse.error.status === 400 ? null : reverse.error} />
                <Field label="Причина" htmlFor="reverse-reason" error={errors.reason}>
                    <Textarea id="reverse-reason" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
                </Field>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        variant="destructive"
                        disabled={!reason.trim()}
                        pending={reverse.isPending}
                        onClick={() => payment && reverse.mutate({ id: payment.id, reason: reason.trim() }, { onSuccess: () => (toast.success("Платёж сторнирован"), onClose()) })}
                    >
                        Сторнировать
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
