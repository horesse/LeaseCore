import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { formatDate } from "@/lib/format";
import { AuditTable } from "./audit-table";
import { entityLabel, entityLabels, useAuditJournal, type AuditSearch } from "./api";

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

function UserForm({ value, onApply }: { value?: string; onApply: (user?: string) => void }) {
    const [text, setText] = React.useState(value ?? "");
    return (
        <form
            className="flex items-center gap-2 p-1"
            onSubmit={(e) => {
                e.preventDefault();
                onApply(text.trim() || undefined);
            }}
        >
            <Input aria-label="Имя пользователя" autoFocus className="h-8 w-52 text-[13px]" value={text} onChange={(e) => setText(e.target.value)} placeholder="Часть имени" />
            <Button size="sm" type="submit">
                Применить
            </Button>
        </form>
    );
}

/**
 * CMN-3: the audit journal (Администрирование → Журнал изменений): who changed what and when, across the modules. A
 * register, so filters sit in chips over the table; an employee sees shared data and what their unit and those below
 * own, sensitive values masked without pii.read.
 */
export function AuditPage() {
    const search = useSearch({ from: "/admin/audit" }) as AuditSearch;
    const navigate = useNavigate();
    const journal = useAuditJournal(search);
    const setSearch = (patch: Partial<AuditSearch>) => void navigate({ to: ".", search: ((s: AuditSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const filtered = !!(search.entity || search.user || search.correlation || search.from || search.to);

    return (
        <>
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Журнал изменений" }]} />
            <PageTitle title="Журнал изменений" />
            <div className="flex flex-col gap-3 px-6 pt-4 pb-6">
                <div className="flex flex-wrap items-center gap-2" aria-label="Фильтры">
                    <FilterChip
                        label="Дата"
                        value={search.from || search.to ? `${search.from ? formatDate(search.from) : "…"} – ${search.to ? formatDate(search.to) : "…"}` : null}
                        onClear={() => setSearch({ from: undefined, to: undefined })}
                    >
                        {(close) => <DateRangeForm from={search.from} to={search.to} onApply={(from, to) => (setSearch({ from, to }), close())} />}
                    </FilterChip>
                    <FilterChip
                        label="Объект"
                        value={search.entity ? `${entityLabel(search.entity)}${search.id ? ` №${search.id}` : ""}` : null}
                        onClear={() => setSearch({ entity: undefined, id: undefined })}
                    >
                        {(close) => (
                            <div className="max-h-80 overflow-y-auto">
                                {Object.entries(entityLabels).map(([key, label]) => (
                                    <FilterOption key={key} selected={search.entity === key} onSelect={() => (setSearch({ entity: key, id: undefined }), close())}>
                                        {label}
                                    </FilterOption>
                                ))}
                            </div>
                        )}
                    </FilterChip>
                    <FilterChip label="Кто" value={search.user ?? null} onClear={() => setSearch({ user: undefined })}>
                        {(close) => <UserForm value={search.user} onApply={(user) => (setSearch({ user }), close())} />}
                    </FilterChip>
                    {search.correlation && (
                        <FilterChip label="Запрос" value={search.correlation.slice(0, 8)} onClear={() => setSearch({ correlation: undefined })}>
                            {() => <p className="p-1 font-mono text-xs">{search.correlation}</p>}
                        </FilterChip>
                    )}
                    {filtered && (
                        <Button
                            variant="ghost"
                            size="sm"
                            className="text-muted-foreground"
                            onClick={() => setSearch({ entity: undefined, id: undefined, user: undefined, correlation: undefined, from: undefined, to: undefined })}
                        >
                            Сбросить
                        </Button>
                    )}
                </div>
                <ErrorBanner error={journal.error} />
                {journal.isLoading ? (
                    <div className="flex flex-col gap-2">
                        {[0, 1, 2].map((i) => (
                            <Skeleton key={i} className="h-10" />
                        ))}
                    </div>
                ) : (
                    journal.data && journal.data.items.length > 0 && <AuditTable entries={journal.data.items} onCorrelation={(correlation) => setSearch({ correlation })} />
                )}
                {journal.data && journal.data.total === 0 && <EmptyState title={filtered ? "Ничего не нашлось" : "Изменений пока нет"} />}
                <Pagination total={journal.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}
