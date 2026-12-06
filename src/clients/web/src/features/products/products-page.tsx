import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { Badge } from "@/components/ui/badge";
import { LinkButton } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { REGISTER_PAGE_SIZE, Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import type { Pricing } from "@/api/generated/model";
import { EMPTY, formatDate, formatNumber } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useAssetTypeList } from "@/api/generated/catalog/catalog";
import { clientTypeLabels, completeTerms, useProducts, type Terms as ProductTerms } from "./api";

interface ProductsSearch {
    q?: string;
    page?: number;
    size?: number;
}

/**
 * PRD-1: leasing products. A product is a document with a lifecycle, so it opens on its own page; the register shows
 * what each one finances, for whom and on what terms (вне ТЗ: redesign).
 */
export function ProductsPage() {
    const search = useSearch({ from: "/catalog/products" }) as ProductsSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const products = useProducts();
    const types = useAssetTypeList();
    const typeNames = new Map((types.data ?? []).map((t) => [t.id, t.name]));
    const term = (search.q ?? "").trim().toLowerCase();
    const rows = (products.data ?? [])
        .map((p) => ({ ...p, terms: p.terms ? completeTerms(p.terms) : null }))
        .filter((p) => !term || p.name.toLowerCase().includes(term) || p.code.toLowerCase().includes(term));
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<ProductsSearch>) =>
        void navigate({ to: ".", search: ((s: ProductsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    return (
        <>
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Продукты" }]} />
            <PageTitle title="Продукты">{has(Permissions.ProductWrite) && <LinkButton to="/catalog/products/new" search={{ source: undefined, version: undefined }}>Новый продукт</LinkButton>}</PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <SearchInput
                    className="w-[300px]"
                    aria-label="Поиск продукта"
                    placeholder="Код или наименование"
                    value={search.q ?? ""}
                    onChange={(e) => setSearch({ q: e.target.value || undefined })}
                />
                {products.error ? (
                    <ErrorBanner error={products.error} />
                ) : (
                    <Table data-testid="products-table">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Продукт</TableHead>
                                <TableHead className="w-56">Что финансируем</TableHead>
                                <TableHead className="w-40">Кому</TableHead>
                                <TableHead className="w-56">Условия</TableHead>
                                <TableHead className="w-44">Действует</TableHead>
                                <TableHead className="w-32">Черновик</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {products.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={6}>
                                              <Skeleton className="h-5" />
                                          </TableCell>
                                      </TableRow>
                                  ))
                                : paginate(rows, page, search.size ?? REGISTER_PAGE_SIZE).map((p) => (
                                      <TableRow
                                          key={p.id}
                                          className="cursor-pointer hover:bg-zinc-50"
                                          onClick={() => void navigate({ to: "/catalog/products/$productId", params: { productId: String(p.id) } })}
                                      >
                                          <TableCell>
                                              <div className="flex flex-col">
                                                  <Link to="/catalog/products/$productId" params={{ productId: String(p.id) }} className="font-medium hover:underline">
                                                      {p.name}
                                                  </Link>
                                                  <span className="font-mono text-xs text-muted-foreground">{p.code}</span>
                                              </div>
                                          </TableCell>
                                          <TableCell className="text-[13px] text-zinc-700">
                                              {p.terms?.assetTypeIds.length ? p.terms.assetTypeIds.map((id) => typeNames.get(id) ?? `вид ${id}`).join(", ") : <Muted />}
                                          </TableCell>
                                          <TableCell className="text-[13px] text-zinc-700">
                                              {p.terms?.clientTypes.length ? (
                                                  <div className="flex flex-col">
                                                      <span>{p.terms.clientTypes.map((c) => clientTypeLabels[c]).join(", ")}</span>
                                                      <span className="text-xs text-muted-foreground">{p.terms.currencies.join(", ")}</span>
                                                  </div>
                                              ) : (
                                                  <Muted />
                                              )}
                                          </TableCell>
                                          <TableCell className="text-[13px] text-zinc-700">{p.terms ? <Terms terms={p.terms} /> : <Muted />}</TableCell>
                                          <TableCell className="text-[13px]">
                                              {p.activeVersion ? (
                                                  <div className="flex flex-col">
                                                      <span>Версия {p.activeVersion}</span>
                                                      {p.activeFrom && <span className="tabular text-xs text-muted-foreground">с {formatDate(p.activeFrom)}</span>}
                                                  </div>
                                              ) : (
                                                  <span className="text-muted-foreground">не опубликован</span>
                                              )}
                                          </TableCell>
                                          <TableCell>
                                              {p.hasDraft ? <Badge variant="draft">{p.draftVersion ? `Версия ${p.draftVersion}` : "Есть черновик"}</Badge> : <Muted />}
                                          </TableCell>
                                      </TableRow>
                                  ))}
                        </TableBody>
                    </Table>
                )}
                {!products.isLoading && rows.length === 0 && (
                    <EmptyState title={term ? "Ничего не нашлось" : "Продуктов пока нет"}>
                        {!term && has(Permissions.ProductWrite) && <span>Создайте продукт: версия 1 откроется черновиком.</span>}
                    </EmptyState>
                )}
                <Pagination total={rows.length} size={search.size ?? REGISTER_PAGE_SIZE} onSize={(size) => setSearch({ size: size === REGISTER_PAGE_SIZE ? undefined : size })} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
        </>
    );
}

function Muted() {
    return <span className="text-zinc-400">{EMPTY}</span>;
}

/** A price in a few words: «14 %», «REFI + 3 %», «по формуле». */
function price(p: Pricing): string {
    if (p.kind === "Formula") return "по формуле";
    if (p.kind === "IndexMargin") return `${p.indexCode ?? "индекс"} + ${formatNumber(p.value)} %`;
    return `${formatNumber(p.value)} %`;
}

function Terms({ terms }: { terms: ProductTerms }) {
    return (
        <div className="flex flex-col">
            <span>Ставка {price(terms.rate)}</span>
            <span className="text-xs text-muted-foreground">
                {terms.termMonths.min}–{terms.termMonths.max} мес. · аванс от {formatNumber(terms.advancePercent.min)} %
            </span>
        </div>
    );
}
