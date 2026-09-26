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
import { Roles, useSession } from "@/lib/session";
import { useEntries, useExchangeRates, useRateMutations } from "./api";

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
    const rates = useExchangeRates({ currency: search.currency, from: search.from, to: search.to });
    const currencies = useEntries("currencies");
    const [editing, setEditing] = React.useState(false);
    const { importNbrb } = useRateMutations();
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<RatesSearch>) =>
        void navigate({ to: ".", search: ((s: RatesSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    return (
        <>
            <Breadcrumbs items={[{ label: "НСИ" }, { label: "Курсы валют" }]} />
            <PageTitle title="Курсы валют">
                {has(Roles.ReferenceAdmin) && (
                    <>
                        <Button
                            variant="outline"
                            pending={importNbrb.isPending}
                            onClick={() =>
                                importNbrb.mutate(today(), {
                                    onSuccess: (r) => toast.success(`Загружено курсов НБ РБ: ${r.imported}`),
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
            <div className="flex flex-col gap-3 px-6 pb-6">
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
                                <TableHead>Источник</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rates.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={5}>
                                              <Skeleton className="h-5" />
                                          </TableCell>
                                      </TableRow>
                                  ))
                                : paginate(rates.data ?? [], page).map((r) => (
                                      <TableRow key={`${r.currencyCode}-${r.date}`}>
                                          <TableCell className="tabular">{formatDate(r.date)}</TableCell>
                                          <TableCell className="font-mono text-xs">{r.currencyCode}</TableCell>
                                          <TableCell className="tabular text-right">{r.scale}</TableCell>
                                          <TableCell className="tabular text-right">{formatNumber(r.rate)}</TableCell>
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
            <RateSheet open={editing} onOpenChange={setEditing} currencies={(currencies.data ?? []).map((c) => c.code).filter((c) => c !== "BYN")} />
        </>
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
            { currencyCode: form.currencyCode, date: form.date, rate: form.rate ?? 0, scale: form.scale ?? 1 },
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
