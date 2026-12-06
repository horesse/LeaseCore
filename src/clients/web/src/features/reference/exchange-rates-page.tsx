import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { download } from "@/api/client";
import { getExchangeRateExportRatesUrl, useExchangeRateList, useExchangeRateOnDate } from "@/api/generated/exchange-rates/exchange-rates";
import type { ExchangeRateRow, RateSource } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageHeader } from "@/components/common/page-header";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { PrevNext, Segmented } from "@/components/common/detail-ui";
import { NsiLayout } from "./nsi-layout";
import { RateModal } from "./rate-modal";
import { rate4, useRateMutations } from "./api";

export interface RatesSearch {
    view?: "history";
    date?: string;
    from?: string;
    to?: string;
    q?: string;
    source?: RateSource;
    page?: number;
}

const PAGE = 50;


const sourceLabels: Record<RateSource, string> = { Nbrb: "НБ РБ", Manual: "Вручную" };

const minusDays = (iso: string, days: number) => {
    const d = new Date(`${iso}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() - days);
    return d.toISOString().slice(0, 10);
};

/** Design R1, «К прошлому дню»: up in green, down in red. */
function Change({ value }: { value: number | null }) {
    if (value === null) return <span className="text-muted-foreground">{EMPTY}</span>;
    const r = Math.round(value * 10000) / 10000;
    if (r === 0) return <span className="text-muted-foreground">без изменений</span>;
    return <span className={r > 0 ? "text-green-700" : "text-red-700"}>{r > 0 ? `▲ +${rate4(r)}` : `▼ −${rate4(-r)}`}</span>;
}

function Source({ row }: { row: ExchangeRateRow }) {
    const manual = row.source === "Manual";
    return (
        <span className="inline-flex items-center gap-1.5" title={row.note ?? undefined}>
            <span
                className={cn(
                    "inline-flex h-[22px] items-center  border px-2.5 text-xs font-medium",
                    manual ? "border-amber-200 bg-amber-50 text-amber-800" : "bg-card text-zinc-700",
                )}
            >
                {sourceLabels[row.source]}
            </span>
            {manual && row.enteredBy && <span className="text-xs text-muted-foreground">{row.enteredBy}</span>}
        </span>
    );
}

function PeriodForm({ from, to, onApply }: { from: string; to: string; onApply: (from: string, to: string) => void }) {
    const [range, setRange] = React.useState({ from, to });
    return (
        <div className="flex flex-col gap-2 p-1">
            <div className="flex items-center gap-2">
                <DateInput aria-label="Дата с" className="h-8 w-[108px] px-2 text-[13px]" value={range.from} onValueChange={(v) => v && setRange({ ...range, from: v })} />
                <span className="text-muted-foreground">–</span>
                <DateInput aria-label="Дата по" className="h-8 w-[108px] px-2 text-[13px]" value={range.to} onValueChange={(v) => v && setRange({ ...range, to: v })} />
            </div>
            <Button size="sm" className="self-end" onClick={() => onApply(range.from, range.to)}>
                Применить
            </Button>
        </div>
    );
}

/**
 * Design R1 «Курсы валют» (REF-3): on a date, the rate in force for every currency with its change against the
 * previous one; or the history of the days of a period. NBRB rates come by themselves several times a day; a rate
 * entered by hand replaces the official one from its date and says who entered it and why.
 */
export function ExchangeRatesPage() {
    const toast = useToast();
    const search = useSearch({ from: "/reference/rates" }) as RatesSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const admin = has(Permissions.ReferenceWrite);
    const setSearch = (patch: Partial<RatesSearch>) => void navigate({ to: ".", search: ((s: RatesSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const history = search.view === "history";
    const date = search.date ?? today();
    const to = search.to ?? today();
    const from = search.from ?? minusDays(to, 28);
    const [text, setText] = React.useState(search.q ?? "");
    const q = useDebounced(text.trim());
    React.useEffect(() => {
        if ((search.q ?? "") !== q) setSearch({ q: q || undefined });
    }, [q]);

    const onDate = useExchangeRateOnDate({ date, q: search.q, source: search.source }, { query: { enabled: !history } });
    const list = useExchangeRateList({ from, to, q: search.q, source: search.source, page: search.page ?? 1 }, { query: { enabled: history } });
    const rows = history ? list.data?.items : onDate.data;
    const loading = history ? list.isLoading : onDate.isLoading;
    const error = history ? list.error : onDate.error;

    const { importNbrb } = useRateMutations();
    const [entering, setEntering] = React.useState(false);
    const [exporting, setExporting] = React.useState(false);

    const load = () =>
        importNbrb.mutate(
            { data: { date: today() } },
            {
                onSuccess: (r) =>
                    toast.success(r.added + r.updated === 0 ? `Курсы НБ РБ на ${formatDate(r.date)} уже загружены` : `Курсы НБ РБ на ${formatDate(r.date)}: новых ${r.added}, обновлено ${r.updated}`),
                onError: (e) => toast.error(e instanceof Error ? e.message : "Не удалось загрузить курсы"),
            },
        );
    const exportExcel = () => {
        setExporting(true);
        download(getExchangeRateExportRatesUrl(history ? { from, to, q: search.q, source: search.source } : { date, q: search.q, source: search.source }))
            .catch((e) => toast.error(e instanceof Error ? e.message : "Выгрузить не удалось"))
            .finally(() => setExporting(false));
    };

    return (
        <NsiLayout active="rates">
            <PageHeader
                crumbs={[{ label: "НСИ" }, { label: "Курсы валют" }]}
                title="Курсы валют"
                actions={
                    admin && (
                        <>
                            <Button variant="outline" pending={importNbrb.isPending} onClick={load}>
                                Загрузить курсы НБ РБ
                            </Button>
                            <Button onClick={() => setEntering(true)}>Ввести курс</Button>
                        </>
                    )
                }
            />
            <div className="flex flex-wrap items-center gap-2" aria-label="Фильтры">
                <Segmented
                    label="Вид"
                    items={[
                        { key: "day", label: "На дату" },
                        { key: "history", label: "История" },
                    ]}
                    current={history ? "history" : "day"}
                    onSelect={(k) => setSearch({ view: k === "history" ? "history" : undefined })}
                />
                <SearchInput aria-label="Валюта" placeholder="Код или название валюты" className="w-[260px]" value={text} onChange={(e) => setText(e.target.value)} />
                {history ? (
                    <FilterChip label="Период" value={`${formatDate(from)} – ${formatDate(to)}`} onClear={() => setSearch({ from: undefined, to: undefined })}>
                        {(close) => <PeriodForm from={from} to={to} onApply={(f, t) => (setSearch({ from: f, to: t }), close())} />}
                    </FilterChip>
                ) : (
                    <FilterChip label="Дата" value={formatDate(date)} onClear={() => setSearch({ date: undefined })}>
                        {(close) => (
                            <div className="p-1">
                                <DateInput aria-label="На дату" className="h-8 w-[120px] text-[13px]" value={date} onValueChange={(v) => v && (setSearch({ date: v }), close())} />
                            </div>
                        )}
                    </FilterChip>
                )}
                <FilterChip label="Источник" value={search.source ? sourceLabels[search.source] : null} onClear={() => setSearch({ source: undefined })}>
                    {(close) =>
                        (["Nbrb", "Manual"] as const).map((s) => (
                            <FilterOption key={s} selected={search.source === s} onSelect={() => (setSearch({ source: s }), close())}>
                                {sourceLabels[s]}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <span className="grow" />
                <Button variant="outline" className="h-[34px]" pending={exporting} onClick={exportExcel}>
                    Экспорт в Excel
                </Button>
            </div>
            <ErrorBanner error={error} />
            {loading ? (
                <Skeleton className="h-80" />
            ) : rows && rows.length > 0 ? (
                <div className="overflow-x-auto border bg-card">
                    <Table aria-label="Курсы валют">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-[110px]">{history ? "Дата" : "Действует с"}</TableHead>
                                <TableHead className="w-20">Код</TableHead>
                                <TableHead>Валюта</TableHead>
                                <TableHead className="w-20 text-right">Единиц</TableHead>
                                <TableHead className="w-[130px] text-right">Курс, BYN</TableHead>
                                <TableHead className="w-[150px] text-right">К прошлому дню</TableHead>
                                <TableHead>Источник</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((r) => (
                                <TableRow key={`${r.currencyCode}-${r.date}`} data-testid="rate-row">
                                    <TableCell className="tabular-nums">{formatDate(r.date)}</TableCell>
                                    <TableCell className="font-mono text-xs font-medium">{r.currencyCode}</TableCell>
                                    <TableCell className="text-zinc-600">{r.currencyName}</TableCell>
                                    <TableCell className="text-right tabular-nums">{r.scale}</TableCell>
                                    <TableCell className="text-right font-semibold tabular-nums">{rate4(r.rate)}</TableCell>
                                    <TableCell className="text-right tabular-nums">
                                        <Change value={r.change} />
                                    </TableCell>
                                    <TableCell>
                                        <Source row={r} />
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </div>
            ) : (
                rows && <EmptyState title={search.q || search.source ? "Ничего не нашлось" : history ? "За период курсов нет" : `На ${formatDate(date)} курсов нет`} />
            )}
            <div className="flex flex-wrap items-center justify-between gap-3 text-[13px] text-muted-foreground">
                {history && list.data ? (
                    <PrevNext total={list.data.total} page={search.page ?? 1} size={PAGE} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
                ) : (
                    <span>{onDate.data && `${onDate.data.length} валют на ${formatDate(date)}`}</span>
                )}
                <span>НБ РБ загружается автоматически несколько раз в день. В выходной действует последний курс.</span>
            </div>
            <RateModal open={entering} onClose={() => setEntering(false)} />
        </NsiLayout>
    );
}
