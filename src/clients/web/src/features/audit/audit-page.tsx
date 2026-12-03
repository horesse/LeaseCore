import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { getAuditExportUrl, useAuditUsers } from "@/api/generated/audit/audit";
import type { AuditAction, AuditEntryDto as AuditEntry, AuditSection } from "@/api/generated/model";
import { download } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { FilterChip, FilterOption } from "@/components/common/filter-chip";
import { PageHeader } from "@/components/common/page-header";
import { Pagination } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { AdminLayout } from "@/features/admin/admin-layout";
import { Badge } from "@/components/common/detail-ui";
import { actionLabels, entityLabel, exportParams, sectionLabels, useAuditJournal, type AuditSearch } from "./api";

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

/** Where the object of an entry opens: its aggregate's card, when there is one. */
function ObjectLink({ entry, children }: { entry: AuditEntry; children: React.ReactNode }) {
    const id = String(entry.rootId ?? entry.entityId ?? "");
    const className = "hover:underline";
    if (!id) return <>{children}</>;
    switch (entry.rootEntity ?? entry.entity) {
        case "contracts.Contract":
            return (
                <Link to="/contracts/$contractId" params={{ contractId: id }} search={{ tab: "history" }} className={className}>
                    {children}
                </Link>
            );
        case "origination.Application":
            return (
                <Link to="/applications/$applicationId" params={{ applicationId: id }} className={className}>
                    {children}
                </Link>
            );
        case "parties.Party":
            return (
                <Link to="/parties/$partyId" params={{ partyId: id }} className={className}>
                    {children}
                </Link>
            );
        case "parties.AccessRole":
            return (
                <Link to="/admin/roles/$roleId" params={{ roleId: id }} className={className}>
                    {children}
                </Link>
            );
        default:
            return <>{children}</>;
    }
}

function What({ entry }: { entry: AuditEntry }) {
    return (
        <div className="flex min-w-0 flex-col">
            <ObjectLink entry={entry}>
                <span className="font-medium">{entry.what}</span>
            </ObjectLink>
            {entry.detail && (
                <span className="truncate text-xs text-muted-foreground" title={entry.detail}>
                    {entry.detail}
                </span>
            )}
        </div>
    );
}

const sections = Object.keys(sectionLabels) as AuditSection[];
const actions = Object.keys(actionLabels) as AuditAction[];

/**
 * Design A10 «Журнал изменений» (CMN-3): who did what and when, across the product, with where they did it from. Filters
 * sit in chips over the table: the period, who, the section of the product, the kind of action, and a search over a
 * contract number, a person or a login. An employee sees shared data and what their unit and those below own, sensitive
 * values masked without pii.read (ORG-9); the export to Excel takes the same rows.
 */
