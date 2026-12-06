import { Select } from "antd";
import { ChevronDown, Search } from "lucide-react";
import { TableToolbar } from "@/components/common/table-toolbar";
import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, Plus, X } from "lucide-react";
import type { ContractStatus } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { REGISTER_PAGE_SIZE, Pagination } from "@/components/common/pagination";
import { ExportButton } from "@/components/common/export-button";
import { cn } from "@/lib/utils";
import { useSession } from "@/lib/session";
import { EMPTY, formatDate, formatMoney, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { useOrgUnits } from "@/features/structure/queries";
import { useProducts } from "@/features/products/api";
import { complianceLabels } from "@/features/parties/compliance";
import { exportContracts, useContractSearch, useSearchableCharacteristics, type ContractSearch, type ContractSort } from "@/features/search/api";
import { CharacteristicFilterDialog, describeFilter } from "@/features/search/characteristic-filter";
import { contractStatusLabels, labelOf } from "./api";

/** The status of a contract; the search index sends it as a plain string. */
export function ContractStatusBadge({ status }: { status: ContractStatus | string }) {
    const variant = status === "Active" ? "success" : status === "Signed" ? "default" : status === "Terminated" ? "outline" : "secondary";
    return (
        <Badge variant={variant} data-testid="contract-status" className={status === "Signed" ? "bg-blue-100 text-blue-800" : undefined}>
            {labelOf(contractStatusLabels, status)}
        </Badge>
    );
}

/** A column header that sorts the register: the first click sorts descending, the next one ascending. */
function SortHead({ label, field, search, onSort, className }: { label: string; field: ContractSort; search: ContractSearch; onSort: (sort: ContractSort, asc: boolean) => void; className?: string }) {
    const active = (search.sort ?? (search.q ? undefined : "signedOn")) === field;
    return (
        <TableHead className={className} aria-sort={active ? (search.asc ? "ascending" : "descending") : undefined}>
            <button type="button" className={cn("inline-flex items-center gap-1 hover:text-foreground", active && "text-foreground")} onClick={() => onSort(field, active ? !search.asc : false)}>
                {label}
                {active && (search.asc ? <ArrowUp className="size-3.5" aria-hidden /> : <ArrowDown className="size-3.5" aria-hidden />)}
            </button>
        </TableHead>
    );
}

/**
 * SRC-1, SRC-2, SRC-3: the contract register from the search index. Filters in the column headers and by any item
 * characteristic above the table, sorting by the headers, 50 rows to a page (design rules).
 */
export function ContractsPage() {
    const search = useSearch({ from: "/contracts" }) as ContractSearch;
    const navigate = useNavigate();
    const units = useOrgUnits();
    const products = useProducts();
    const characteristics = useSearchableCharacteristics();
    const [adding, setAdding] = React.useState(false);
    const { isPartner, isStaff } = useSession();
    const showOverdue = isStaff && !isPartner;
    const setSearch = (patch: Partial<ContractSearch>) =>
        void navigate({ to: ".", search: ((s: ContractSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const [q, setQ] = React.useState(search.q ?? "");
    const debounced = useDebounced(q.trim());
    React.useEffect(() => {
        if (debounced !== (search.q ?? "")) setSearch({ q: debounced || undefined });
    }, [debounced]);

    const contracts = useContractSearch(search);
    const filters = search.chr ?? [];
    const filtered = !!(search.q || search.product || search.status || search.from || search.to || search.overdue || filters.length);
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;
    const onSort = (sort: ContractSort, asc: boolean) => setSearch({ sort, asc: asc || undefined });

    return (
        <>
            <Breadcrumbs items={[{ label: "Работа" }, { label: "Договоры" }]} />
            <PageTitle title="Договоры">
                <ExportButton onExport={() => exportContracts(search)} />
            </PageTitle>
            {showOverdue && (
                <nav className="flex gap-1 border-b bg-card px-6" aria-label="Виды">
                    {[
                        { overdue: false, label: "Все" },
                        { overdue: true, label: "С просрочкой" },
                    ].map((t) => (
                        <button
                            key={t.label}
                            type="button"
                            aria-current={!!search.overdue === t.overdue ? "page" : undefined}
                            onClick={() => setSearch({ overdue: t.overdue || undefined })}
                            className={cn(
                                "-mb-px flex h-9 items-center border-b-2 px-3 text-sm",
                                !!search.overdue === t.overdue ? "border-primary font-medium text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
                            )}
                        >
                            {t.label}
                        </button>
                    ))}
                </nav>
            )}
            <div className={cn("flex flex-col gap-3 px-6 pb-6", showOverdue && "pt-4")}>
                <ErrorBanner error={contracts.error} />
                <TableToolbar label="Фильтры договоров">
                <Input
                                    aria-label="Поиск: номер, клиент, УНП, VIN"
                                    size="small" className="w-[240px]" prefix={<Search size={16} className="text-muted-foreground" aria-hidden />}
                                    placeholder="Номер, клиент, УНП, VIN"
                                    value={q}
                                    onChange={(e) => setQ(e.target.value)}
                                />
                <div className="flex items-center gap-1.5">
                                    <DateInput aria-label="Подписан с" size="small" className="w-[110px] px-2 text-[13px]" value={search.from} onValueChange={(v) => (v ?? undefined) !== search.from && setSearch({ from: v ?? undefined })} />
                                    <span className="text-muted-foreground">–</span>
                                    <DateInput aria-label="Подписан по" size="small" className="w-[110px] px-2 text-[13px]" value={search.to} onValueChange={(v) => (v ?? undefined) !== search.to && setSearch({ to: v ?? undefined })} />
                                </div>
                <Select aria-label="Фильтр: продукт" size="small" className="aegis-filter-select w-44" suffixIcon={<ChevronDown size={14} />}
                        value={search.product ?? ""} onChange={(value) => setSearch({ product: typeof value === "number" ? value : undefined })}
                        options={[{ value: "", label: "Все продукты" }, ...(products.data ?? []).map((p) => ({ value: p.id, label: p.name }))]} popupMatchSelectWidth={false}
                        classNames={{ root: search.product ? "aegis-filter-active" : undefined }} title="Продукт" />
                <Select aria-label="Фильтр: статус" size="small" className="aegis-filter-select w-44" suffixIcon={<ChevronDown size={14} />}
                        value={search.status ?? ""} onChange={(value) => setSearch({ status: (value || undefined) as ContractStatus | undefined })}
                        options={[{ value: "", label: "Все статусы" }, ...Object.entries(contractStatusLabels).map(([value, label]) => ({ value: value as ContractStatus, label }))]} popupMatchSelectWidth={false}
                        classNames={{ root: search.status ? "aegis-filter-active" : undefined }} title="Статус" />
                    {filters.map((filter, index) => (
                        <span key={index} data-testid="characteristic-filter" className="flex h-8 items-center gap-1 border border-blue-200 bg-blue-50 pl-2 text-[13px] text-blue-700">
                            {describeFilter(filter, characteristics.data)}
                            <Button variant="ghost" size="icon" aria-label="Убрать фильтр"
                                onClick={() => setSearch({ chr: filters.length > 1 ? filters.filter((_, i) => i !== index) : undefined })}>
                                <X aria-hidden />
                            </Button>
                        </span>
                    ))}
                    <Button variant="outline" size="sm" onClick={() => setAdding(true)}><Plus aria-hidden /> Фильтр по характеристике</Button>
                <span className="ml-auto whitespace-nowrap text-xs text-muted-foreground"><span className="mono">{contracts.data?.items.length ?? 0}</span> из <span className="mono">{contracts.data?.total ?? 0}</span></span>
                </TableToolbar>
                <Table className="[&_.ant-table-content]:overflow-x-auto" aria-label="Реестр договоров">
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Номер" field="number" search={search} onSort={onSort} className="w-56" />
                            <SortHead label="Подписан" field="signedOn" search={search} onSort={onSort} className="w-[232px]" />
                            <SortHead label="Клиент" field="client" search={search} onSort={onSort} className="min-w-44" />
                            <SortHead label="Продукт" field="product" search={search} onSort={onSort} className="w-48" />
                            <SortHead label="Стоимость" field="cost" search={search} onSort={onSort} className="w-36 text-right" />
                            <SortHead label="Финансирование" field="financed" search={search} onSort={onSort} className="w-36 text-right" />
                            {showOverdue && <SortHead label="Просрочка" field="overdue" search={search} onSort={onSort} className="w-28 text-right" />}
                            <SortHead label="Статус" field="status" search={search} onSort={onSort} className="w-36" />
                            <TableHead className="w-36">Комплаенс</TableHead>
                            <TableHead className="w-44">Подразделение</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {contracts.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={showOverdue ? 10 : 9}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : contracts.data?.items.map((c) => (
                                  <TableRow
                                      key={c.id}
                                      className="cursor-pointer hover:bg-zinc-50"
                                      onClick={() => void navigate({ to: "/contracts/$contractId", params: { contractId: String(c.id) } })}
                                  >
                                      <TableCell className="font-mono text-[13px] font-medium">
                                          <Link to="/contracts/$contractId" params={{ contractId: String(c.id) }} className="mono whitespace-nowrap hover:underline" onClick={(e) => e.stopPropagation()}>
                                              {c.number}
                                          </Link>
                                      </TableCell>
                                      <TableCell className="tabular">{formatDate(c.signedOn)}</TableCell>
                                      <TableCell>
                                          {c.clientName}
                                          {c.assetTypes.length > 0 && <div className="text-xs text-muted-foreground">{c.assetTypes.join(", ")}</div>}
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{c.productName}</TableCell>
                                      <TableCell className="tabular whitespace-nowrap text-right">
                                          {formatMoney(c.cost)} <span className="text-xs text-muted-foreground">{c.currency}</span>
                                      </TableCell>
                                      <TableCell className="tabular whitespace-nowrap text-right">{formatMoney(c.financed)}</TableCell>
                                      {showOverdue && (
                                          <TableCell
                                              className={cn("tabular text-right", c.overdueSince ? "font-medium text-amber-700" : "text-zinc-400")}
                                              title={c.overdue ? `${formatMoney(c.overdue)} с ${formatDate(c.overdueSince!)}` : undefined}
                                              data-testid="contract-overdue"
                                          >
                                              {c.overdueSince ? `${overdueDays(c.overdueSince)} дн.` : EMPTY}
                                          </TableCell>
                                      )}
                                      <TableCell>
                                          <ContractStatusBadge status={c.status} />
                                      </TableCell>
                                      <TableCell className={c.compliance === "Approved" ? "text-zinc-700" : "text-amber-800"}>
                                          {labelOf(complianceLabels, c.compliance)}
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{unitName(c.ownerUnitId)}</TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {contracts.data && contracts.data.total === 0 && (
                    <EmptyState title={filtered ? "Ничего не нашлось" : "Договоров пока нет"}>
                        {filtered ? (
                            <Button
                                variant="outline"
                                size="sm"
                                onClick={() => {
                                    setQ("");
                                    setSearch({ q: undefined, product: undefined, status: undefined, from: undefined, to: undefined, overdue: undefined, chr: undefined });
                                }}
                            >
                                Сбросить фильтры
                            </Button>
                        ) : (
                            <span>Договор заключается из одобренного заявления кнопкой «Заключить договор».</span>
                        )}
                    </EmptyState>
                )}
                <Pagination total={contracts.data?.total ?? 0} size={search.size ?? REGISTER_PAGE_SIZE} onSize={(size) => setSearch({ size: size === REGISTER_PAGE_SIZE ? undefined : size })} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <CharacteristicFilterDialog
                open={adding}
                characteristics={characteristics.data ?? []}
                onClose={() => setAdding(false)}
                onAdd={(f) => {
                    setAdding(false);
                    setSearch({ chr: [...filters, f] });
                }}
            />
        </>
    );
}

/** Whole days from the first unpaid due date to today, as in the register of the design: «12 дн.». */
function overdueDays(since: string): number {
    return Math.max(0, Math.round((Date.parse(today()) - Date.parse(since)) / 86_400_000));
}
