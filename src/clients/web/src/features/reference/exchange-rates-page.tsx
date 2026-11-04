import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination, paginate } from "@/components/common/pagination";
import { formatDate, formatNumber, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useExchangeRateList } from "@/api/generated/exchange-rates/exchange-rates";
import type { ExchangeRateRow as ExchangeRate } from "@/api/generated/model";
import { useEntries, useRateMutations } from "./api";

interface RatesSearch {
    currency?: string;
    from?: string;
    to?: string;
    page?: number;
}

/** REF-3: official NBRB rates and manual ones. A wide register: column filters, no search box. */
export function ExchangeRatesPage() {
    const search = useSearch({ from: "/reference/rates" }) as RatesSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const rates = useExchangeRateList({ currency: search.currency, from: search.from, to: search.to });
    const currencies = useEntries("currencies");
    const [editing, setEditing] = React.useState(false);
    const { importNbrb } = useRateMutations();
    const page = search.page ?? 1;
    const changes = React.useMemo(() => rateChanges(rates.data ?? []), [rates.data]);
    const setSearch = (patch: Partial<RatesSearch>) =>
        void navigate({ to: ".", search: ((s: RatesSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    return (
        <>
            <Breadcrumbs items={[{ label: "НСИ" }, { label: "Курсы валют" }]} />
            <PageTitle title="Курсы валют">
                {has(Permissions.ReferenceWrite) && (
                    <>
                        <Button
                            variant="outline"
                            pending={importNbrb.isPending}
                            onClick={() =>
                                importNbrb.mutate({ data: { date: today() } }, {
                                    onSuccess: (r) => toast.success(importSummary(r)),
                                    onError: (e) => toast.error(e instanceof ApiError ? e.summary : "Не удалось загрузить курсы"),
                                })
                            }
                        >
                            Загрузить курсы НБ РБ на сегодня
                        </Button>
                        <Button onClick={() => setEditing(true)}>Ввести курс</Button>
                    </>
                )}
            </PageTitle>
            <div className="grid grid-cols-[minmax(0,1fr)_300px] items-start gap-6 px-6 pb-6">
                <div className="flex min-w-0 flex-col gap-3">
                    <div className="flex items-center gap-2">
                        <NativeSelect
                            aria-label="Валюта"
                            className="w-[180px]"
                            value={search.currency ?? ""}
                            onChange={(e) => setSearch({ currency: e.target.value || undefined })}
                        >
                            <option value="">Все валюты</option>
                            {(currencies.data ?? [])
                                .filter((c) => c.code !== "BYN")
                                .map((c) => (
                                    <option key={c.code} value={c.code}>
                                        {c.code} · {c.name}
                                    </option>
                                ))}
                        </NativeSelect>
                        <label className="flex items-center gap-2 text-[13px] text-zinc-700">
                            с
                            <DateInput aria-label="С даты" value={search.from} onValueChange={(v) => setSearch({ from: v ?? undefined })} />
                        </label>
                        <label className="flex items-center gap-2 text-[13px] text-zinc-700">
                            по
                            <DateInput aria-label="По дату" value={search.to} onValueChange={(v) => setSearch({ to: v ?? undefined })} />
                        </label>
                        {(search.currency || search.from || search.to) && (
                            <Button variant="ghost" size="sm" onClick={() => setSearch({ currency: undefined, from: undefined, to: undefined })}>
                                Сбросить
                            </Button>
                        )}
                    </div>
                    {rates.error ? (
                        <ErrorBanner error={rates.error} />
                    ) : (
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead className="w-36">Дата</TableHead>
                                    <TableHead className="w-28">Валюта</TableHead>
                                    <TableHead className="w-28 text-right">Единиц</TableHead>
                                    <TableHead className="w-40 text-right">Курс, BYN</TableHead>
                                    <TableHead className="w-36 text-right">Изменение</TableHead>
                                    <TableHead>Источник</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {rates.isLoading
                                    ? [0, 1, 2].map((i) => (
                                          <TableRow key={i}>
                                              <TableCell colSpan={6}>
                                                  <Skeleton className="h-5" />
                                              </TableCell>
                                          </TableRow>
                                      ))
                                    : paginate(rates.data ?? [], page).map((r) => (
                                          <TableRow key={rateKey(r)}>
                                              <TableCell className="tabular">{formatDate(r.date)}</TableCell>
                                              <TableCell className="font-mono text-xs">{r.currencyCode}</TableCell>
                                              <TableCell className="tabular text-right">{r.scale}</TableCell>
                                              <TableCell className="tabular text-right">{formatNumber(r.rate)}</TableCell>
                                              <TableCell className="text-right">
                                                  <RateChange value={changes.get(rateKey(r))} />
                                              </TableCell>
                                              <TableCell>{r.source === "Nbrb" ? <Badge variant="outline">НБ РБ</Badge> : <Badge variant="warning">Вручную</Badge>}</TableCell>
                                          </TableRow>
                                      ))}
                            </TableBody>
                        </Table>
                    )}
                    {!rates.isLoading && (rates.data ?? []).length === 0 && (
                        <EmptyState title="Курсов по этим условиям нет">Измените фильтры или загрузите курсы НБ РБ.</EmptyState>
                    )}
                    <Pagination total={(rates.data ?? []).length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} note="Показываются последние 500 курсов по фильтру" />
                </div>
                <CurrentRates names={new Map((currencies.data ?? []).map((c) => [c.code, c.name]))} />
            </div>
            <RateSheet open={editing} onOpenChange={setEditing} currencies={(currencies.data ?? []).map((c) => c.code).filter((c) => c !== "BYN")} />
        </>
    );
}

const rateKey = (r: ExchangeRate) => `${r.currencyCode}-${r.date}`;

/** Change against the previous rate of the same currency in the list (newest first); the oldest one has none. */
function rateChanges(rates: ExchangeRate[]): Map<string, number> {
    const changes = new Map<string, number>();
    const newer = new Map<string, ExchangeRate>();
    for (const r of rates) {
        const later = newer.get(r.currencyCode);
        if (later) changes.set(rateKey(later), later.rate - (r.rate * later.scale) / r.scale);
        newer.set(r.currencyCode, r);
    }
    return changes;
}

const change = new Intl.NumberFormat("ru-RU", { minimumFractionDigits: 4, maximumFractionDigits: 4, signDisplay: "always" });

function RateChange({ value }: { value: number | undefined }) {
    if (value === undefined) return <span className="text-muted-foreground">—</span>;
    const rounded = Math.round(value * 10000) / 10000;
    if (rounded === 0) return <span className="tabular text-muted-foreground">без изменений</span>;
    return (
        <span className={rounded > 0 ? "tabular text-emerald-700" : "tabular text-red-600"}>
            {rounded > 0 ? "▲" : "▼"} {change.format(rounded).replace(/ /g, " ")}
        </span>
    );
}

function importSummary(r: { date: string; added: number; updated: number; unchanged: number }): string {
    const day = formatDate(r.date);
    if (r.added + r.updated + r.unchanged === 0) return `НБ РБ ещё не опубликовал курсы на ${day}`;
    if (r.added + r.updated === 0) return `Курсы НБ РБ на ${day} уже загружены, новых нет`;
    const parts = [r.added > 0 && `новых ${r.added}`, r.updated > 0 && `обновлено ${r.updated}`, r.unchanged > 0 && `без изменений ${r.unchanged}`].filter(Boolean);
    return `Курсы НБ РБ на ${day}: ${parts.join(", ")}`;
}

/** The rate in force today per currency (the latest on or before today) and how it moved against the one before. */
function CurrentRates({ names }: { names: Map<string, string> }) {
    const from = React.useMemo(() => {
        const d = new Date(`${today()}T00:00:00`);
        d.setDate(d.getDate() - 31);
        return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
    }, []);
    const recent = useExchangeRateList({ from, to: today() });
    const latest = React.useMemo(() => {
        const rows = recent.data ?? [];
        const changes = rateChanges(rows);
        const seen = new Map<string, { rate: ExchangeRate; change: number | undefined }>();
        for (const r of rows) if (!seen.has(r.currencyCode)) seen.set(r.currencyCode, { rate: r, change: changes.get(rateKey(r)) });
        return [...seen.values()].sort((a, b) => a.rate.currencyCode.localeCompare(b.rate.currencyCode));
    }, [recent.data]);

    return (
        <aside className="flex flex-col gap-3" aria-label="Действующие курсы">
            <h2 className="text-sm font-medium">Действуют сегодня, {formatDate(today())}</h2>
            {recent.isLoading ? (
                [0, 1, 2].map((i) => <Skeleton key={i} className="h-[84px] rounded-lg" />)
            ) : latest.length === 0 ? (
                <p className="rounded-lg border p-4 text-[13px] text-muted-foreground">За последний месяц курсов нет.</p>
            ) : (
                latest.map(({ rate, change: delta }) => (
                    <div key={rate.currencyCode} className="flex flex-col gap-1 rounded-lg border p-4">
                        <div className="flex items-baseline justify-between gap-2">
                            <span className="font-mono text-xs font-medium">{rate.currencyCode}</span>
                            <span className="truncate text-[13px] text-muted-foreground">{names.get(rate.currencyCode)}</span>
                        </div>
                        <div className="flex items-baseline justify-between gap-2">
                            <span className="tabular text-xl font-semibold">{formatNumber(rate.rate)}</span>
                            <span className="text-[13px]">
                                <RateChange value={delta} />
                            </span>
                        </div>
                        <span className="text-[12px] text-muted-foreground">
                            BYN за {rate.scale} {rate.currencyCode} · с {formatDate(rate.date)} · {rate.source === "Nbrb" ? "НБ РБ" : "вручную"}
                        </span>
                    </div>
                ))
            )}
            <p className="text-[12px] text-muted-foreground">
                Курсы НБ РБ загружаются автоматически несколько раз в день. На выходной и праздник действует последний установленный курс.
            </p>
        </aside>
    );
}

function RateSheet({ open, onOpenChange, currencies }: { open: boolean; onOpenChange: (open: boolean) => void; currencies: string[] }) {
    const { set } = useRateMutations();
    const [form, setForm] = React.useState({ currencyCode: "EUR", date: today(), rate: null as number | null, scale: 1 as number | null });
    const errors = set.error instanceof ApiError ? set.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ currencyCode: "EUR", date: today(), rate: null, scale: 1 });
            set.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        set.mutate(
            { data: { currencyCode: form.currencyCode, date: form.date, rate: form.rate ?? 0, scale: form.scale ?? 1 } },
            { onSuccess: () => (toast.success("Курс сохранён"), onOpenChange(false)) },
        );
    };

    return (
        <Sheet open={open} onOpenChange={onOpenChange}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Курс вручную</SheetTitle>
                        <SheetDescription>Официальный курс НБ РБ на ту же дату заменит ручной при следующей загрузке.</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={set.error instanceof ApiError && set.error.status === 400 ? null : set.error} />
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Валюта" htmlFor="rate-currency" error={errors.currencyCode}>
                                <NativeSelect id="rate-currency" value={form.currencyCode} onChange={(e) => setForm({ ...form, currencyCode: e.target.value })}>
                                    {currencies.map((c) => (
                                        <option key={c}>{c}</option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Дата" htmlFor="rate-date" error={errors.date}>
                                <DateInput id="rate-date" className="w-full" value={form.date} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                            </Field>
                            <Field label="Курс, BYN" htmlFor="rate-value" error={errors.rate}>
                                <NumberInput id="rate-value" value={form.rate} onValueChange={(v) => setForm({ ...form, rate: v })} />
                            </Field>
                            <Field label="За единиц валюты" htmlFor="rate-scale" error={errors.scale}>
                                <NumberInput id="rate-scale" value={form.scale} onValueChange={(v) => setForm({ ...form, scale: v })} />
                            </Field>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={set.isPending}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}
