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
import { Roles, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { useOrgUnits } from "@/features/admin/api";
import { useProducts } from "@/features/products/api";
import { exportApplications, statusLabels, useApplications, type ApplicationSort, type ApplicationsFilter } from "./api";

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
    const units = useOrgUnits();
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
    const filtered = !!(search.number || search.client || search.product || search.status);
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;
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
                <ErrorBanner error={applications.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Номер" field="number" {...sorting} className="w-44" />
                            <SortHead label="Дата" field="date" {...sorting} className="w-28" />
                            <SortHead label="Клиент" field="client" {...sorting} first="asc" />
                            <SortHead label="Продукт" field="product" {...sorting} first="asc" className="w-64" />
                            <SortHead label="Стоимость" field="cost" {...sorting} className="w-36 text-right" />
                            <TableHead className="w-20">Валюта</TableHead>
                            <SortHead label="Статус" field="status" {...sorting} first="asc" className="w-44" />
                            <TableHead className="w-48">Подразделение</TableHead>
                        </TableRow>
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5">
                                <Input aria-label="Фильтр: номер" className="h-8 text-[13px]" placeholder="Номер" value={number} onChange={(e) => setNumber(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5">
                                <Input aria-label="Фильтр: клиент" className="h-8 text-[13px]" placeholder="Клиент" value={client} onChange={(e) => setClient(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5">
                                <NativeSelect
                                    aria-label="Фильтр: продукт"
                                    dense
                                    value={search.product ? String(search.product) : ""}
                                    onChange={(e) => setSearch({ product: e.target.value ? Number(e.target.value) : undefined })}
                                >
                                    <option value="">Все</option>
                                    {(products.data ?? []).map((p) => (
                                        <option key={p.id} value={p.id}>
                                            {p.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5">
                                <NativeSelect
                                    aria-label="Фильтр: статус"
                                    dense
                                    value={search.status ?? ""}
                                    onChange={(e) => setSearch({ status: (e.target.value || undefined) as ApplicationStatus | undefined })}
                                >
                                    <option value="">Все</option>
                                    {Object.entries(statusLabels).map(([k, label]) => (
                                        <option key={k} value={k}>
                                            {label}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {applications.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={8}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : applications.data?.items.map((a) => (
                                  <TableRow
                                      key={a.id}
                                      className="cursor-pointer hover:bg-zinc-50"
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
                                      <TableCell className="tabular">{formatDate(a.date)}</TableCell>
                                      <TableCell>{a.clientName ?? <span className="text-muted-foreground">{EMPTY}</span>}</TableCell>
                                      <TableCell className="text-zinc-700">
                                          {a.productName} <span className="text-xs text-muted-foreground">v{a.productVersionNumber}</span>
                                      </TableCell>
                                      <TableCell className="tabular text-right">{formatMoney(a.totalCost)}</TableCell>
                                      <TableCell>{a.currency ?? EMPTY}</TableCell>
                                      <TableCell>
                                          <StatusBadge status={a.status} />
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{unitName(a.ownerUnitId)}</TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {applications.data && applications.data.total === 0 && (
                    <EmptyState title={filtered ? "Ничего не нашлось" : "Заявлений пока нет"}>
                        {filtered ? (
                            <Button
                                variant="outline"
                                size="sm"
                                onClick={() => {
                                    setNumber("");
                                    setClient("");
                                    setSearch({ number: undefined, client: undefined, product: undefined, status: undefined });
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
