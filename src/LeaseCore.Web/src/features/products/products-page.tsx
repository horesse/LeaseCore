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
import { EMPTY } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { useProductMutations, useProducts } from "./api";

interface ProductsSearch {
    q?: string;
    page?: number;
}

/** PRD-1: leasing products. A product is a document with a lifecycle, so it opens on its own page. */
export function ProductsPage() {
    const search = useSearch({ from: "/catalog/products" }) as ProductsSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const products = useProducts();
    const [creating, setCreating] = React.useState(false);
    const term = (search.q ?? "").trim().toLowerCase();
    const rows = (products.data ?? []).filter((p) => !term || p.name.toLowerCase().includes(term) || p.code.toLowerCase().includes(term));
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<ProductsSearch>) =>
        void navigate({ to: ".", search: ((s: ProductsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });

    return (
        <>
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Продукты" }]} />
            <PageTitle title="Продукты">{has(Roles.ProductOwner) && <Button onClick={() => setCreating(true)}>Новый продукт</Button>}</PageTitle>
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
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-48">Код</TableHead>
                                <TableHead>Наименование</TableHead>
                                <TableHead className="w-48">Действует сегодня</TableHead>
                                <TableHead className="w-40">Черновик</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {products.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={4}>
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
                                          <TableCell className="font-mono text-xs">
                                              <Link to="/catalog/products/$productId" params={{ productId: String(p.id) }} className="hover:underline">
                                                  {p.code}
                                              </Link>
                                          </TableCell>
                                          <TableCell>{p.name}</TableCell>
                                          <TableCell>{p.activeVersion ? `Версия ${p.activeVersion}` : <span className="text-zinc-400">{EMPTY}</span>}</TableCell>
                                          <TableCell>{p.hasDraft ? <Badge variant="draft">Есть черновик</Badge> : <span className="text-zinc-400">{EMPTY}</span>}</TableCell>
                                      </TableRow>
                                  ))}
                        </TableBody>
                    </Table>
                )}
                {!products.isLoading && rows.length === 0 && (
                    <EmptyState title={term ? "Ничего не нашлось" : "Продуктов пока нет"}>
                        {!term && has(Roles.ProductOwner) && <span>Создайте продукт: версия 1 откроется черновиком.</span>}
                    </EmptyState>
                )}
                <Pagination total={rows.length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <CreateProductSheet open={creating} onOpenChange={setCreating} />
        </>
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
        create.mutate(form, {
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
                        <SheetDescription>Параметры, форму заявления и правила вы зададите в версии 1 на странице продукта.</SheetDescription>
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