export function AuditPage() {
    const search = useSearch({ from: "/admin/audit" }) as AuditSearch;
    const navigate = useNavigate();
    const journal = useAuditJournal(search);
    const users = useAuditUsers();
    const setSearch = (patch: Partial<AuditSearch>) => void navigate({ to: ".", search: ((s: AuditSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const [text, setText] = React.useState(search.q ?? "");
    const q = useDebounced(text.trim());
    React.useEffect(() => {
        if ((search.q ?? "") !== q) setSearch({ q: q || undefined });
    }, [q]);
    const [exporting, setExporting] = React.useState(false);
    const [exportError, setExportError] = React.useState<unknown>(null);
    const filtered = !!(search.entity || search.user || search.correlation || search.from || search.to || search.section || search.action || search.q);
    const userName = (id: string) => users.data?.find((u) => u.userId === id)?.userName ?? id;

    const exportExcel = () => {
        setExporting(true);
        setExportError(null);
        download(getAuditExportUrl(exportParams(search)))
            .catch(setExportError)
            .finally(() => setExporting(false));
    };

    return (
        <AdminLayout active="audit">
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Журнал изменений" }]}
                title="Журнал изменений"
                actions={
                    <Button variant="outline" pending={exporting} onClick={exportExcel}>
                        Экспорт в Excel
                    </Button>
                }
            />
            <div className="flex flex-wrap items-center gap-2" aria-label="Фильтры">
                <FilterChip
                    label="Период"
                    value={search.from || search.to ? `${search.from ? formatDate(search.from) : "…"} – ${search.to ? formatDate(search.to) : "…"}` : null}
                    onClear={() => setSearch({ from: undefined, to: undefined })}
                >
                    {(close) => <DateRangeForm from={search.from} to={search.to} onApply={(from, to) => (setSearch({ from, to }), close())} />}
                </FilterChip>
                <FilterChip label="Кто" value={search.user ? userName(search.user) : null} onClear={() => setSearch({ user: undefined })}>
                    {(close) => (
                        <div className="max-h-80 overflow-y-auto">
                            {(users.data ?? []).map((u) => (
                                <FilterOption key={u.userId} selected={search.user === u.userId} onSelect={() => (setSearch({ user: u.userId }), close())}>
                                    {u.userId === "system" ? "Система" : (u.userName ?? u.userId)}
                                </FilterOption>
                            ))}
                            {users.data?.length === 0 && <p className="p-2 text-[13px] text-muted-foreground">За 90 дней никто ничего не менял.</p>}
                        </div>
                    )}
                </FilterChip>
                <FilterChip label="Раздел" value={search.section ? sectionLabels[search.section] : null} onClear={() => setSearch({ section: undefined })}>
                    {(close) =>
                        sections.map((s) => (
                            <FilterOption key={s} selected={search.section === s} onSelect={() => (setSearch({ section: s }), close())}>
                                {sectionLabels[s]}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                <FilterChip label="Действие" value={search.action ? actionLabels[search.action] : null} onClear={() => setSearch({ action: undefined })}>
                    {(close) =>
                        actions.map((a) => (
                            <FilterOption key={a} selected={search.action === a} onSelect={() => (setSearch({ action: a }), close())}>
                                {actionLabels[a]}
                            </FilterOption>
                        ))
                    }
                </FilterChip>
                {search.entity && (
                    <FilterChip label="Объект" value={`${entityLabel(search.entity)}${search.id ? ` № ${search.id}` : ""}`} onClear={() => setSearch({ entity: undefined, id: undefined })}>
                        {() => <p className="p-1 text-[13px]">{entityLabel(search.entity!)}</p>}
                    </FilterChip>
                )}
                {search.correlation && (
                    <FilterChip label="Запрос" value={search.correlation.slice(0, 8)} onClear={() => setSearch({ correlation: undefined })}>
                        {() => <p className="p-1 font-mono text-xs">{search.correlation}</p>}
                    </FilterChip>
                )}
                <SearchInput aria-label="Поиск по журналу" placeholder="Номер договора, лицо, логин" className="w-[280px]" value={text} onChange={(e) => setText(e.target.value)} />
                {filtered && (
                    <Button
                        variant="ghost"
                        size="sm"
                        className="text-muted-foreground"
                        onClick={() => {
                            setText("");
                            setSearch({ entity: undefined, id: undefined, user: undefined, correlation: undefined, from: undefined, to: undefined, section: undefined, action: undefined, q: undefined });
                        }}
                    >
                        Сбросить
                    </Button>
                )}
            </div>
            <ErrorBanner error={journal.error ?? exportError} />
            {journal.isLoading ? (
                <Skeleton className="h-80" />
            ) : journal.data && journal.data.items.length > 0 ? (
                <div className="overflow-hidden rounded-xl border bg-card">
                    <Table aria-label="Журнал изменений">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-36">Когда</TableHead>
                                <TableHead className="w-48">Кто</TableHead>
                                <TableHead className="w-36">Раздел</TableHead>
                                <TableHead>Что сделано</TableHead>
                                <TableHead className="w-32">Откуда</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {journal.data.items.map((e) => (
                                <TableRow key={e.id} data-testid="audit-row">
                                    <TableCell className="py-2 whitespace-nowrap tabular-nums">{formatMoment(e.occurredAt)}</TableCell>
                                    <TableCell>{e.userId === "system" ? <span className="text-muted-foreground">Система</span> : (e.userName ?? e.userId)}</TableCell>
                                    <TableCell>
                                        <Badge>{sectionLabels[e.section]}</Badge>
                                    </TableCell>
                                    <TableCell className="max-w-0">
                                        <What entry={e} />
                                    </TableCell>
                                    <TableCell className="font-mono text-xs text-muted-foreground">
                                        {e.correlationId ? (
                                            <button type="button" title={`Запрос ${e.correlationId}`} className="hover:text-foreground hover:underline" onClick={() => setSearch({ correlation: e.correlationId! })}>
                                                {e.ipAddress ?? e.correlationId.slice(0, 8)}
                                            </button>
                                        ) : (
                                            (e.ipAddress ?? EMPTY)
                                        )}
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </div>
            ) : (
                journal.data && <EmptyState title={filtered ? "Ничего не нашлось" : "Изменений пока нет"} />
            )}
            <Pagination total={journal.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
        </AdminLayout>
    );
}
