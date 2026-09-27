import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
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
import { EMPTY } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { useDebounced } from "@/lib/use-debounced";
import { useOrgUnits } from "@/features/admin/api";
import { exportParties, kindLabels, roleLabel, useParties, type PartiesFilter, type PartySort } from "./api";

/** PER-1, PER-2: the party register. A wide register, so filters sit in the column headers. */
export function PartiesPage() {
    const search = useSearch({ from: "/parties" }) as PartiesFilter;
    const navigate = useNavigate();
    const { has, isPartner } = useSession();
    const units = useOrgUnits();
    const setSearch = (patch: Partial<PartiesFilter>) =>
        void navigate({ to: ".", search: ((s: PartiesFilter) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    // The name filter goes to the server, so it waits until typing stops.
    const [name, setName] = React.useState(search.q ?? "");
    const debounced = useDebounced(name.trim());
    React.useEffect(() => {
        if (debounced !== (search.q ?? "")) setSearch({ q: debounced || undefined });
    }, [debounced]);

    const parties = useParties(search);
    const filtered = !!(search.q || search.kind || search.role);
    const unitName = (id: number) => units.data?.find((u) => u.id === id)?.name ?? EMPTY;
    const page = search.page ?? 1;
    const sorting = { sort: search.sort ?? ("name" as PartySort), ascending: !search.desc, first: "asc" as const, onSort: (sort: PartySort, asc: boolean) => setSearch({ sort: sort === "name" ? undefined : sort, desc: asc ? undefined : true }) };

    return (
        <>
            <Breadcrumbs items={[{ label: "Данные" }, { label: "Лица" }]} />
            <PageTitle title="Лица">
                <ExportButton onExport={() => exportParties(search)} />
                {(has(Roles.DealManager) || isPartner) && (
                    <Button asChild>
                        <Link to="/parties/new">Новое лицо</Link>
                    </Button>
                )}
            </PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <ErrorBanner error={parties.error} />
                <Table>
                    <TableHeader>
                        <TableRow>
                            <SortHead label="Наименование" field="name" {...sorting} />
                            <SortHead label="Тип" field="kind" {...sorting} className="w-40" />
                            <SortHead label="УНП" field="unp" {...sorting} className="w-36" />
                            <TableHead className="w-64">Роли</TableHead>
                            <TableHead className="w-56">Подразделение</TableHead>
                        </TableRow>
                        <TableRow className="bg-background">
                            <TableHead className="py-1.5">
                                <Input aria-label="Фильтр: наименование или УНП" className="h-8 text-[13px]" placeholder="Наименование или УНП" value={name} onChange={(e) => setName(e.target.value)} />
                            </TableHead>
                            <TableHead className="py-1.5">
                                <NativeSelect aria-label="Фильтр: тип" dense value={search.kind ?? ""} onChange={(e) => setSearch({ kind: e.target.value || undefined })}>
                                    <option value="">Все</option>
                                    {Object.entries(kindLabels).map(([k, label]) => (
                                        <option key={k} value={k}>
                                            {label}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" />
                            <TableHead className="py-1.5">
                                <NativeSelect aria-label="Фильтр: роль" dense value={search.role ?? ""} onChange={(e) => setSearch({ role: e.target.value || undefined })}>
                                    <option value="">Все</option>
                                    <option value="Client">Клиент</option>
                                    <option value="Partner">Партнёр</option>
                                    <option value="Employee">Работник</option>
                                </NativeSelect>
                            </TableHead>
                            <TableHead className="py-1.5" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {parties.isLoading
                            ? [0, 1, 2].map((i) => (
                                  <TableRow key={i}>
                                      <TableCell colSpan={5}>
                                          <Skeleton className="h-5" />
                                      </TableCell>
                                  </TableRow>
                              ))
                            : parties.data?.items.map((p) => (
                                  <TableRow
                                      key={p.id}
                                      className="cursor-pointer hover:bg-zinc-50"
                                      onClick={() => void navigate({ to: "/parties/$partyId", params: { partyId: String(p.id) } })}
                                  >
                                      <TableCell className="font-medium">
                                          <Link to="/parties/$partyId" params={{ partyId: String(p.id) }} className="hover:underline" onClick={(e) => e.stopPropagation()}>
                                              {p.displayName}
                                          </Link>
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{kindLabels[p.kind]}</TableCell>
                                      <TableCell className="tabular font-mono text-xs">{p.unp ?? EMPTY}</TableCell>
                                      <TableCell>
                                          <div className="flex flex-wrap gap-1">
                                              {p.roles.map((r) => (
                                                  <Badge key={`${r.kind}-${r.partnerKind}`} variant="secondary">
                                                      {roleLabel(r)}
                                                  </Badge>
                                              ))}
                                          </div>
                                      </TableCell>
                                      <TableCell className="text-zinc-700">{unitName(p.ownerUnitId)}</TableCell>
                                  </TableRow>
                              ))}
                    </TableBody>
                </Table>
                {parties.data && parties.data.total === 0 && (
                    <EmptyState title={filtered ? "Ничего не нашлось" : "Лиц пока нет"}>
                        {filtered ? (
                            <Button
                                variant="outline"
                                size="sm"
                                onClick={() => {
                                    setName("");
                                    setSearch({ q: undefined, kind: undefined, role: undefined });
                                }}
                            >
                                Сбросить фильтры
                            </Button>
                        ) : (
                            <span>{isPartner ? "Партнёр видит только лица, связанные с его заявлениями." : "Лица видны в пределах вашего подразделения и дочерних."}</span>
                        )}
                    </EmptyState>
                )}
                <Pagination total={parties.data?.total ?? 0} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}
