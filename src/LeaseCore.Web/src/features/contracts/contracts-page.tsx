import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import type { ContractStatus } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination } from "@/components/common/pagination";
import { EMPTY, formatDate, formatMoney } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { useOrgUnits } from "@/features/admin/api";
import { useProducts } from "@/features/products/api";
import { complianceLabels } from "@/features/parties/compliance";
import { contractStatusLabels, useContracts, type ContractsFilter } from "./api";

export function ContractStatusBadge({ status }: { status: ContractStatus }) {
    const variant = status === "Active" ? "success" : status === "Signed" ? "default" : status === "Terminated" ? "outline" : "secondary";
    return (
        <Badge variant={variant} data-testid="contract-status" className={status === "Signed" ? "bg-indigo-100 text-indigo-800" : undefined}>
            {contractStatusLabels[status]}
        </Badge>
    );
}

/** CTR-1: the contract register. Filters in the column headers, 50 rows to a page (design rules). */
export function ContractsPage() {
    const search = useSearch({ from: "/contracts" }) as ContractsFilter;
    const navigate = useNavigate();
    const units = useOrgUnits();
    const products = useProducts();
    const setSearch = (patch: Partial<ContractsFilter>) =>
        void navigate({ to: ".", search: ((s: ContractsFilter) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    const [number, setNumber] = React.useState(search.number ?? "");
    const [client, setClient] = React.useState(search.client ?? "");
    const debounced = useDebounced({ number: number.trim(), client: client.trim() });
    React.useEffect(() => {
        if (debounced.number !== (search.number ?? "") || debounced.client !== (search.client ?? "")) {
            setSearch({ number: debounced.number || undefined, client: debounced.client || undefined });
        }
    }, [debounced.number, debounced.client]);

    const contracts = useContracts(search);
    const filtered = !!(search.number || search.client || search.product || search.status || search.from || search.to);
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;

    return (
        <>
            <Breadcrumbs items={[{ label: "Работа" }, { label: "Договоры" }]} />
            <PageTitle title="Договоры" />
            <div className="flex flex-col gap-3 px-6 pb-6">
                <ErrorBanner error={contracts.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-48">Номер</TableHead>
                            <TableHead className="w-[300px]">Подписан</TableHead>
                            <TableHead>Клиент</TableHead>
                            <TableHead className="w-56">Продукт</TableHead>
                            <TableHead className="w-36 text-right">Стоимость</TableHead>
                            <TableHead className="w-36 text-right">Финансирование</TableHead>
                            <TableHead className="w-36">Статус</TableHead>
                            <TableHead className="w-36">Комплаенс</TableHead>
                            <TableHead className="w-44">Подразделение</TableHead>
                        </TableRow>
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5">
                                <Input aria-label="Фильтр: номер" className="h-8 text-[13px]" placeholder="Номер" value={number} onChange={(e) => setNumber(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5">
                                <div className="flex items-center gap-1.5">
                                    <DateInput aria-label="Подписан с" className="h-8 w-[120px] text-[13px]" value={search.from} onValueChange={(v) => (v ?? undefined) !== search.from && setSearch({ from: v ?? undefined })} />
                                    <span className="text-muted-foreground">–</span>
                                    <DateInput aria-label="Подписан по" className="h-8 w-[120px] text-[13px]" value={search.to} onValueChange={(v) => (v ?? undefined) !== search.to && setSearch({ to: v ?? undefined })} />
                                </div>
                            </TableHead>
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
                                    onChange={(e) => setSearch({ status: (e.target.value || undefined) as ContractStatus | undefined })}
                                >
                                    <option value="">Все</option>
                                    {Object.entries(contractStatusLabels).map(([k, label]) => (
                                        <option key={k} value={k}>
                                            {label}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {contracts.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={9}>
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
                                          <Link to="/contracts/$contractId" params={{ contractId: String(c.id) }} className="hover:underline" onClick={(e) => e.stopPropagation()}>
                                              {c.number}
                                          </Link>
                                      </TableCell>
                                      <TableCell className="tabular">{formatDate(c.signedOn)}</TableCell>
                                      <TableCell>{c.clientName}</TableCell>
                                      <TableCell className="text-zinc-700">{c.productName}</TableCell>
                                      <TableCell className="tabular text-right">
                                          {formatMoney(c.cost)} <span className="text-xs text-muted-foreground">{c.currency}</span>
                                      </TableCell>
                                      <TableCell className="tabular text-right">{formatMoney(c.financed)}</TableCell>
                                      <TableCell>
                                          <ContractStatusBadge status={c.status} />
                                      </TableCell>
                                      <TableCell className={c.compliance === "Approved" ? "text-zinc-700" : "text-amber-800"}>{complianceLabels[c.compliance]}</TableCell>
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
                                    setNumber("");
                                    setClient("");
                                    setSearch({ number: undefined, client: undefined, product: undefined, status: undefined, from: undefined, to: undefined });
                                }}
                            >
                                Сбросить фильтры
                            </Button>
                        ) : (
                            <span>Договор заключается из одобренного заявления кнопкой «Заключить договор».</span>
                        )}
                    </EmptyState>
                )}
                <Pagination total={contracts.data?.total ?? 0} page={search.page ?? 1} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}
