import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import type { Pricing } from "@/api/generated/model";
import { EMPTY, formatDate, formatNumber } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { useAssetTypeList } from "@/api/generated/catalog/catalog";
import { clientTypeLabels, completeTerms, useProductMutations, useProducts, type Terms as ProductTerms } from "./api";

interface ProductsSearch {
    q?: string;
    page?: number;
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
    const [creating, setCreating] = React.useState(false);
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
            <PageTitle title="Продукты">{has(Permissions.ProductWrite) && <Button onClick={() => setCreating(true)}>Новый продукт</Button>}</PageTitle>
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
                                : paginate(rows, page).map((p) => (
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
                <Pagination total={rows.length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <CreateProductSheet open={creating} onOpenChange={setCreating} />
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

function CreateProductSheet({ open, onOpenChange }: { open: boolean; onOpenChange: (open: boolean) => void }) {
    const navigate = useNavigate();
    const { create } = useProductMutations();
    const [form, setForm] = React.useState({ code: "", name: "" });
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: "" });
            create.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        create.mutate({ data: form }, {
            onSuccess: (p) => {
                toast.success(`Продукт «${p.name}» создан, версия 1 в черновике`);
                onOpenChange(false);
                void navigate({ to: "/catalog/products/$productId", params: { productId: String(p.id) } });
            },
        });
    };

    return (
        <Sheet open={open} onOpenChange={onOpenChange}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Новый продукт</SheetTitle>
                        <SheetDescription>Что финансируем, цену, правила и форму заявления вы зададите в версии 1 на странице продукта.</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={create.error instanceof ApiError && create.error.status === 400 ? null : create.error} />
                        <Field label="Наименование" htmlFor="product-name" error={errors.name}>
                            <Input id="product-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                        <Field label="Код" htmlFor="product-code" error={errors.code} hint="Латиница; в формулах [product.code]">
                            <Input id="product-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                        </Field>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={create.isPending}>
                            Создать
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}
