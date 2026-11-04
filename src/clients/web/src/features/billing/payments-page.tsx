import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Check, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { ExportButton } from "@/components/common/export-button";
import { EMPTY, formatDate, formatMoney, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Permissions, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import type { AccountRef, PaymentRow, PaymentState, StatementImport } from "@/api/generated/model";
import { useEntries } from "@/features/reference/api";
import { exportPayments, matchLabels, paymentStateLabels, useAccountLookup, usePaymentMutations, usePayments, type PaymentSort, type PaymentsSearch } from "./api";

const stateTones: Record<PaymentState, string> = {
    Unmatched: "bg-zinc-100 text-zinc-700",
    AwaitingRate: "bg-amber-50 text-amber-800 border border-amber-200",
    Allocated: "bg-green-100 text-green-800",
    Partial: "bg-orange-100 text-orange-800",
    Advance: "bg-indigo-100 text-indigo-800",
    Reversed: "border text-muted-foreground line-through",
    Split: "border text-zinc-600",
};

export function PaymentStateBadge({ state }: { state: PaymentState }) {
    return (
        <Badge data-testid="payment-state" className={stateTones[state]}>
            {paymentStateLabels[state]}
        </Badge>
    );
}

const plural = (n: number, one: string, few: string, many: string) => {
    const tens = n % 100;
    const units = n % 10;
    return tens > 10 && tens < 20 ? many : units === 1 ? one : units > 1 && units < 5 ? few : many;
};

/** «2 платежа. Один привязан по номеру договора и разнесён, второй ждёт ручной привязки.» in the design's words. */
function describeImport(r: StatementImport): string {
    const parts = [`${r.imported} ${plural(r.imported, "платёж", "платежа", "платежей")}.`];
    if (r.imported > 0) {
        parts.push(`Привязано к договорам и разнесено: ${r.matched}, ${plural(r.unmatched, "ждёт", "ждут", "ждут")} ручной привязки: ${r.unmatched}.`);
    }
    if (r.duplicates > 0) parts.push(`Уже были загружены раньше и пропущены: ${r.duplicates}.`);
    return parts.join(" ");
}

/** The «Дата» chip's popover: a period of value dates. */
function DateRangeForm({ from, to, onApply }: { from?: string; to?: string; onApply: (from?: string, to?: string) => void }) {
    const [range, setRange] = React.useState({ from: from ?? null, to: to ?? null });
    return (
        <div className="flex flex-col gap-2 p-1">
            <div className="flex items-center gap-2">
                <DateInput aria-label="Дата с" className="h-8 w-[108px] px-2 text-[13px]" value={range.from} onValueChange={(v) => setRange({ ...range, from: v })} />
                <span className="text-muted-foreground">–</span>
                <DateInput aria-label="Дата по" className="h-8 w-[108px] px-2 text-[13px]" value={range.to} onValueChange={(v) => setRange({ ...range, to: v })} />
            </div>
            <Button size="sm" className="self-end" onClick={() => onApply(range.from ?? undefined, range.to ?? undefined)}>
                Применить
            </Button>
        </div>
    );
}

/**
 * PAY-1, PAY-2, SRC-1 (design G5Import): all payments, the queue of the unmatched ones, a CSV statement import and
 * manual entry. Filters above and in the headers, sorting by the headers, 50 rows to a page.
 */
export function PaymentsPage() {
    const search = useSearch({ from: "/payments" }) as PaymentsSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const accountant = has(Permissions.PaymentAllocate);
    const currencies = useEntries("currencies");
    const payments = usePayments(search);
    const { importStatement } = usePaymentMutations();
    const [entering, setEntering] = React.useState(false);
    const [binding, setBinding] = React.useState<PaymentRow | null>(null);
    const [splitting, setSplitting] = React.useState<PaymentRow | null>(null);
    const [imported, setImported] = React.useState<StatementImport | null>(null);
    const file = React.useRef<HTMLInputElement>(null);
    const setSearch = (patch: Partial<PaymentsSearch>) =>
        void navigate({ to: ".", search: ((s: PaymentsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const filtered = !!(search.q || search.state || search.from || search.to || search.currency);
    const sorting = { sort: search.sort ?? ("date" as PaymentSort), ascending: !!search.asc, onSort: (sort: PaymentSort, asc: boolean) => setSearch({ sort: sort === "date" ? undefined : sort, asc: asc || undefined }) };
    const onFile = (e: React.ChangeEvent<HTMLInputElement>) => {
        const chosen = e.target.files?.[0];
        e.target.value = "";
        if (!chosen) return;
        importStatement.mutate(chosen, {
            onSuccess: (r) => setImported(r),
            onError: (error) => toast.error(error instanceof ApiError ? error.summary : "Не удалось загрузить выписку"),
        });
    };

    return (
        <>
            <Breadcrumbs items={[{ label: "Работа" }, { label: "Платежи" }]} />
            <PageTitle title="Платежи">
                <ExportButton onExport={() => exportPayments(search)} />
                {accountant && (
                    <>
                        <Button variant="outline" onClick={() => setEntering(true)}>
                            Ввести платёж
                        </Button>
                        <Button pending={importStatement.isPending} onClick={() => file.current?.click()}>
                            Импорт выписки CSV
                        </Button>
                        <input ref={file} type="file" accept=".csv,text/csv" className="hidden" aria-label="Файл выписки" data-testid="statement-file" onChange={onFile} />
                    </>
                )}
            </PageTitle>
            <nav className="flex gap-1 border-b px-6" aria-label="Очередь">
                {[
                    { queue: false, label: "Все" },
                    { queue: true, label: "Неопознанные" },
                ].map((t) => (
                    <button
                        key={t.label}
                        type="button"
                        aria-current={!!search.queue === t.queue ? "page" : undefined}
                        onClick={() => setSearch({ queue: t.queue || undefined })}
                        className={cn(
                            "-mb-px flex h-9 items-center gap-1.5 border-b-2 px-2.5 text-sm",
                            !!search.queue === t.queue ? "border-foreground font-medium text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
                        )}
                    >
                        {t.label}
                        {t.queue && !!payments.data?.unmatched && (
                            <span className="tabular rounded-full bg-orange-100 px-1.5 text-xs font-medium text-orange-800" data-testid="unmatched-count">
                                {payments.data.unmatched}
                            </span>
                        )}
                    </button>
                ))}
            </nav>
            <div className="flex flex-col gap-3 px-6 pt-4 pb-6">
                {imported && (
                    <div role="status" className="flex items-center gap-3 rounded-lg border border-green-200 bg-green-50 px-4 py-3 text-[13px] text-green-800" data-testid="import-result">
                        <Check className="size-4 shrink-0" strokeWidth={2.4} aria-hidden />
                        <span className="grow">
                            <b className="font-medium">{imported.fileName} загружена:</b> {describeImport(imported)}
                        </span>
                        <button type="button" aria-label="Скрыть" className="text-green-700 hover:text-green-900" onClick={() => setImported(null)}>
                            <X className="size-4" />
                        </button>
                    </div>
                )}
                <div className="flex flex-wrap items-center gap-2" aria-label="Фильтры">
                    <FilterChip
                        label="Дата"
                        value={search.from || search.to ? `${search.from ? formatDate(search.from) : "…"} – ${search.to ? formatDate(search.to) : "…"}` : null}
                        onClear={() => setSearch({ from: undefined, to: undefined })}
                    >
                        {(close) => <DateRangeForm from={search.from} to={search.to} onApply={(from, to) => (setSearch({ from, to }), close())} />}
                    </FilterChip>
                    {!search.queue && (
                        <FilterChip label="Статус" value={search.state ? paymentStateLabels[search.state] : null} onClear={() => setSearch({ state: undefined })}>
                            {(close) =>
                                (Object.keys(paymentStateLabels) as PaymentState[]).map((k) => (
                                    <FilterOption key={k} selected={search.state === k} onSelect={() => (setSearch({ state: k }), close())}>
                                        {paymentStateLabels[k]}
                                    </FilterOption>
                                ))
                            }
                        </FilterChip>
                    )}
                    <FilterChip label="Валюта" value={search.currency ?? null} onClear={() => setSearch({ currency: undefined })}>
                        {(close) =>
                            (currencies.data ?? []).map((c) => (
                                <FilterOption key={c.code} selected={search.currency === c.code} onSelect={() => (setSearch({ currency: c.code }), close())}>
                                    {c.code} · {c.name}
                                </FilterOption>
                            ))
                        }
                    </FilterChip>
                    {filtered && (
                        <Button variant="ghost" size="sm" className="text-muted-foreground" onClick={() => setSearch({ q: undefined, state: undefined, from: undefined, to: undefined, currency: undefined })}>
                            Сбросить
                        </Button>
                    )}
                </div>
                <ErrorBanner error={payments.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Дата" field="date" {...sorting} className="w-32" />
                            <SortHead label="Плательщик" field="payer" {...sorting} first="asc" className="w-56" />
                            <TableHead className="min-w-56">Назначение</TableHead>
                            <SortHead label="Сумма" field="amount" {...sorting} className="w-36 text-right" />
                            <TableHead className="w-16">Вал.</TableHead>
                            <SortHead label="Договор" field="contract" {...sorting} first="asc" className="w-60" />
                            <TableHead className="w-36">Разнесение</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {payments.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={7}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : payments.data?.items.map((p) => (
                                  <TableRow key={p.id} data-testid="payment-row" className={cn("h-[52px]", p.contractId === null && "bg-amber-50 hover:bg-amber-100/60")}>
                                      <TableCell className="tabular">{formatDate(p.valueDate)}</TableCell>
                                      <TableCell>
                                          {p.payerName}
                                          {p.payerUnp && <div className="text-xs text-muted-foreground">УНП {p.payerUnp}</div>}
                                      </TableCell>
                                      <TableCell className="max-w-[260px] truncate text-zinc-700" title={p.purpose}>
                                          {p.purpose || EMPTY}
                                      </TableCell>
                                      <TableCell className="tabular text-right">{formatMoney(p.amount)}</TableCell>
                                      <TableCell className="text-muted-foreground">{p.currency}</TableCell>
                                      <TableCell>
                                          {p.contractId !== null ? (
                                              <>
                                                  <Link to="/contracts/$contractId" params={{ contractId: String(p.contractId) }} search={{ tab: "payments" }} className="font-mono text-xs hover:underline">
                                                      {p.contractNumber}
                                                  </Link>
                                                  {p.matchedBy && <div className="text-[11px] text-muted-foreground">{matchLabels[p.matchedBy]}</div>}
                                              </>
                                          ) : p.actions.includes("Bind") || p.actions.includes("Split") ? (
                                              <div className="flex items-center gap-1.5">
                                                  {p.actions.includes("Bind") && (
                                                      <Button variant="outline" size="sm" className="h-7 border-orange-300 bg-orange-50 px-2.5 text-xs text-orange-800 hover:bg-orange-100" onClick={() => setBinding(p)}>
                                                          Привязать к договору
                                                      </Button>
                                                  )}
                                                  {p.actions.includes("Split") && (
                                                      <Button variant="ghost" size="sm" className="h-7 px-2 text-xs" onClick={() => setSplitting(p)}>
                                                          Разделить
                                                      </Button>
                                                  )}
                                              </div>
                                          ) : (
                                              EMPTY
                                          )}
                                      </TableCell>
                                      <TableCell>
                                          <PaymentStateBadge state={p.state} />
                                          {p.contractAmount !== null && p.contractCurrency && p.contractCurrency !== p.currency && (
                                              <div className="tabular mt-1 text-xs text-muted-foreground">
                                                  {formatMoney(p.contractAmount)} {p.contractCurrency}
                                              </div>
                                          )}
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {payments.data && payments.data.total === 0 && (
                    <EmptyState title={filtered ? "Ничего не нашлось" : search.queue ? "Неопознанных платежей нет" : "Платежей пока нет"}>
                        {!filtered && !search.queue && <span>Загрузите выписку банка в CSV или введите платёж вручную.</span>}
                    </EmptyState>
                )}
                <Pagination total={payments.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <ManualPaymentSheet open={entering} onOpenChange={setEntering} currencies={(currencies.data ?? []).map((c) => c.code)} />
            <BindDialog payment={binding} onClose={() => setBinding(null)} />
            <SplitDialog payment={splitting} onClose={() => setSplitting(null)} />
        </>
    );
}

/** Pick a contract account by number, client or UNP. */
function AccountPicker({ value, onChange, id }: { value: AccountRef | null; onChange: (account: AccountRef | null) => void; id?: string }) {
    const [q, setQ] = React.useState("");
    const debounced = useDebounced(q.trim());
    const accounts = useAccountLookup(debounced, value === null && debounced.length >= 2);

    if (value) {
        return (
            <div className="flex items-center justify-between gap-2 rounded-md border px-3 py-2 text-sm" data-testid="picked-account">
                <span>
                    <span className="font-mono font-medium">{value.contractNumber}</span> · {value.clientName} · {value.currency}
                </span>
                <Button variant="ghost" size="sm" onClick={() => onChange(null)}>
                    Изменить
                </Button>
            </div>
        );
    }
    return (
        <div className="flex flex-col gap-1.5">
            <Input id={id} placeholder="Номер договора, клиент или УНП" value={q} onChange={(e) => setQ(e.target.value)} autoComplete="off" />
            {debounced.length >= 2 && (
                <ul className="max-h-56 overflow-auto rounded-md border" aria-label="Договоры">
                    {(accounts.data ?? []).map((a) => (
                        <li key={a.contractId}>
                            <button type="button" className="flex w-full flex-col items-start px-3 py-2 text-left text-sm hover:bg-zinc-50" onClick={() => onChange(a)}>
                                <span className="font-mono font-medium">{a.contractNumber}</span>
                                <span className="text-xs text-muted-foreground">
                                    {a.clientName}
                                    {a.clientUnp ? `, УНП ${a.clientUnp}` : ""} · {a.currency}
                                </span>
                            </button>
                        </li>
                    ))}
                    {accounts.data?.length === 0 && <li className="px-3 py-2 text-sm text-muted-foreground">Договоров с лицевым счётом не нашлось</li>}
                </ul>
            )}
        </div>
    );
}

function BindDialog({ payment, onClose }: { payment: PaymentRow | null; onClose: () => void }) {
    const { bind } = usePaymentMutations();
    const [account, setAccount] = React.useState<AccountRef | null>(null);

    React.useEffect(() => {
        setAccount(null);
        bind.reset();
    }, [payment?.id]);

    return (
        <Dialog open={payment !== null} onOpenChange={(open) => !open && onClose()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Привязать платёж к договору</DialogTitle>
                    <DialogDescription>
                        {payment && (
                            <>
                                {formatDate(payment.valueDate)} · {payment.payerName} · {formatMoney(payment.amount)} {payment.currency}
                                <br />
                                {payment.purpose}
                            </>
                        )}
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={bind.error} />
                <Field label="Договор" htmlFor="bind-account" hint="После привязки платёж сразу разносится по очерёдности договора.">
                    <AccountPicker id="bind-account" value={account} onChange={setAccount} />
                </Field>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        disabled={!account || !payment}
                        pending={bind.isPending}
                        onClick={() =>
                            payment &&
                            account &&
                            bind.mutate(
                                { id: payment.id, data: { contractId: account.contractId } },
                                { onSuccess: (r) => (toast.success(`Платёж привязан к ${account.contractNumber}: ${paymentStateLabels[r.state].toLowerCase()}`), onClose()) },
                            )
                        }
                    >
                        Привязать
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

interface ManualForm {
    account: AccountRef | null;
    valueDate: string;
    amount: number | null;
    currency: string;
    payerName: string;
    payerUnp: string;
    purpose: string;
}

/** PAY-1: a payment typed in by the accountant; with a contract it is allocated at once, without one it joins the queue. */
function ManualPaymentSheet({ open, onOpenChange, currencies }: { open: boolean; onOpenChange: (open: boolean) => void; currencies: string[] }) {
    const { enter } = usePaymentMutations();
    const empty: ManualForm = { account: null, valueDate: today(), amount: null, currency: "BYN", payerName: "", payerUnp: "", purpose: "" };
    const [form, setForm] = React.useState<ManualForm>(empty);
    const errors = enter.error instanceof ApiError ? enter.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm(empty);
            enter.reset();
        }
    }, [open]);

    const pickAccount = (account: AccountRef | null) =>
        setForm((f) => ({ ...f, account, payerName: f.payerName || account?.clientName || "", payerUnp: f.payerUnp || account?.clientUnp || "" }));

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        enter.mutate(
            {
                data: {
                    contractId: form.account?.contractId ?? null,
                    valueDate: form.valueDate,
                    amount: form.amount ?? 0,
                    currency: form.currency,
                    payerName: form.payerName.trim(),
                    payerUnp: form.payerUnp.trim() || null,
                    purpose: form.purpose.trim() || null,
                    targetChargeId: null,
                },
            },
            { onSuccess: (r) => (toast.success(`Платёж сохранён: ${paymentStateLabels[r.state].toLowerCase()}`), onOpenChange(false)) },
        );
    };

    return (
        <Sheet open={open} onOpenChange={onOpenChange}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Платёж вручную</SheetTitle>
                        <SheetDescription>Без договора платёж попадёт в неопознанные. Сумма в BYN пересчитывается в валюту договора по курсу на дату платежа.</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={enter.error instanceof ApiError && enter.error.status === 400 ? null : enter.error} />
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Договор" htmlFor="payment-account" className="col-span-2" error={errors.contractId}>
                                <AccountPicker id="payment-account" value={form.account} onChange={pickAccount} />
                            </Field>
                            <Field label="Дата платежа" htmlFor="payment-date" error={errors.valueDate}>
                                <DateInput id="payment-date" className="w-full" value={form.valueDate} onValueChange={(v) => setForm({ ...form, valueDate: v ?? "" })} />
                            </Field>
                            <div className="grid grid-cols-[1fr_96px] gap-2">
                                <Field label="Сумма" htmlFor="payment-amount" error={errors.amount}>
                                    <NumberInput id="payment-amount" value={form.amount} onValueChange={(v) => setForm({ ...form, amount: v })} />
                                </Field>
                                <Field label="Валюта" htmlFor="payment-currency" error={errors.currency}>
                                    <NativeSelect id="payment-currency" value={form.currency} onChange={(e) => setForm({ ...form, currency: e.target.value })}>
                                        {(currencies.length ? currencies : ["BYN"]).map((c) => (
                                            <option key={c}>{c}</option>
                                        ))}
                                    </NativeSelect>
                                </Field>
                            </div>
                            <Field label="Плательщик" htmlFor="payment-payer" error={errors.payerName}>
                                <Input id="payment-payer" value={form.payerName} onChange={(e) => setForm({ ...form, payerName: e.target.value })} />
                            </Field>
                            <Field label="УНП плательщика" htmlFor="payment-unp" error={errors.payerUnp}>
                                <Input id="payment-unp" inputMode="numeric" maxLength={9} value={form.payerUnp} onChange={(e) => setForm({ ...form, payerUnp: e.target.value })} />
                            </Field>
                            <Field label="Назначение" htmlFor="payment-purpose" className="col-span-2" error={errors.purpose}>
                                <Textarea id="payment-purpose" rows={3} value={form.purpose} onChange={(e) => setForm({ ...form, purpose: e.target.value })} />
                            </Field>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={enter.isPending}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

/**
 * PAY-10: one payment of a client between several of its contracts. The contracts of the payer's UNP are offered; the
 * parts must add up to the payment, and each part is allocated on its own contract at once.
 */
function SplitDialog({ payment, onClose }: { payment: PaymentRow | null; onClose: () => void }) {
    const { split } = usePaymentMutations();
    const byUnp = useAccountLookup(payment?.payerUnp ?? "", !!payment?.payerUnp);
    const [rows, setRows] = React.useState<{ account: AccountRef; amount: number | null }[]>([]);
    const [adding, setAdding] = React.useState<AccountRef | null>(null);

    React.useEffect(() => {
        setRows([]);
        split.reset();
    }, [payment?.id]);
    React.useEffect(() => {
        if (payment && rows.length === 0 && byUnp.data) setRows(byUnp.data.map((account) => ({ account, amount: null })));
    }, [byUnp.data, payment?.id]);
    React.useEffect(() => {
        if (adding && !rows.some((r) => r.account.contractId === adding.contractId)) setRows([...rows, { account: adding, amount: null }]);
        setAdding(null);
    }, [adding]);

    const total = Math.round(rows.reduce((s, r) => s + (r.amount ?? 0), 0) * 100);
    const gap = payment ? (Math.round(payment.amount * 100) - total) / 100 : 0;
    const parts = rows.filter((r) => (r.amount ?? 0) > 0);

    return (
        <Dialog open={payment !== null} onOpenChange={(open) => !open && onClose()}>
            <DialogContent className="max-w-xl">
                <DialogHeader>
                    <DialogTitle>Разделить платёж между договорами</DialogTitle>
                    <DialogDescription>
                        {payment && (
                            <>
                                {formatDate(payment.valueDate)} · {payment.payerName} · {formatMoney(payment.amount)} {payment.currency}
                                <br />
                                Части делятся только между договорами одного клиента и в сумме равны платежу.
                            </>
                        )}
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={split.error} />
                <div className="flex flex-col gap-2" data-testid="split-rows">
                    {rows.map((r, i) => (
                        <div key={r.account.contractId} className="flex items-center gap-3">
                            <div className="grow text-sm">
                                <span className="font-mono font-medium">{r.account.contractNumber}</span>
                                <div className="text-xs text-muted-foreground">
                                    {r.account.clientName} · {r.account.currency}
                                </div>
                            </div>
                            <NumberInput
                                aria-label={`Часть на ${r.account.contractNumber}`}
                                className="w-40"
                                value={r.amount}
                                onValueChange={(v) => setRows(rows.map((x, j) => (j === i ? { ...x, amount: v } : x)))}
                            />
                        </div>
                    ))}
                    {rows.length === 0 && !byUnp.isLoading && <p className="text-[13px] text-muted-foreground">Договоров по УНП плательщика нет: добавьте договор поиском.</p>}
                </div>
                <Field label="Добавить договор" htmlFor="split-account">
                    <AccountPicker id="split-account" value={null} onChange={setAdding} />
                </Field>
                <div data-testid="split-total" className={cn("rounded-md px-3 py-2 text-[13px] tabular", gap === 0 ? "bg-emerald-50 text-emerald-900" : "bg-red-50 text-red-800")}>
                    Распределено {formatMoney(total / 100)} из {formatMoney(payment?.amount ?? 0)} {payment?.currency}
                    {gap === 0 ? " · сходится" : gap > 0 ? ` · осталось ${formatMoney(gap)}` : ` · лишние ${formatMoney(-gap)}`}
                </div>
                <DialogFooter>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button
                        disabled={!payment || gap !== 0 || parts.length < 2}
                        pending={split.isPending}
                        onClick={() =>
                            payment &&
                            split.mutate(
                                { id: payment.id, data: { parts: parts.map((r) => ({ contractId: r.account.contractId, amount: r.amount! })) } },
                                { onSuccess: (r) => (toast.success(`Платёж разделён на ${r.length} договора и разнесён`), onClose()) },
                            )
                        }
                    >
                        Разделить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
