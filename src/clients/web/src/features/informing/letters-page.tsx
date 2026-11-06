import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { ExportButton } from "@/components/common/export-button";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { Box, PageBody, PageHeader, UnderlineTabs } from "@/components/common/page-header";
import { Pagination } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { download } from "@/api/client";
import { getLetterExportLettersUrl, useSubscriptionList } from "@/api/generated/informing/informing";
import type { LetterStatus } from "@/api/generated/model";
import { formatDate, today } from "@/lib/format";
import { useCatalog, useLetters, type LettersSearch } from "./api";
import { LetterModal } from "./letter-modal";
import { LettersTable } from "./letters-table";

type Tab = "all" | LetterStatus | "awaiting";

/** «09.09 – 08.10.2026». */
function period(from?: string, to?: string): string | null {
    if (!from && !to) return null;
    if (!to) return `с ${formatDate(from)}`;
    if (!from) return `по ${formatDate(to)}`;
    return `${formatDate(from).slice(0, 5)} – ${formatDate(to)}`;
}

function daysAgo(days: number): string {
    const d = new Date(`${today()}T00:00:00`);
    d.setDate(d.getDate() - days + 1);
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

function PeriodPicker({ from, to, onApply }: { from?: string; to?: string; onApply: (from?: string, to?: string) => void }) {
    const [start, setStart] = React.useState<string | null>(from ?? null);
    const [end, setEnd] = React.useState<string | null>(to ?? null);
    return (
        <div className="flex w-72 flex-col gap-2 p-1">
            {[7, 30, 90].map((n) => (
                <FilterOption key={n} onSelect={() => onApply(daysAgo(n), today())}>
                    Последние {n} дней
                </FilterOption>
            ))}
            <div className="flex items-center gap-2 border-t pt-2">
                <DateInput aria-label="С" value={start} onValueChange={setStart} className="w-[120px]" />
                <span className="text-muted-foreground">–</span>
                <DateInput aria-label="По" value={end} onValueChange={setEnd} className="w-[120px]" />
            </div>
            <Button size="sm" onClick={() => onApply(start ?? undefined, end ?? undefined)}>
                Применить
            </Button>
        </div>
    );
}

/** Design I5 «Журнал писем»: every letter by status, what went to the client and why one did not; a letter opens in I6. */
export function LettersPage() {
    const search = useSearch({ from: "/informing/letters" }) as LettersSearch;
    const navigate = useNavigate();
    const filters = { ...search, status: undefined, awaitingEmail: undefined };
    const letters = useLetters(search);
    const counted = useLetters({ ...filters, page: 1 }, 1);
    const subscriptions = useSubscriptionList();
    const catalog = useCatalog();
    const go = (patch: Partial<LettersSearch>) =>
        void navigate({ to: "/informing/letters", search: ((s: LettersSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const counts = counted.data?.counts ?? letters.data?.counts ?? {};
    const all = (["Queued", "Sent", "Failed", "Skipped"] as const).reduce((a, s) => a + (counts[s] ?? 0), 0);
    const tab: Tab = search.awaitingEmail ? "awaiting" : (search.status ?? "all");
    const subscription = (subscriptions.data ?? []).find((s) => s.id === search.subscription);
    const event = catalog.data?.events.find((e) => e.event === search.event);
    const tabs: { key: Tab; label: string; count: number }[] = [
        { key: "all", label: "Все", count: all },
        { key: "Queued", label: "В очереди", count: counts.Queued ?? 0 },
        { key: "Sent", label: "Доставлены", count: counts.Sent ?? 0 },
        { key: "Failed", label: "Не доставлены", count: counts.Failed ?? 0 },
        { key: "Skipped", label: "Отменены", count: counts.Skipped ?? 0 },
    ];
    if ((counts.AwaitingEmail ?? 0) > 0 || tab === "awaiting") tabs.push({ key: "awaiting", label: "Ждут почту", count: counts.AwaitingEmail ?? 0 });

    const exportLetters = () =>
        download(
            getLetterExportLettersUrl({
                status: search.status,
                awaitingEmail: search.awaitingEmail || undefined,
                subscriptionId: search.subscription,
                event: search.event,
                q: search.q || undefined,
                from: search.from,
                to: search.to,
            }),
        );

    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Журнал писем" }]} title="Журнал писем" actions={<ExportButton onExport={exportLetters} />} />
            <UnderlineTabs
                label="Статус"
                current={tab}
                onSelect={(k) => go({ status: k === "all" || k === "awaiting" ? undefined : k, awaitingEmail: k === "awaiting" ? true : undefined })}
                items={tabs}
            />
            <div className="flex flex-wrap items-center gap-2">
                <SearchInput
                    aria-label="Поиск письма"
                    placeholder="Получатель, договор или тема"
                    className="w-[340px]"
                    defaultValue={search.q ?? ""}
                    onChange={(e) => go({ q: e.target.value.trim() || undefined })}
                />
                <FilterChip label="Период" value={period(search.from, search.to)} onClear={() => go({ from: undefined, to: undefined })}>
                    {(done) => <PeriodPicker from={search.from} to={search.to} onApply={(from, to) => (go({ from, to }), done())} />}
                </FilterChip>
                <FilterChip label="Подписка" value={subscription?.name ?? (search.subscription ? `№${search.subscription}` : null)} onClear={() => go({ subscription: undefined })}>
                    {(done) =>
                        (subscriptions.data ?? []).map((s) => (
                            <FilterOption key={s.id} selected={search.subscription === s.id} onSelect={() => (go({ subscription: s.id }), done())}>
                                {s.name}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <FilterChip label="Событие" value={event?.name ?? search.event ?? null} onClear={() => go({ event: undefined })}>
                    {(done) =>
                        (catalog.data?.events ?? []).map((e) => (
                            <FilterOption key={e.event} selected={search.event === e.event} onSelect={() => (go({ event: e.event }), done())}>
                                {e.name}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
            </div>
            <ErrorBanner error={letters.error} />
            {letters.isLoading ? (
                <Skeleton className="h-60" />
            ) : letters.data && letters.data.items.length > 0 ? (
                <Box className="overflow-x-auto">
                    <LettersTable letters={letters.data.items} onOpen={(id) => void navigate({ to: "/informing/letters", search: ((s: LettersSearch) => ({ ...s, letter: id })) as never })} />
                </Box>
            ) : (
                <EmptyState title={all === 0 ? "Писем пока нет" : "Ничего не нашлось"}>{all === 0 && "Письма появятся, когда наступят события включённых подписок."}</EmptyState>
            )}
            <Pagination total={letters.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => go({ page: p > 1 ? p : undefined })} />
            <p className="text-xs text-muted-foreground">Адреса скрыты без права «pii.read». Письмо собирается один раз, когда уходит, и при повторной попытке не меняется.</p>
            {search.letter !== undefined && (
                <LetterModal letterId={search.letter} onClose={() => void navigate({ to: "/informing/letters", search: ((s: LettersSearch) => ({ ...s, letter: undefined })) as never })} />
            )}
        </PageBody>
    );
}
