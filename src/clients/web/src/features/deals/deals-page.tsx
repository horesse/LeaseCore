import * as React from "react";
import { keepPreviousData } from "@tanstack/react-query";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { AlarmClock, CircleCheck, CircleX, Clock } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { SearchInput } from "@/components/common/search-input";
import { formatDate, formatMoney } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useDebounced } from "@/lib/use-debounced";
import { useProducts } from "@/features/products/api";
import type { DealCard, DealStage } from "@/api/generated/model";
import { useDealBoard } from "@/api/generated/deals/deals";
import { elapsed, outcomeLabels, relative, stageHints, stageLabels, type DealsFilter } from "./api";

/** The open stages are columns; won and lost deals of the last 30 days share the last one. */
const columns: { key: string; title: string; hint: string; stages: DealStage[]; dot: string }[] = [
    { key: "Draft", title: stageLabels.Draft, hint: stageHints.Draft, stages: ["Draft"], dot: "bg-zinc-400" },
    { key: "Review", title: stageLabels.Review, hint: stageHints.Review, stages: ["Review"], dot: "bg-amber-500" },
    { key: "Approved", title: stageLabels.Approved, hint: stageHints.Approved, stages: ["Approved"], dot: "bg-indigo-600" },
    { key: "Contracted", title: stageLabels.Contracted, hint: stageHints.Contracted, stages: ["Contracted"], dot: "bg-sky-600" },
    { key: "Closed", title: "Итог", hint: "за 30 дней", stages: ["Won", "Lost"], dot: "bg-green-600" },
];

/** DEAL-1: every deal from the first draft to the first payment, by stage, with what each one waits for. */
export function DealsPage() {
    const search = useSearch({ from: "/deals" }) as DealsFilter;
    const navigate = useNavigate();
    const products = useProducts();
    const setSearch = (patch: Partial<DealsFilter>) => void navigate({ to: ".", search: ((s: DealsFilter) => ({ ...s, ...patch })) as never, replace: true });

    const [q, setQ] = React.useState(search.q ?? "");
    const debounced = useDebounced(q.trim());
    React.useEffect(() => {
        if (debounced !== (search.q ?? "")) setSearch({ q: debounced || undefined });
    }, [debounced]);

    const board = useDealBoard(
        { q: search.q || undefined, productId: search.product || undefined, stalled: search.stalled || undefined },
        { query: { placeholderData: keepPreviousData, refetchInterval: 60_000 } },
    );
    const items = board.data?.items ?? [];
    const open = items.filter((d) => d.stage !== "Won" && d.stage !== "Lost");
    const stalled = board.data?.columns.reduce((n, c) => n + c.stalled, 0) ?? 0;
    const filtered = !!(search.q || search.product || search.stalled);

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Работа" }, { label: "Сделки" }]} />
            <PageTitle title="Сделки">
                <Button asChild variant="outline">
                    <Link to="/applications">Реестр заявлений</Link>
                </Button>
            </PageTitle>
            <div className="flex flex-col gap-4 px-6 pb-6">
                <div className="flex flex-wrap items-center gap-3">
                    <SearchInput aria-label="Поиск сделки" placeholder="Номер заявления, договора или клиент" className="w-80" value={q} onChange={(e) => setQ(e.target.value)} />
                    <NativeSelect
                        aria-label="Продукт"
                        dense
                        className="w-64"
                        value={search.product ? String(search.product) : ""}
                        onChange={(e) => setSearch({ product: e.target.value ? Number(e.target.value) : undefined })}
                    >
                        <option value="">Все продукты</option>
                        {(products.data ?? []).map((p) => (
                            <option key={p.id} value={p.id}>
                                {p.name}
                            </option>
                        ))}
                    </NativeSelect>
                    <label className="flex items-center gap-2 text-[13px]">
                        <Switch checked={!!search.stalled} onCheckedChange={(v) => setSearch({ stalled: v || undefined })} aria-label="Только зависшие" />
                        Только зависшие
                    </label>
                    <div className="ml-auto flex items-center gap-4 text-[13px] text-muted-foreground" data-testid="deal-totals">
                        <span>
                            В работе <b className="font-semibold text-foreground tabular-nums">{open.length}</b>
                        </span>
                        <span className={cn(stalled > 0 && "text-amber-700")}>
                            Зависли <b className="font-semibold tabular-nums">{stalled}</b>
                        </span>
                        <Pipeline deals={open} />
                    </div>
                </div>
                <ErrorBanner error={board.error} />
                {board.isLoading ? (
                    <div className="grid grid-cols-5 gap-3">
                        {columns.map((c) => (
                            <Skeleton key={c.key} className="h-64 rounded-xl" />
                        ))}
                    </div>
                ) : items.length === 0 ? (
                    <EmptyState title={filtered ? "Ничего не нашлось" : "Сделок пока нет"}>
                        {filtered ? (
                            <Button
                                variant="outline"
                                size="sm"
                                onClick={() => {
                                    setQ("");
                                    setSearch({ q: undefined, product: undefined, stalled: undefined });
                                }}
                            >
                                Сбросить фильтры
                            </Button>
                        ) : (
                            <span>Сделка появляется вместе с заявлением и идёт за ним до первого платежа по договору.</span>
                        )}
                    </EmptyState>
                ) : (
                    <div className="grid grid-cols-5 items-start gap-3" role="list" aria-label="Этапы сделок">
                        {columns.map((c) => {
                            const deals = items.filter((d) => c.stages.includes(d.stage));
                            const stalledHere = board.data?.columns.filter((x) => c.stages.includes(x.stage)).reduce((n, x) => n + x.stalled, 0) ?? 0;
                            return (
                                <section key={c.key} role="listitem" aria-label={c.title} data-testid={`deal-column-${c.key}`} className="flex min-w-0 flex-col gap-2 rounded-xl bg-zinc-50 p-2">
                                    <header className="flex items-center gap-2 px-1.5 pt-1">
                                        <span aria-hidden className={cn("size-2 rounded-full", c.dot)} />
                                        <h2 className="text-[13px] font-semibold">{c.title}</h2>
                                        <span className="text-xs text-muted-foreground tabular-nums">{deals.length}</span>
                                        {stalledHere > 0 && (
                                            <Badge variant="warning" className="ml-auto">
                                                {stalledHere} завис.
                                            </Badge>
                                        )}
                                    </header>
                                    <p className="px-1.5 text-xs text-muted-foreground">{c.hint}</p>
                                    <ol className="flex flex-col gap-2">
                                        {deals.map((d) => (
                                            <li key={d.id}>
                                                <Card deal={d} />
                                            </li>
                                        ))}
                                    </ol>
                                </section>
                            );
                        })}
                    </div>
                )}
            </div>
        </div>
    );
}

