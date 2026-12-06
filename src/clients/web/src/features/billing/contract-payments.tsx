import { SectionPanel } from "@/components/common/page-header";
import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { ChevronRight, MoreHorizontal } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dropdown } from "antd";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { PAGE_SIZE, Pagination, paginate } from "@/components/common/pagination";
import { formatDate, formatMoment, formatMoney, formatNumber, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { getReconciliationDocxUrl, getReconciliationPdfUrl } from "@/api/generated/billing/billing";
import type { AccountView, AllocationView, AnnulledChargeView, ChargeState, ChargeView, FxDifference, PaymentView, ReplayView } from "@/api/generated/model";
import { describeCharge, useAccount, usePaymentMutations, useReconciliation } from "./api";

const DAY = 86_400_000;
const days = (from: string, to: string) => Math.round((Date.parse(to) - Date.parse(from)) / DAY);
const cents = (value: number) => Math.round(value * 100) / 100;

const nextDay = (iso: string) => new Date(Date.parse(`${iso}T00:00:00Z`) + DAY).toISOString().slice(0, 10);

/** «16.10–14.11.2026» for a run of days, one date for a single day. */
function formatRange(from: string, to: string): string {
    if (from === to) return formatDate(from);
    const a = formatDate(from);
    const b = formatDate(to);
    return from.slice(0, 4) === to.slice(0, 4) ? `${a.slice(0, 5)}–${b}` : `${a}–${b}`;
}

/** A rate as the design shows it: «3,4500». */
const formatRate = (value: number) => value.toFixed(4).replace(".", ",");

const tones = {
    orange: "bg-amber-100 text-amber-800",
    green: "bg-green-100 text-green-800",
    indigo: "bg-blue-100 text-blue-800",
    zinc: "bg-zinc-100 text-zinc-700",
    amber: "bg-amber-50 text-amber-800 border border-amber-200",
    red: "bg-red-50 text-red-800 border border-red-200",
    muted: "border text-muted-foreground line-through",
};

/** What the payment turned out to be (design G5Pay): partial, full, full with arrears, an overpayment. */
function paymentKind(p: PaymentView, allocations: AllocationView[]): { label: string; tone: string } {
    if (p.reversedAt) return { label: "Сторнирован", tone: tones.muted };
    switch (p.state) {
        case "AwaitingRate":
            return { label: "Нет курса", tone: tones.amber };
        case "Advance":
            return { label: "Переплата", tone: tones.indigo };
        case "Partial":
            return { label: "Частичный", tone: tones.orange };
        default: {
            const late = allocations.some((a) => a.chargeKind === "Penalty" || (!a.fromAdvance && a.chargeDue < a.date));
            return { label: late ? "Полный с просрочкой" : "Полный", tone: tones.green };
        }
    }
}

interface Line {
    key: string;
    what: string;
    note: string;
    amount: number;
}

/**
 * A payment's allocations in the design's words: a run of daily penalties is one line, an overdue rest says how late
 * it is, a partial one what of the charge it closed. <paramref>paidAfter</paramref>: each allocation's charge paid in
 * total once it is made.
 */
function allocationLines(allocations: AllocationView[], charges: Map<number, ChargeView>, paidAfter: Map<number, number>, rate: number): Line[] {
    const lines: Line[] = [];
    let run: { from: string; to: string; amount: number; bases: Set<number>; id: number } | null = null;
    const flush = () => {
        if (!run) return;
        const count = days(run.from, run.to) + 1;
        const note =
            run.bases.size === 1
                ? `${formatNumber(rate)} % в день × ${formatMoney([...run.bases][0])} × ${count} дн.`
                : `${formatNumber(rate)} % в день от просроченного, ${count} дн.`;
        lines.push({ key: `p${run.id}`, what: `Пеня ${formatRange(run.from, run.to)}`, note, amount: cents(run.amount) });
        run = null;
    };
    for (const a of allocations) {
        if (a.chargeKind === "Penalty") {
            const base = charges.get(a.chargeId)?.penaltyBase ?? 0;
            if (run && nextDay(run.to) === a.chargeDue) {
                run.to = a.chargeDue;
                run.amount += a.amount;
                run.bases.add(base);
            } else {
                flush();
                run = { from: a.chargeDue, to: a.chargeDue, amount: a.amount, bases: new Set([base]), id: a.id };
            }
            continue;
        }
        flush();
        const charge = charges.get(a.chargeId);
        const paid = paidAfter.get(a.id) ?? a.amount;
        const name = a.chargeKind === "Lease" ? `Платёж № ${a.chargeNumber}` : describeCharge(a.chargeKind, a.chargeNumber, a.chargeDue, formatDate);
        let what = a.chargeKind === "Lease" ? `${name} от ${formatDate(a.chargeDue)}` : name;
        let note = "";
        if (!a.fromAdvance && a.chargeDue < a.date) {
            if (paid > a.amount) what = `${name}, просроченный остаток`;
            note = `просрочка ${days(a.chargeDue, a.date)} дн.`;
        } else if (charge && paid < charge.amount) {
            note = `закрыто ${formatMoney(paid)} из ${formatMoney(charge.amount)}`;
        } else if (a.fromAdvance) {
            note = `зачтено из аванса ${formatDate(a.date)}`;
        } else if (a.chargeDue > a.date) {
            note = "досрочно, по назначению";
        }
        lines.push({ key: String(a.id), what, note, amount: a.amount });
    }
    flush();
    return lines;
}

interface ChargeRow {
    key: string;
    /** The charges the row stands for: one, or a run of daily penalties. */
    ids: number[];
    paid: number;
    what: string;
    note: string;
    due: string;
    amount: number;
    label: string;
    tone: string;
}

const chargeStates: Record<ChargeState, { label: string; penalty: string; tone: string }> = {
    Paid: { label: "Оплачен", penalty: "Оплачена", tone: tones.green },
    Future: { label: "Будущий", penalty: "Будущая", tone: tones.zinc },
    Due: { label: "К оплате", penalty: "К оплате", tone: tones.amber },
    Overdue: { label: "Просрочен", penalty: "Просрочена", tone: tones.red },
};

/** Charges for the table (design G5Pay): a run of daily penalties in one state is one row. */
function chargeRows(charges: ChargeView[], lastPaid: Map<number, string>, nextDue: string | undefined, advance: number): ChargeRow[] {
    const rows: ChargeRow[] = [];
    let run: { from: string; to: string; amount: number; paid: number; amounts: Set<number>; state: ChargeState; id: number; ids: number[] } | null = null;
    const flush = () => {
        if (!run) return;
        const count = days(run.from, run.to) + 1;
        rows.push({
            key: `p${run.id}`,
            ids: run.ids,
            paid: cents(run.paid),
            what: "Пеня",
            note: run.amounts.size === 1 ? `ежедневно по ${formatMoney([...run.amounts][0])}` : `${count} дн.`,
            due: run.from === run.to ? formatDate(run.from) : formatRange(run.from, run.to),
            amount: cents(run.amount),
            label: chargeStates[run.state].penalty,
            tone: chargeStates[run.state].tone,
        });
        run = null;
    };
    for (const c of charges) {
        if (c.kind === "Penalty") {
            if (run && run.state === c.state && nextDay(run.to) === c.dueDate) {
                run.to = c.dueDate;
                run.amount += c.amount;
                run.paid += c.paid;
                run.amounts.add(c.amount);
                run.ids.push(c.id);
            } else {
                flush();
                run = { from: c.dueDate, to: c.dueDate, amount: c.amount, paid: c.paid, amounts: new Set([c.amount]), state: c.state, id: c.id, ids: [c.id] };
            }
            continue;
        }
        flush();
        const paidOn = lastPaid.get(c.id);
        let note = "";
        if (c.state === "Paid" && paidOn && paidOn > c.dueDate) note = `оплачен с просрочкой ${days(c.dueDate, paidOn)} дн.`;
        else if (c.outstanding > 0 && c.paid > 0) note = `оплачено ${formatMoney(c.paid)} из ${formatMoney(c.amount)}`;
        else if (c.dueDate === nextDue && advance > 0) note = `аванс ${formatMoney(Math.min(advance, c.outstanding))} зачтётся`;
        rows.push({
            key: String(c.id),
            ids: [c.id],
            paid: c.paid,
            what: describeCharge(c.kind, c.number, c.dueDate, formatDate),
            note,
            due: formatDate(c.dueDate),
            amount: c.amount,
            label: chargeStates[c.state].label,
            tone: chargeStates[c.state].tone,
        });
    }
    flush();
    return rows;
}

/**
 * PAY-4, PAY-5, PAY-7, PAY-8 (design G5Pay): the balance on any date, each payment with where its money went, and the
 * charges. Nothing here is deleted: a reversal is a new record (PAY-7).
 */
export function ContractPayments({ contractId }: { contractId: number }) {
    const [on, setOn] = React.useState<string | null>(null);
    const [known, setKnown] = React.useState<string | null>(null);
    const account = useAccount(contractId, on, known);
    const [last, setLast] = React.useState<AccountView | null>(null);
    React.useEffect(() => {
        if (account.data) setLast(account.data);
    }, [account.data]);

    // A «known» date before the account was opened is refused: the controls stay, with the error under them.
    const shown = account.data ?? (account.error ? last : null);
    if (account.isLoading) return <Skeleton className="h-64" />;
    if (!shown) {
        if (account.error) return <ErrorBanner error={account.error} />;
        return <EmptyState title="Лицевой счёт ещё не открыт">Счёт открывается, когда договор подписан; начисления берутся из графика платежей.</EmptyState>;
    }
    return <AccountPanel account={shown} error={account.data ? null : account.error} on={on} onDate={setOn} known={known} onKnown={setKnown} />;
}

interface PanelProps {
    account: AccountView;
    error: unknown;
    on: string | null;
    onDate: (date: string | null) => void;
    known: string | null;
    onKnown: (date: string | null) => void;
}

function AccountPanel({ account, error, on, onDate, known, onKnown }: PanelProps) {
    const { balance } = account;
    const history = account.knownOn !== null;
    const [reversing, setReversing] = React.useState<PaymentView | null>(null);
    const [details, setDetails] = React.useState<PaymentView | null>(null);
    const [refunding, setRefunding] = React.useState(false);
    const [reconciling, setReconciling] = React.useState(false);
    const [page, setPage] = React.useState(1);
    // A picked payment lights up the charges it closed (вне ТЗ, design «Платежи и начисления 50/50»).
    const [picked, setPicked] = React.useState<number | null>(null);
    const date = balance.date;
    const payments = account.payments.filter((p) => p.valueDate <= date);

    const { charges, paidAfter, lastPaid } = React.useMemo(() => {
        const charges = new Map(account.charges.map((c) => [c.id, c]));
        const all = account.payments.flatMap((p) => p.allocations).filter((a) => a.date <= date);
        all.sort((a, b) => (a.date === b.date ? a.id - b.id : a.date < b.date ? -1 : 1));
        const total = new Map<number, number>();
        const paidAfter = new Map<number, number>();
        const lastPaid = new Map<number, string>();
        for (const a of all) {
            const sum = cents((total.get(a.chargeId) ?? 0) + a.amount);
            total.set(a.chargeId, sum);
            paidAfter.set(a.id, sum);
            lastPaid.set(a.chargeId, a.date);
        }
        return { charges, paidAfter, lastPaid };
    }, [account, date]);

    const nextDue = account.charges.find((c) => c.dueDate > date && c.kind !== "Penalty" && c.outstanding > 0)?.dueDate;
    const rows = React.useMemo(() => chargeRows(account.charges, lastPaid, nextDue, balance.advance), [account.charges, lastPaid, nextDue, balance.advance]);
    const pickedPayment = account.payments.find((p) => p.id === picked && p.valueDate <= date) ?? null;
    const covered = React.useMemo(() => {
        const sums = new Map<number, number>();
        for (const a of pickedPayment?.allocations ?? []) if (a.date <= date) sums.set(a.chargeId, cents((sums.get(a.chargeId) ?? 0) + a.amount));
        return sums;
    }, [pickedPayment, date]);
    const coveredBy = (row: ChargeRow) => cents(row.ids.reduce((sum, id) => sum + (covered.get(id) ?? 0), 0));
    const pick = (payment: PaymentView) => {
        const next = picked === payment.id ? null : payment.id;
        setPicked(next);
        if (next === null) return;
        const ids = new Set(payment.allocations.filter((a) => a.date <= date).map((a) => a.chargeId));
        const first = rows.findIndex((r) => r.ids.some((id) => ids.has(id)));
        if (first >= 0) setPage(Math.floor(first / PAGE_SIZE) + 1);
    };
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
        <div className="flex flex-col gap-4">
            <SectionPanel title="Сальдо">
                <div className="flex flex-wrap items-center gap-2.5 text-[13px]">
                    <label htmlFor="balance-on" className="font-medium">
                        Сальдо на
                    </label>
                    <DateInput id="balance-on" aria-label="Сальдо на дату" className="h-8 w-[120px] px-2.5 text-[13px]" value={on ?? date} onValueChange={(v) => v && v !== date && onDate(v)} />
                    {on && (
                        <Button variant="ghost" size="sm" onClick={() => onDate(null)}>
                            На сегодня
                        </Button>
                    )}
                    <label className="ml-2 flex items-center gap-2">
                        <Switch checked={known !== null} onCheckedChange={(v) => onKnown(v ? (on ?? date) : null)} aria-label="Как мы знали на дату" />
                        как мы знали на
                    </label>
                    {known !== null && (
                        <DateInput id="balance-known" aria-label="Знали на дату" className="h-8 w-[120px] px-2.5 text-[13px]" value={known} onValueChange={(v) => v && onKnown(v)} />
                    )}
                    <Button variant="outline" size="sm" className="order-last ml-auto" onClick={() => setReconciling(true)}>
                        Акт сверки
                    </Button>
                    <span className="text-muted-foreground">
                        суммы в {account.currency}
                        {account.currency !== "BYN" && (balance.rate !== null ? `, в скобках BYN по курсу ${formatRate(balance.rate)} на ${formatDate(balance.rateDate)}` : ", курса на эту дату нет")}
                    </span>
                </div>
                <ErrorBanner error={error} />
                {history && (
                    <p className="border border-amber-200 bg-amber-50 px-4 py-2.5 text-[13px] text-amber-900" data-testid="known-note">
                        Как лицевой счёт выглядел в конце дня {formatDate(account.knownOn)}: без того, что записано позже (допсоглашения задним числом, переразнесения, сторно,
                        платежи, внесённые позже).
                    </p>
                )}
                <div className="grid grid-cols-4 gap-3">
                    {cards.map((c) => (
                        <div
                            key={c.label}
                            data-testid={c.testId}
                            className={cn("flex min-w-0 flex-col gap-1 border px-4 py-3", c.alert ? "border-red-200 bg-red-50" : c.highlight ? "border-blue-200 bg-blue-50" : "bg-zinc-50")}
                        >
                            <span className="text-xs text-muted-foreground">{c.label}</span>
                            <span className="mono text-[17px] font-medium" data-testid="amount">
                                {formatMoney(c.value)}
                            </span>
                            <span className="tabular text-xs text-muted-foreground">{c.note}</span>
                        </div>
                    ))}
                </div>
                {account.actions.includes("Refund") && !history && on === null && balance.advance > 0 && (
                    <Button variant="outline" size="sm" className="self-start" onClick={() => setRefunding(true)}>
                        Вернуть переплату
                    </Button>
                )}
                {account.refunds.length > 0 && (
                    <div className="flex flex-col gap-1 text-[13px]" data-testid="refunds">
                        {account.refunds.map((r) => (
                            <span key={r.id} className="text-muted-foreground">
                                Возврат переплаты {formatDate(r.date)}: <span className="tabular text-foreground">{formatMoney(r.amount)} {account.currency}</span>
                                {account.currency !== "BYN" && ` (${formatMoney(r.bynAmount)} BYN)`} · {r.reason}
                                {r.createdByName ? ` · ${r.createdByName}` : ""}
                            </span>
                        ))}
                    </div>
                )}
                {balance.debt > balance.overdue && balance.debt > 0 && (
                    <p className="text-[13px] text-muted-foreground" data-testid="balance-debt">
                        Всего к оплате на эту дату, с пенями: {formatMoney(balance.debt)} {account.currency}
                    </p>
                )}
            </SectionPanel>

            {account.currencyClause && <ClauseCharges account={account} />}
            {account.replays.length > 0 && <Replays replays={account.replays} currency={account.currency} />}

            <div className="grid grid-cols-1 items-start gap-4 xl:grid-cols-2">
                <SectionPanel title="Платежи и разнесение">
                    {payments.length > 0 && <p className="text-[13px] text-muted-foreground">Выберите платёж, чтобы увидеть, что он закрыл.</p>}
                    {payments.length === 0 && <p className="text-[13px] text-muted-foreground">Платежей по договору на эту дату нет.</p>}
                    {payments.map((p) => {
                        const allocations = p.allocations.filter((a) => a.date <= date);
                        const lines = allocationLines(allocations, charges, paidAfter, account.penaltyRatePerDay);
                        const advance = p.reversedAt || p.contractAmount === null ? 0 : cents(p.contractAmount - (p.refunded ?? 0) - allocations.reduce((s, a) => s + a.amount, 0));
                        const kind = paymentKind(p, allocations);
                        const open = p.id === picked;
                        return (
                            <div
                                key={p.id}
                                className={cn("overflow-hidden  border", open && "border-blue-300 ring-1 ring-blue-200")}
                                data-testid="account-payment"
                            >
                                <div className={cn("flex items-center gap-2 pr-2", open ? "border-b bg-blue-50" : "bg-card")}>
                                    <button
                                        type="button"
                                        aria-expanded={open}
                                        data-testid="payment-toggle"
                                        onClick={() => pick(p)}
                                        className="flex min-w-0 grow items-center gap-3 px-4 py-3 text-left hover:bg-zinc-50/80"
                                    >
                                        <ChevronRight className={cn("size-4 shrink-0 text-muted-foreground ", open && "rotate-90")} aria-hidden />
                                        <span className="tabular font-medium">{formatDate(p.valueDate)}</span>
                                        <span className="flex min-w-0 flex-col">
                                            <span className={cn("tabular font-medium", p.reversedAt && "line-through")}>
                                                {formatMoney(p.amount)} {p.currency}
                                            </span>
                                            {p.contractAmount !== null && p.currency !== account.currency && p.contractRate && p.paymentRate ? (
                                                <span className="tabular text-xs text-muted-foreground" title={`${p.currency} за 1 ${account.currency} по курсу НБ РБ на ${formatDate(p.rateDate)}`}>
                                                    курс {formatRate(p.contractRate / p.paymentRate)} → {formatMoney(p.contractAmount)} {account.currency}
                                                </span>
                                            ) : p.source === "Split" ? (
                                                <span className="text-xs text-muted-foreground">часть платежа, разделённого по договорам</span>
                                            ) : null}
                                        </span>
                                        <span className="ml-auto" />
                                        <Badge className={kind.tone} data-testid="payment-kind">
                                            {kind.label}
                                        </Badge>
                                    </button>
                                    <Dropdown trigger={["click"]} placement="bottomRight" menu={{ items: [
                                        { key: "details", label: "Детали платежа", onClick: () => setDetails(p) },
                                        ...(p.actions.includes("Reverse") && !history
                                            ? [{ key: "reverse", label: "Сторнировать", onClick: () => setReversing(p) }] : []),
                                    ] }}>
                                        <Button variant="ghost" size="icon" className="size-7 text-muted-foreground" aria-label="Действия с платежом">
                                            <MoreHorizontal />
                                        </Button>
                                    </Dropdown>
                                </div>
                                {!open ? null : p.reversedAt ? (
                                    <p className="px-4 py-2.5 text-[13px] text-muted-foreground">
                                        Сторнирован {formatDate(p.reversedAt)}
                                        {p.reversedByName ? `, ${p.reversedByName}` : ""}: {p.reversalReason}. Разнесение отменено сторнирующими записями ({p.reversals}).
                                    </p>
                                ) : p.state === "AwaitingRate" ? (
                                    <p className="px-4 py-2.5 text-[13px] text-amber-800">Нет курса {p.currency} на {formatDate(p.valueDate)}: платёж разнесётся, когда курс появится в НСИ.</p>
                                ) : (
                                    <Table className="w-full border-collapse text-[13px]" aria-label="Разнесение">
                                        <TableBody className="[&_tr:last-child]:border-0">
                                            {lines.map((l) => (
                                                <TableRow key={l.key} className="h-9 border-b border-zinc-100" data-testid="allocation-line">
                                                    <TableCell className="w-5 pl-4 text-zinc-400">↳</TableCell>
                                                    <TableCell className="px-2">{l.what}</TableCell>
                                                    <TableCell className="px-2 text-xs text-muted-foreground">{l.note}</TableCell>
                                                    <TableCell className="tabular pr-4 pl-2 text-right font-medium">{formatMoney(l.amount)}</TableCell>
                                                </TableRow>
                                            ))}
                                            {p.refunded !== undefined && p.refunded > 0 && (
                                                <TableRow className="h-9 border-b border-zinc-100" data-testid="allocation-line">
                                                    <TableCell className="w-5 pl-4 text-zinc-400">↳</TableCell>
                                                    <TableCell className="px-2">Возвращено клиенту</TableCell>
                                                    <TableCell className="px-2 text-xs text-muted-foreground">переплата</TableCell>
                                                    <TableCell className="tabular pr-4 pl-2 text-right font-medium">{formatMoney(p.refunded)}</TableCell>
                                                </TableRow>
                                            )}
                                            {advance > 0 && (
                                                <TableRow className="h-9 border-b border-zinc-100" data-testid="allocation-line">
                                                    <TableCell className="w-5 pl-4 text-zinc-400">↳</TableCell>
                                                    <TableCell className="px-2">Аванс на лицевой счёт</TableCell>
                                                    <TableCell className="px-2 text-xs text-muted-foreground">{nextDue ? `будет зачтён ${formatDate(nextDue)}` : "зачтётся в следующий платёж"}</TableCell>
                                                    <TableCell className="tabular pr-4 pl-2 text-right font-medium">{formatMoney(advance)}</TableCell>
                                                </TableRow>
                                            )}
                                        </TableBody>
                                    </Table>
                                )}
                            </div>
                        );
                    })}
                    <p className="text-xs leading-normal text-muted-foreground">
                        Очерёдность: {account.strategy === "ByPurpose" ? "сначала начисление из назначения платежа, затем " : ""}пени → просроченные → текущие. Переплата уходит в аванс и
                        зачитывается при наступлении следующего срока. Разнесения не удаляются: отмена оформляется сторнирующей записью из меню «⋯».
                    </p>
                </SectionPanel>

                <SectionPanel title="Начисления">
                    <p className="text-[13px] text-muted-foreground" data-testid="charges-hint">
                        {pickedPayment ? `Подсвечено, что закрыл платёж ${formatDate(pickedPayment.valueDate)}` : "Все начисления по сроку"}
                    </p>
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Срок</TableHead>
                                <TableHead>Начисление</TableHead>
                                <TableHead className="text-right">Сумма</TableHead>
                                <TableHead className="text-right">Оплачено</TableHead>
                                <TableHead>Статус</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {paginate(rows, page).map((r) => {
                                const part = pickedPayment ? coveredBy(r) : 0;
                                return (
                                    <TableRow
                                        key={r.key}
                                        className={cn("h-11", part > 0 && "bg-blue-50 hover:bg-blue-50", pickedPayment && part === 0 && "opacity-55")}
                                        data-testid="charge-row"
                                        data-covered={part > 0 || undefined}
                                    >
                                        <TableCell className="tabular whitespace-nowrap">{r.due}</TableCell>
                                        <TableCell>
                                            <div className="flex flex-col">
                                                <span>{r.what}</span>
                                                {part > 0 ? (
                                                    <span className="text-[11px] font-medium text-blue-700">
                                                        ← {formatMoney(part)} из платежа {formatDate(pickedPayment!.valueDate)}
                                                    </span>
                                                ) : (
                                                    r.note && <span className="text-[11px] text-muted-foreground">{r.note}</span>
                                                )}
                                            </div>
                                        </TableCell>
                                        <TableCell className="tabular text-right">{formatMoney(r.amount)}</TableCell>
                                        <TableCell className="tabular text-right text-zinc-600">{r.paid > 0 ? formatMoney(r.paid) : "—"}</TableCell>
                                        <TableCell>
                                            <Badge className={r.tone}>{r.label}</Badge>
                                        </TableCell>
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                    <Pagination total={rows.length} page={page} onPage={setPage} />
                    {account.annulled.length > 0 && <AnnulledCharges charges={account.annulled} />}
                </SectionPanel>
            </div>
            {account.fxDifferences.length > 0 && <FxDifferences lines={account.fxDifferences} currency={account.currency} />}
            {details && <PaymentDetails payment={details} currency={account.currency} onClose={() => setDetails(null)} />}
            <ReverseDialog payment={reversing} onClose={() => setReversing(null)} />
            <RefundDialog open={refunding} account={account} onClose={() => setRefunding(false)} />
            <ReconciliationDialog open={reconciling} account={account} onClose={() => setReconciling(false)} />
        </div>
    );
}

function ClauseCharges({ account }: { account: AccountView }) {
    const [page, setPage] = React.useState(1);
    const charges = new Map(account.charges.map((charge) => [charge.id, charge]));
    const rows = account.currencyClause ?? [];
    const amount = (value: number | null) => value === null ? "—" : formatMoney(value);
    return <SectionPanel title="Валютная оговорка">
        <p className="text-sm text-muted-foreground">
            Оплата в BYN по курсу НБ РБ на дату платежа. Начисления и остатки ведутся в {account.currency}.
            {account.balance.rate != null && ` На ${formatDate(account.balance.date)} курс ${formatRate(account.balance.rate)} BYN.`}
        </p>
        <Table>
            <TableHeader><TableRow>{["Срок", "Начисление", account.currency, "Курс начисления", "Начислено, BYN", "Остаток, BYN", "Разница по остатку, BYN"]
                .map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
            <TableBody>{paginate(rows, page, 12).map((row) => {
                const charge = charges.get(row.chargeId);
                if (!charge) return null;
                return <TableRow key={row.chargeId}>
                    <TableCell>{formatDate(charge.dueDate)}</TableCell>
                    <TableCell>{describeCharge(charge.kind, charge.number, charge.dueDate, formatDate)}</TableCell>
                    <TableCell className="tabular">{formatMoney(charge.amount)}</TableCell>
                    <TableCell className="tabular">{row.dueRate == null ? "—" : formatRate(row.dueRate)}</TableCell>
                    <TableCell className="tabular">{amount(row.bynAtDue)}</TableCell>
                    <TableCell className="tabular">{amount(row.bynOutstanding)}</TableCell>
                    <TableCell className="tabular">{amount(row.bynRemeasurement)}</TableCell>
                </TableRow>;
            })}</TableBody>
        </Table>
        <Pagination total={rows.length} page={page} size={12} onPage={setPage} />
    </SectionPanel>;
}

function PaymentDetails({ payment, currency, onClose }: { payment: PaymentView; currency: string; onClose: () => void }) {
    const { paymentRate, contractRate, contractAmount } = payment;
    return <Modal open onClose={onClose} title={`Платёж от ${formatDate(payment.valueDate)}`}
        footer={<Button variant="outline" onClick={onClose}>Закрыть</Button>}>
        <dl className="grid grid-cols-2 gap-3 text-sm">
            <dt className="text-muted-foreground">Плательщик</dt><dd>{payment.payerName}</dd>
            <dt className="text-muted-foreground">Поступило</dt><dd className="tabular">{formatMoney(payment.amount)} {payment.currency}</dd>
            <dt className="text-muted-foreground">Назначение</dt><dd className="wrap-anywhere">{payment.purpose || "—"}</dd>
            <dt className="text-muted-foreground">В валюте договора</dt>
            <dd className="tabular">{contractAmount === null ? "Ожидает курса" : `${formatMoney(contractAmount)} ${currency}`}</dd>
        </dl>
        {payment.currency !== currency && paymentRate != null && contractRate != null && contractAmount != null && <SectionPanel title="Как рассчитали курс">
            <p className="text-sm">Дата курса в учёте {formatDate(payment.rateDate)}</p>
            <dl className="grid grid-cols-2 gap-2 text-sm">
                <dt>За 1 {payment.currency}</dt><dd className="tabular">{formatRate(paymentRate)} BYN</dd>
                <dt>За 1 {currency} с учётом условий договора</dt><dd className="tabular">{formatRate(contractRate)} BYN</dd>
            </dl>
            <p className="mono text-sm">{formatMoney(payment.amount)} × {formatRate(paymentRate)} ÷ {formatRate(contractRate)} ≈ {formatMoney(contractAmount)} {currency}</p>
        </SectionPanel>}
        {payment.currency === currency && <p className="text-sm text-muted-foreground">Платёж поступил в валюте договора.</p>}
    </Modal>;
}

/** PAY-6: the scheduled charges later revisions replaced; kept, struck through, with the revision that did it. */
function AnnulledCharges({ charges }: { charges: AnnulledChargeView[] }) {
    const [open, setOpen] = React.useState(false);
    const [page, setPage] = React.useState(1);
    return (
        <div className="flex flex-col gap-2">
            <Button variant="ghost" size="sm" className="self-start px-0 text-muted-foreground" onClick={() => setOpen((o) => !o)} aria-expanded={open}>
                {open ? "Скрыть аннулированные" : `Аннулированные начисления (${charges.length})`}
            </Button>
            {open && (
                <>
                    <Table aria-label="Аннулированные начисления">
                        <TableBody>
                            {paginate(charges, page).map((c) => (
                                <TableRow key={c.id} className="h-10 text-muted-foreground" data-testid="annulled-charge">
                                    <TableCell>
                                        <div className="flex flex-col">
                                            <span className="line-through">{describeCharge(c.kind, c.number, c.dueDate, formatDate)}</span>
                                            <span className="text-[11px]">
                                                {c.revisionNumber ? `заменено редакцией ${c.revisionNumber}` : "аннулировано"}, {formatMoment(c.annulledAt)}
                                            </span>
                                        </div>
                                    </TableCell>
                                    <TableCell className="tabular whitespace-nowrap">{formatDate(c.dueDate)}</TableCell>
                                    <TableCell className="tabular text-right line-through">{formatMoney(c.amount)}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                    <Pagination total={charges.length} page={page} onPage={setPage} />
                </>
            )}
        </div>
    );
}

const replayCauses: Record<ReplayView["cause"], (r: ReplayView) => string> = {
    Revision: (r) => `Допсоглашение задним числом: редакция ${r.revisionNumber ?? ""}`.trim(),
    Payment: () => "Платёж задним числом",
    PaymentReversal: () => "Сторно платежа",
    Job: () => "Пересчёт: курс или пени",
};

/**
 * PAY-6: the history of re-allocations, newest first. Each says what moved it and from what date, what was reversed
 * and allocated again, and what it did to the overdue amount and the advance.
 */
function Replays({ replays, currency }: { replays: ReplayView[]; currency: string }) {
    const change = (before: number, after: number) => (before === after ? formatMoney(after) : `${formatMoney(before)} → ${formatMoney(after)}`);
    return (
        <SectionPanel title="Переразнесения">
            <Table>
                <TableHeader>
                    <TableRow>
                        <TableHead>Когда и почему</TableHead>
                        <TableHead>С даты</TableHead>
                        <TableHead>Что изменилось</TableHead>
                        <TableHead className="text-right">Просрочка, {currency}</TableHead>
                        <TableHead className="text-right">Аванс, {currency}</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {replays.map((r) => (
                        <TableRow key={r.id} data-testid="replay" className="align-top">
                            <TableCell className="py-2.5">
                                <div className="flex flex-col">
                                    <span data-testid="replay-cause">{replayCauses[r.cause](r)}</span>
                                    <span className="text-[11px] text-muted-foreground">записано {formatMoment(r.createdAt)}</span>
                                </div>
                            </TableCell>
                            <TableCell className="tabular py-2.5 whitespace-nowrap">{formatDate(r.from)}</TableCell>
                            <TableCell className="py-2.5 text-[13px]">
                                <ul className="flex flex-col gap-0.5" data-testid="replay-changes">
                                    {r.cause === "Revision" && (
                                        <li>
                                            Начисления: аннулировано {r.chargesAnnulled}, по новому графику {r.chargesAdded}
                                        </li>
                                    )}
                                    <li>
                                        Разнесения: сторнировано {r.allocationsReversed} на {formatMoney(r.amountReversed)}, заново {r.allocationsMade} на {formatMoney(r.amountAllocated)}
                                    </li>
                                    {(r.penaltiesAnnulled > 0 || r.penaltiesAccrued > 0) && (
                                        <li>
                                            Пени: аннулировано {r.penaltiesAnnulled} дн., начислено {r.penaltiesAccrued} дн.
                                        </li>
                                    )}
                                </ul>
                            </TableCell>
                            <TableCell className="tabular py-2.5 text-right" data-testid="replay-overdue">
                                {change(r.overdueBefore, r.overdueAfter)}
                            </TableCell>
                            <TableCell className="tabular py-2.5 text-right" data-testid="replay-advance">
                                {change(r.advanceBefore, r.advanceAfter)}
                            </TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            <p className="text-xs leading-normal text-muted-foreground">
                Переразнесение ничего не удаляет: прежние разнесения отменяются сторнирующими записями, начисления, заменённые допсоглашением, остаются аннулированными.
            </p>
        </SectionPanel>
    );
}

/** PAY-7: a reversal needs a reason; the allocations get reversing records and the account is replayed. */
function ReverseDialog({ payment, onClose }: { payment: PaymentView | null; onClose: () => void }) {
    const toast = useToast();
    const { reverse } = usePaymentMutations();
    const [reason, setReason] = React.useState("");
    const errors = reverse.error instanceof ApiError ? reverse.error.fieldErrors : {};

    React.useEffect(() => {
        setReason("");
        reverse.reset();
    }, [payment?.id]);

    return (
        <Modal
            open={payment !== null} onOpenChange={(open) => !open && onClose()}
            title="Сторнировать платёж?"
            description={<>
                        {payment && `${formatDate(payment.valueDate)} · ${payment.payerName} · ${formatMoney(payment.amount)} ${payment.currency}. `}
                        Его разнесение отменится сторнирующими записями, остальные платежи договора разнесутся заново. Записи не удаляются.
                    </>}
            footer={<><Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        variant="destructive"
                        disabled={!reason.trim()}
                        pending={reverse.isPending}
                        onClick={() => payment && reverse.mutate({ id: payment.id, data: { reason: reason.trim() } }, { onSuccess: () => (toast.success("Платёж сторнирован"), onClose()) })}
                    >
                        Сторнировать
                    </Button></>}
        >
                <ErrorBanner error={reverse.error instanceof ApiError && reverse.error.status === 400 ? null : reverse.error} />
                <Field label="Причина" htmlFor="reverse-reason" error={errors.reason}>
                    <Textarea id="reverse-reason" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
                </Field>
        </Modal>
    );
}

/**
 * PAY-9: FX differences, each on its own line. A charge was recognised in BYN at the NBRB rate of its due date; the
 * payment that settled it late came at the rate of its own date. A payment before the due date is an advance and makes none.
 */
function FxDifferences({ lines, currency }: { lines: FxDifference[]; currency: string }) {
    const [page, setPage] = React.useState(1);
    const total = lines.reduce((s, l) => s + l.difference, 0);
    const signed = (v: number) => (v > 0 ? `+${formatMoney(v)}` : formatMoney(v));
    return (
        <SectionPanel title="Курсовые разницы">
            <div className="flex items-baseline gap-3">
                <span className={cn("tabular text-[13px]", total >= 0 ? "text-green-700" : "text-red-700")} data-testid="fx-total">
                    итого {signed(total)} BYN
                </span>
            </div>
            <p className="text-xs text-muted-foreground">
                Курс НБ РБ на дату начисления против курса на дату оплаты, без надбавки договора. Положительная разница — доход, отрицательная — расход.
            </p>
            <Table aria-label="Курсовые разницы">
                <TableHeader>
                    <TableRow>
                        <TableHead>Начисление</TableHead>
                        <TableHead>Оплачено</TableHead>
                        <TableHead className="text-right">Сумма, {currency}</TableHead>
                        <TableHead className="text-right">Курс начисления</TableHead>
                        <TableHead className="text-right">Курс оплаты</TableHead>
                        <TableHead className="text-right">Разница, BYN</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {paginate(lines, page).map((l) => (
                        <TableRow key={l.allocationId} data-testid="fx-line">
                            <TableCell>{describeCharge(l.kind, l.number, l.dueDate, formatDate)}</TableCell>
                            <TableCell className="tabular">{formatDate(l.paidOn)}</TableCell>
                            <TableCell className="tabular text-right">{formatMoney(l.amount)}</TableCell>
                            <TableCell className="tabular text-right">{l.dueRate.toFixed(4).replace(".", ",")}</TableCell>
                            <TableCell className="tabular text-right">{l.paidRate.toFixed(4).replace(".", ",")}</TableCell>
                            <TableCell className={cn("tabular text-right", l.difference >= 0 ? "text-green-700" : "text-red-700")}>{signed(l.difference)}</TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            <Pagination total={lines.length} page={page} onPage={setPage} />
        </SectionPanel>
    );
}

/** PAY-10: the overpayment on the account returned to the client today; no more than lies on the account. */
function RefundDialog({ open, account, onClose }: { open: boolean; account: AccountView; onClose: () => void }) {
    const toast = useToast();
    const { refund } = usePaymentMutations();
    const [amount, setAmount] = React.useState<number | null>(account.balance.advance);
    const [reason, setReason] = React.useState("");
    const errors = refund.error instanceof ApiError ? refund.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setAmount(account.balance.advance);
            setReason("");
            refund.reset();
        }
    }, [open]);

    return (
        <Modal
            open={open} onOpenChange={(o) => !o && onClose()}
            title="Вернуть переплату"
            description={<>
                        На лицевом счёте {formatMoney(account.balance.advance)} {account.currency}. Возврат оформляется сегодняшней датой и берётся из последних платежей.
                    </>}
            footer={<><Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        disabled={amount === null || amount <= 0}
                        pending={refund.isPending}
                        onClick={() =>
                            amount !== null &&
                            refund.mutate(
                                { contractId: account.contractId, data: { amount, reason } },
                                { onSuccess: () => (toast.success(`Возврат ${formatMoney(amount)} ${account.currency} оформлен`), onClose()) },
                            )
                        }
                    >
                        Вернуть
                    </Button></>}
        >
                <ErrorBanner error={refund.error instanceof ApiError && [400, 422].includes(refund.error.status) ? null : refund.error} />
                <Field label="Сумма" htmlFor="refund-amount" error={errors.amount}>
                    <NumberInput id="refund-amount" currency={account.currency} value={amount} onValueChange={setAmount} />
                </Field>
                <Field label="Основание" htmlFor="refund-reason" error={errors.reason}>
                    <Textarea id="refund-reason" rows={2} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Заявление клиента о возврате" />
                </Field>
        </Modal>
    );
}

/** PAY-11: the reconciliation act for a period, previewed and downloaded as the printed form. */
function ReconciliationDialog({ open, account, onClose }: { open: boolean; account: AccountView; onClose: () => void }) {
    const toast = useToast();
    const [from, setFrom] = React.useState<string | null>(account.openedOn);
    const [to, setTo] = React.useState<string | null>(today());
    const act = useReconciliation(account.contractId, open ? from : null, to);
    const [busy, setBusy] = React.useState(false);
    const balance = (v: number) => (v > 0 ? `долг клиента ${formatMoney(v)}` : v < 0 ? `переплата ${formatMoney(-v)}` : "0,00");
    const save = async (format: "docx" | "pdf") => {
        if (!from || !to || !act.data) return;
        setBusy(true);
        try {
            const url = format === "docx" ? getReconciliationDocxUrl(account.contractId, { from, to }) : getReconciliationPdfUrl(account.contractId, { from, to });
            await download(url, `Акт сверки ${account.contractNumber} ${formatDate(from)}–${formatDate(to)}.${format}`);
        } catch (e) {
            toast.error(e instanceof Error ? e.message : "Не удалось скачать акт");
        } finally {
            setBusy(false);
        }
    };

    return (
        <EditDrawer
            open={open} onOpenChange={(o) => !o && onClose()}
            title={<>Акт сверки по договору {account.contractNumber}</>}
            description={<>Начисления — дебет, оплаты — кредит, суммы в {account.currency}. Сальдо на начало включает всё до периода.</>}
            footer={<><Button variant="outline" onClick={onClose}>
                        Закрыть
                    </Button>
                    <Button variant="outline" disabled={!act.data || busy} onClick={() => void save("docx")}>
                        Скачать DOCX
                    </Button>
                    <Button pending={busy} disabled={!act.data} onClick={() => void save("pdf")}>
                        Скачать PDF
                    </Button></>}
        >
                <div className="flex items-end gap-3">
                    <Field label="С" htmlFor="act-from">
                        <DateInput id="act-from" value={from} onValueChange={setFrom} />
                    </Field>
                    <Field label="По" htmlFor="act-to">
                        <DateInput id="act-to" value={to} onValueChange={setTo} />
                    </Field>
                </div>
                <ErrorBanner error={act.error} />
                {act.data && (
                    <div className="max-h-[50vh] overflow-auto" data-testid="reconciliation">
                        <Table aria-label="Акт сверки">
                            <TableHeader>
                                <TableRow>
                                    <TableHead className="w-28">Дата</TableHead>
                                    <TableHead>Документ</TableHead>
                                    <TableHead className="w-32 text-right">Дебет</TableHead>
                                    <TableHead className="w-32 text-right">Кредит</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                <TableRow className="font-medium">
                                    <TableCell />
                                    <TableCell>Сальдо на {formatDate(act.data.act.from)}</TableCell>
                                    <TableCell colSpan={2} className="tabular text-right" data-testid="act-opening">
                                        {balance(act.data.act.opening)}
                                    </TableCell>
                                </TableRow>
                                {act.data.act.lines.map((l, i) => (
                                    <TableRow key={i} data-testid="act-line">
                                        <TableCell className="tabular">{formatDate(l.date)}</TableCell>
                                        <TableCell>{l.document}</TableCell>
                                        <TableCell className="tabular text-right">{l.debit ? formatMoney(l.debit) : ""}</TableCell>
                                        <TableCell className="tabular text-right">{l.credit ? formatMoney(l.credit) : ""}</TableCell>
                                    </TableRow>
                                ))}
                                <TableRow className="font-medium">
                                    <TableCell />
                                    <TableCell>Обороты</TableCell>
                                    <TableCell className="tabular text-right">{formatMoney(act.data.act.debit)}</TableCell>
                                    <TableCell className="tabular text-right">{formatMoney(act.data.act.credit)}</TableCell>
                                </TableRow>
                                <TableRow className="font-medium">
                                    <TableCell />
                                    <TableCell>Сальдо на {formatDate(act.data.act.to)}</TableCell>
                                    <TableCell colSpan={2} className="tabular text-right" data-testid="act-closing">
                                        {balance(act.data.act.closing)}
                                    </TableCell>
                                </TableRow>
                            </TableBody>
                        </Table>
                    </div>
                )}
        </EditDrawer>
    );
}
