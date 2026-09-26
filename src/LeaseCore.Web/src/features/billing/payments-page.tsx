import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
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
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { EMPTY, formatDate, formatMoney, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Roles, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { useEntries } from "@/features/reference/api";
import {
    matchLabels,
    paymentStateLabels,
    useAccountLookup,
    usePaymentMutations,
    usePayments,
    type AccountRef,
    type PaymentRow,
    type PaymentSort,
    type PaymentState,
    type PaymentsSearch,
    type StatementImport,
} from "./api";

const stateTones: Record<PaymentState, string> = {
    Unmatched: "bg-zinc-100 text-zinc-700",
    AwaitingRate: "bg-amber-50 text-amber-800 border border-amber-200",
    Allocated: "bg-green-100 text-green-800",
    Partial: "bg-orange-100 text-orange-800",
    Advance: "bg-indigo-100 text-indigo-800",
    Reversed: "border text-muted-foreground line-through",
};

export function PaymentStateBadge({ state }: { state: PaymentState }) {
    return (
        <Badge data-testid="payment-state" className={stateTones[state]}>
            {paymentStateLabels[state]}
        </Badge>
    );
}

function describeImport(r: StatementImport): string {
    const parts = [`${r.fileName} загружена: платежей ${r.imported}.`];
    if (r.imported > 0) parts.push(`Привязано к договорам и разнесено: ${r.matched}, ждут ручной привязки: ${r.unmatched}.`);
    if (r.duplicates > 0) parts.push(`Уже были загружены раньше и пропущены: ${r.duplicates}.`);
    return parts.join(" ");
}

/**
 * PAY-1, PAY-2, SRC-1 (design G5Import): all payments, the queue of the unmatched ones, a CSV statement import and
 * manual entry. Filters above and in the headers, sorting by the headers, 50 rows to a page.
 */
export function PaymentsPage() {
    const search = useSearch({ from: "/payments" }) as PaymentsSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const accountant = has(Roles.Accountant);
    const currencies = useEntries("currencies");
    const payments = usePayments(search);
    const { importStatement } = usePaymentMutations();
    const [entering, setEntering] = React.useState(false);
    const [binding, setBinding] = React.useState<PaymentRow | null>(null);
    const [imported, setImported] = React.useState<StatementImport | null>(null);
    const file = React.useRef<HTMLInputElement>(null);
    const setSearch = (patch: Partial<PaymentsSearch>) =>
        void navigate({ to: ".", search: ((s: PaymentsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const [q, setQ] = React.useState(search.q ?? "");
    const debounced = useDebounced(q.trim());
    React.useEffect(() => {
        if (debounced !== (search.q ?? "")) setSearch({ q: debounced || undefined });
    }, [debounced]);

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
                            <span className="tabular rounded-full bg-amber-100 px-1.5 text-xs font-medium text-amber-800" data-testid="unmatched-count">
                                {payments.data.unmatched}
                            </span>
                        )}
                    </button>
                ))}
            </nav>
            <div className="flex flex-col gap-3 px-6 pt-4 pb-6">
                {imported && (
                    <div role="status" className="flex items-start justify-between gap-4 rounded-lg border border-green-200 bg-green-50 px-4 py-3 text-[13px] text-green-900" data-testid="import-result">
                        <span>{describeImport(imported)}</span>
                        <button type="button" className="text-green-800 hover:underline" onClick={() => setImported(null)}>
                            Скрыть
                        </button>
                    </div>
                )}
                <div className="flex flex-wrap items-center gap-2">
                    <label className="flex items-center gap-2 text-[13px] text-zinc-700">
                        Дата с
                        <DateInput aria-label="Дата с" value={search.from} onValueChange={(v) => (v ?? undefined) !== search.from && setSearch({ from: v ?? undefined })} />
                    </label>
                    <label className="flex items-center gap-2 text-[13px] text-zinc-700">
                        по
                        <DateInput aria-label="Дата по" value={search.to} onValueChange={(v) => (v ?? undefined) !== search.to && setSearch({ to: v ?? undefined })} />
                    </label>
                    {!search.queue && (
                        <NativeSelect aria-label="Статус" className="w-[180px]" value={search.state ?? ""} onChange={(e) => setSearch({ state: (e.target.value || undefined) as PaymentState | undefined })}>
                            <option value="">Все статусы</option>
                            {Object.entries(paymentStateLabels).map(([k, label]) => (
                                <option key={k} value={k}>
                                    {label}
                                </option>
                            ))}
                        </NativeSelect>
                    )}
                    <NativeSelect aria-label="Валюта" className="w-[140px]" value={search.currency ?? ""} onChange={(e) => setSearch({ currency: e.target.value || undefined })}>
                        <option value="">Все валюты</option>
                        {(currencies.data ?? []).map((c) => (
                            <option key={c.code} value={c.code}>
                                {c.code}
                            </option>
                        ))}
                    </NativeSelect>
                    {filtered && (
                        <Button
                            variant="ghost"
                            size="sm"
                            onClick={() => {
                                setQ("");
                                setSearch({ q: undefined, state: undefined, from: undefined, to: undefined, currency: undefined });
                            }}
                        >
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
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5" colSpan={2}>
                                <Input aria-label="Плательщик, УНП, назначение, договор" className="h-8 text-[13px]" placeholder="Плательщик, УНП, назначение, договор" value={q} onChange={(e) => setQ(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5" colSpan={4} />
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
                                  <TableRow key={p.id} data-testid="payment-row" className={cn(p.contractId === null && "bg-amber-50/60")}>
                                      <TableCell className="tabular">{formatDate(p.valueDate)}</TableCell>
                                      <TableCell>
                                          {p.payerName}
                                          {p.payerUnp && <div className="text-xs text-muted-foreground">УНП {p.payerUnp}</div>}
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{p.purpose || EMPTY}</TableCell>
                                      <TableCell className="tabular text-right">{formatMoney(p.amount)}</TableCell>
                                      <TableCell className="font-mono text-xs">{p.currency}</TableCell>
                                      <TableCell>
                                          {p.contractId !== null ? (
                                              <>
                                                  <Link to="/contracts/$contractId" params={{ contractId: String(p.contractId) }} search={{ tab: "payments" }} className="font-mono text-[13px] font-medium hover:underline">
                                                      {p.contractNumber}
                                                  </Link>
                                                  {p.matchedBy && <div className="text-xs text-muted-foreground">{matchLabels[p.matchedBy]}</div>}
                                              </>
                                          ) : accountant ? (
                                              <Button variant="outline" size="sm" onClick={() => setBinding(p)}>
                                                  Привязать к договору
                                              </Button>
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
                                { id: payment.id, contractId: account.contractId },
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
                contractId: form.account?.contractId ?? null,
                valueDate: form.valueDate,
                amount: form.amount ?? 0,
                currency: form.currency,
                payerName: form.payerName.trim(),
                payerUnp: form.payerUnp.trim() || null,
                purpose: form.purpose.trim() || null,
                targetChargeId: null,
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