/** The open pipeline per currency: what the deals in work are worth. */
function Pipeline({ deals }: { deals: DealCard[] }) {
    const sums = new Map<string, number>();
    for (const d of deals) if (d.amount !== null && d.currency) sums.set(d.currency, (sums.get(d.currency) ?? 0) + d.amount);
    if (sums.size === 0) return null;
    return (
        <span>
            В воронке{" "}
            {[...sums].map(([currency, sum], i) => (
                <React.Fragment key={currency}>
                    {i > 0 && " · "}
                    <b className="font-semibold text-foreground tabular-nums">
                        {formatMoney(sum)} {currency}
                    </b>
                </React.Fragment>
            ))}
        </span>
    );
}

function Card({ deal }: { deal: DealCard }) {
    const closed = deal.stage === "Won" || deal.stage === "Lost";
    return (
        <Link
            to="/applications/$applicationId"
            params={{ applicationId: String(deal.id) }}
            data-testid="deal-card"
            className={cn(
                "flex flex-col gap-1.5 rounded-lg border bg-background p-3 text-[13px] shadow-xs transition-colors hover:border-zinc-400 focus-visible:ring-[3px] focus-visible:ring-ring/50 focus-visible:outline-none",
                deal.stalled && !closed && "border-amber-300 bg-amber-50/40",
            )}
        >
            <div className="flex items-center gap-2">
                <span className="font-mono text-xs font-medium">{deal.number}</span>
                {deal.contractNumber && <span className="truncate font-mono text-xs text-muted-foreground">→ {deal.contractNumber}</span>}
            </div>
            <span className="truncate font-medium">{deal.clientName ?? <span className="font-normal text-muted-foreground">Клиент не выбран</span>}</span>
            <span className="truncate text-xs text-muted-foreground">{deal.productName}</span>
            {deal.amount !== null && (
                <span className="tabular-nums">
                    {formatMoney(deal.amount)} {deal.currency}
                </span>
            )}
            {deal.compliance === "Rejected" && <Badge variant="outline" className="w-fit border-red-200 bg-red-50 text-red-800">Комплаенс отклонил</Badge>}
            <DealClock deal={deal} />
        </Link>
    );
}

/** What the deal waits for and how long: the saga's next reminder or deadline, or how it ended. */
export function DealClock({ deal }: { deal: DealCard }) {
    if (deal.stage === "Won")
        return (
            <span className="flex items-center gap-1.5 text-xs text-green-700">
                <CircleCheck className="size-3.5" aria-hidden />
                Первый платёж {deal.closedAt ? formatDate(deal.closedAt.slice(0, 10)) : ""}
            </span>
        );
    if (deal.stage === "Lost")
        return (
            <span className="flex items-center gap-1.5 text-xs text-muted-foreground">
                <CircleX className="size-3.5" aria-hidden />
                {deal.outcome ? outcomeLabels[deal.outcome] : "Закрыта"}
                {deal.closedAt ? ` ${formatDate(deal.closedAt.slice(0, 10))}` : ""}
            </span>
        );
    if (deal.stalled && deal.dueAt)
        return (
            <span className="flex items-center gap-1.5 text-xs font-medium text-amber-800" title={`Срок этапа ${formatDate(deal.dueAt.slice(0, 10))}`}>
                <AlarmClock className="size-3.5" aria-hidden />
                {deal.stage === "Contracted" ? "Платёж просрочен" : "Зависла"} · срок {relative(deal.dueAt)}
            </span>
        );
    return (
        <span className="flex items-center gap-1.5 text-xs text-muted-foreground" title={deal.dueAt ? `Срок этапа ${formatDate(deal.dueAt.slice(0, 10))}` : undefined}>
            <Clock className="size-3.5" aria-hidden />
            на этапе {elapsed(deal.stageSince)}
            {deal.stage === "Contracted" && deal.firstPaymentDue && ` · платёж ${formatDate(deal.firstPaymentDue)}`}
        </span>
    );
}
