import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import type { ApplicationStatus } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { ExportButton } from "@/components/common/export-button";
import { EMPTY, formatDate, formatMoney } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Roles, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { useProducts } from "@/features/products/api";
import { exportApplications, statusLabels, useApplicationStages, useApplications, type ApplicationSort, type ApplicationStage, type ApplicationsFilter } from "./api";

export function StatusBadge({ status }: { status: ApplicationStatus }) {
    const variant = status === "Approved" || status === "Contracted" ? "success" : status === "UnderReview" ? "warning" : status === "Rejected" ? "outline" : "secondary";
    return (
        <Badge variant={variant} data-testid="application-status">
            {statusLabels[status]}
        </Badge>
    );
}

/** APP-5: the application register. A wide register, so filters sit in the column headers (design rules). */
export function ApplicationsPage() {
    const search = useSearch({ from: "/applications" }) as ApplicationsFilter;
    const navigate = useNavigate();
    const { has, isPartner } = useSession();
    const products = useProducts();
    const setSearch = (patch: Partial<ApplicationsFilter>) =>
        void navigate({ to: ".", search: ((s: ApplicationsFilter) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const [number, setNumber] = React.useState(search.number ?? "");
    const [client, setClient] = React.useState(search.client ?? "");
    const debounced = useDebounced({ number: number.trim(), client: client.trim() });
    React.useEffect(() => {
        if (debounced.number !== (search.number ?? "") || debounced.client !== (search.client ?? "")) {
            setSearch({ number: debounced.number || undefined, client: debounced.client || undefined });
        }
    }, [debounced.number, debounced.client]);

    const applications = useApplications(search);
    const stages = useApplicationStages(search);
    const filtered = !!(search.number || search.client || search.product);
    const page = search.page ?? 1;
    const sorting = { sort: search.sort, ascending: !!search.asc, onSort: (sort: ApplicationSort, asc: boolean) => setSearch({ sort, asc: asc || undefined }) };

    return (
        <>
            <Breadcrumbs items={[{ label: "Работа" }, { label: "Заявления" }]} />
            <PageTitle title="Заявления">
                <ExportButton onExport={() => exportApplications(search)} />
                {(has(Roles.DealManager) || isPartner) && (
                    <Button asChild>
                        <Link to="/applications/new">Новое заявление</Link>
                    </Button>
                )}
            </PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <StageCards counts={stages.data} stage={search.stage} onStage={(stage) => setSearch({ stage })} />
                <ErrorBanner error={applications.error ?? stages.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Номер" field="number" {...sorting} className="w-44" />
                            <SortHead label="Клиент и продукт" field="client" {...sorting} first="asc" />
                            <SortHead label="Стоимость" field="cost" {...sorting} className="w-44 text-right" />
                            <SortHead label="Дата заявления" field="date" {...sorting} className="w-36" />
                            <SortHead label="Этап" field="status" {...sorting} first="asc" className="w-44" />
                        </TableRow>
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5">
                                <Input aria-label="Фильтр: номер" className="h-8 text-[13px]" placeholder="Номер" value={number} onChange={(e) => setNumber(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5">
                                <div className="flex gap-2">
                                    <Input aria-label="Фильтр: клиент" className="h-8 text-[13px]" placeholder="Клиент" value={client} onChange={(e) => setClient(e.target.value)} />
                                    <NativeSelect
                                        aria-label="Фильтр: продукт"
                                        dense
                                        className="w-64 shrink-0"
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
                                </div>
                            </TableHead>
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {applications.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={5}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : applications.data?.items.map((a) => (
                                  <TableRow
                                      key={a.id}
                                      className="h-[52px] cursor-pointer hover:bg-zinc-50"
                                      onClick={() => void navigate({ to: "/applications/$applicationId", params: { applicationId: String(a.id) } })}
                                  >
                                      <TableCell className="font-mono text-[13px] font-medium">
                                          <Link
                                              to="/applications/$applicationId"
                                              params={{ applicationId: String(a.id) }}
                                              className="hover:underline"
                                              onClick={(e) => e.stopPropagation()}
                                          >
                                              {a.number}
                                          </Link>
                                      </TableCell>
                                      <TableCell>
                                          <div className="flex flex-col gap-0.5">
                                              <span className="font-medium">{a.clientName ?? <span className="font-normal text-muted-foreground">Клиент не выбран</span>}</span>
                                              <span className="text-xs text-muted-foreground">
                                                  {a.productName}, версия {a.productVersionNumber}
                                              </span>
                                          </div>
                                      </TableCell>
                                      <TableCell className="tabular text-right">{a.totalCost === null ? EMPTY : `${formatMoney(a.totalCost)} ${a.currency ?? ""}`}</TableCell>
                                      <TableCell className="tabular text-zinc-700">{formatDate(a.date)}</TableCell>
                                      <TableCell>
                                          <StatusBadge status={a.status} />
                                      </TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {applications.data && applications.data.total === 0 && (
                    <EmptyState title={filtered ? "Ничего не нашлось" : search.stage === undefined ? "Заявлений без договора нет" : "На этом этапе заявлений нет"}>
                        {filtered ? (
                            <Button
                                variant="outline"
                                size="sm"
                                onClick={() => {
                                    setNumber("");
                                    setClient("");
                                    setSearch({ number: undefined, client: undefined, product: undefined });
                                }}
                            >
                                Сбросить фильтры
                            </Button>
                        ) : (
                            <span>{isPartner ? "Партнёр видит только заявления, в которых он участвует." : "Заявления видны в пределах вашего подразделения и дочерних."}</span>
                        )}
                    </EmptyState>
                )}
                <Pagination total={applications.data?.total ?? 0} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}

type StageStatus = "Draft" | "UnderReview" | "Approved" | "Contracted" | "Rejected" | "Withdrawn";

const stageCards: { stage: ApplicationStage | undefined; label: string; hint: string; dot: string; statuses: StageStatus[] }[] = [
    { stage: undefined, label: "Без договора", hint: "черновики, рассмотрение, одобренные", dot: "bg-zinc-900", statuses: ["Draft", "UnderReview", "Approved"] },
    { stage: "Draft", label: statusLabels.Draft, hint: "заполняет менеджер", dot: "bg-zinc-400", statuses: ["Draft"] },
    { stage: "UnderReview", label: statusLabels.UnderReview, hint: "ждут решения", dot: "bg-amber-500", statuses: ["UnderReview"] },
    { stage: "Approved", label: statusLabels.Approved, hint: "можно заключать договор", dot: "bg-indigo-600", statuses: ["Approved"] },
    { stage: "Contracted", label: statusLabels.Contracted, hint: "договор подписан", dot: "bg-green-600", statuses: ["Contracted"] },
    { stage: "closed", label: "Отклонено, отозвано", hint: "не стали договором", dot: "bg-zinc-300", statuses: ["Rejected", "Withdrawn"] },
    { stage: "all", label: "Все", hint: "за всё время", dot: "bg-zinc-300", statuses: ["Draft", "UnderReview", "Approved", "Contracted", "Rejected", "Withdrawn"] },
];

/** The register's stages as cards with counts (вне ТЗ); a card is the status filter. */
function StageCards({ counts, stage, onStage }: { counts?: { status: string; count: number }[]; stage?: ApplicationStage; onStage: (stage: ApplicationStage | undefined) => void }) {
    const count = (statuses: StageStatus[]) => (counts ? statuses.reduce((n, s) => n + (counts.find((c) => c.status === s)?.count ?? 0), 0) : null);
    return (
        <div role="tablist" aria-label="Этапы" className="grid grid-cols-7 gap-2.5">
            {stageCards.map((card) => {
                const selected = card.stage === stage;
                const n = count(card.statuses);
                return (
                    <button
                        key={card.label}
                        type="button"
                        role="tab"
                        aria-selected={selected}
                        onClick={() => onStage(card.stage)}
                        className={cn(
                            "flex flex-col items-start gap-1 rounded-[10px] border bg-background px-3.5 py-3 text-left transition-colors hover:border-zinc-400",
                            selected && "border-zinc-900 shadow-sm ring-[0.5px] ring-zinc-900",
                        )}
                    >
                        <span className="flex items-center gap-1.5 text-xs text-zinc-600">
                            <span className={cn("size-2 rounded-full", card.dot)} aria-hidden />
                            {card.label}
                        </span>
                        <span className="tabular text-2xl font-semibold tracking-tight" data-testid="stage-count">
                            {n ?? "…"}
                        </span>
                        <span className="text-xs text-muted-foreground">{card.hint}</span>
                    </button>
                );
            })}
        </div>
    );
}
