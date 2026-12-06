import { UnderlineTabs } from "@/components/common/page-header";
import { Select } from "antd";
import { ChevronDown } from "lucide-react";
import { TableToolbar } from "@/components/common/table-toolbar";
import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import type { ApplicationStatus } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button, LinkButton } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { REGISTER_PAGE_SIZE, Pagination } from "@/components/common/pagination";
import { SortHead } from "@/components/common/sort-head";
import { ExportButton } from "@/components/common/export-button";
import { EMPTY, formatDate, formatMoney } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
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
                {(has(Permissions.ApplicationWrite) || isPartner) && (
                    <LinkButton to="/applications/new">Новое заявление</LinkButton>
                )}
            </PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <StageTabs counts={stages.data} stage={search.stage} onStage={(stage) => setSearch({ stage })} />
                <ErrorBanner error={applications.error ?? stages.error} />
                <TableToolbar label="Фильтры заявлений">
                <Input aria-label="Фильтр: номер" size="small" className="w-48" placeholder="Номер" value={number} onChange={(e) => setNumber(e.target.value)} />
                <div className="flex items-center gap-2">
                                    <Input aria-label="Фильтр: клиент" size="small" className="w-48" placeholder="Клиент" value={client} onChange={(e) => setClient(e.target.value)} />
                                    <Select aria-label="Фильтр: продукт" size="small" className="aegis-filter-select w-44" suffixIcon={<ChevronDown size={14} />}
                        value={search.product ?? ""} onChange={(value) => setSearch({ product: typeof value === "number" ? value : undefined })}
                        options={[{ value: "", label: "Все продукты" }, ...(products.data ?? []).map((p) => ({ value: p.id, label: p.name }))]} popupMatchSelectWidth={false}
                        classNames={{ root: search.product ? "aegis-filter-active" : undefined }} title="Продукт" />
                                </div>
                <span className="ml-auto whitespace-nowrap text-xs text-muted-foreground"><span className="mono">{applications.data?.items.length ?? 0}</span> из <span className="mono">{applications.data?.total ?? 0}</span></span>
                </TableToolbar>
                <Table>
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Номер" field="number" {...sorting} className="w-44" />
                            <SortHead label="Клиент и продукт" field="client" {...sorting} first="asc" />
                            <SortHead label="Стоимость" field="cost" {...sorting} className="w-44 text-right" />
                            <SortHead label="Дата заявления" field="date" {...sorting} className="w-36" />
                            <SortHead label="Этап" field="status" {...sorting} first="asc" className="w-44" />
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
                <Pagination total={applications.data?.total ?? 0} size={search.size ?? REGISTER_PAGE_SIZE} onSize={(size) => setSearch({ size: size === REGISTER_PAGE_SIZE ? undefined : size })} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}

const stages: { key: ApplicationStage | "open"; label: string; statuses: ApplicationStatus[] }[] = [
    { key: "open", label: "Без договора", statuses: ["Draft", "UnderReview", "Approved"] },
    { key: "Draft", label: statusLabels.Draft, statuses: ["Draft"] },
    { key: "UnderReview", label: statusLabels.UnderReview, statuses: ["UnderReview"] },
    { key: "Approved", label: statusLabels.Approved, statuses: ["Approved"] },
    { key: "Contracted", label: statusLabels.Contracted, statuses: ["Contracted"] },
    { key: "closed", label: "Отклонено, отозвано", statuses: ["Rejected", "Withdrawn", "Expired"] },
    { key: "all", label: "Все", statuses: ["Draft", "UnderReview", "Approved", "Contracted", "Rejected", "Withdrawn", "Expired"] },
];

function StageTabs({ counts, stage, onStage }: { counts?: { status: string; count: number }[]; stage?: ApplicationStage; onStage: (stage: ApplicationStage | undefined) => void }) {
    const byStatus = new Map((counts ?? []).map(({ status, count }) => [status, count]));
    return (
        <UnderlineTabs label="Этапы" current={stage ?? "open"} onSelect={(key) => onStage(key === "open" ? undefined : key)}
            items={stages.map(({ key, label, statuses }) => ({
                key, label, count: counts && statuses.reduce((total, status) => total + (byStatus.get(status) ?? 0), 0),
            }))} />
    );
}
