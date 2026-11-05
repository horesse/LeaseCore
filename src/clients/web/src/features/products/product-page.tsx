import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { CheckCircle2, CircleAlert, Copy, MoreHorizontal, Trash2 } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { useProductVersions } from "@/api/generated/products/products";
import type { ProductVersionDto as ProductVersion } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Input } from "@/components/ui/input";
import { Breadcrumbs } from "@/components/common/page";
import { formatDate, today } from "@/lib/format";
import { Features, Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { draftOf, useProductMutations, useProductVersion, useProducts, useVersionDiff, type Draft } from "./api";
import { ProductInformingTab } from "@/features/informing/product-informing-tab";
import { ProductPaymentTab } from "@/features/payments/product-payment-tab";
import { AssetsTab } from "./assets-tab";
import { FormTab } from "./form-tab";
import { PassportTab } from "./passport-tab";
import { PricingTab } from "./pricing-tab";
import { RulesTab } from "./rules-tab";
import { pathLabel, VersionsTab } from "./versions-tab";

export type ProductTab = "passport" | "assets" | "pricing" | "rules" | "form" | "versions" | "informing" | "payment";

interface ProductSearch {
    tab?: ProductTab;
    v?: number;
}

export interface EditorProps {
    version: ProductVersion;
    /** The published version before this one: changed values are compared with it. */
    previous?: ProductVersion;
    value: Draft;
    onChange: (value: Draft) => void;
    readOnly: boolean;
    /** FRM-4 problems of the saved draft, keyed by field path. */
    problems: Record<string, string[]>;
}

/**
 * PRD-1 … PRD-4: a product version on its own page (вне ТЗ: redesign «Продукт · новый дизайн»). The passport says
 * what the version is in words; the tabs edit what the product finances, its price and terms, rules and form.
 */
export function ProductPage({ productId }: { productId: number }) {
    const search = useSearch({ from: "/catalog/products/$productId" }) as ProductSearch;
    const navigate = useNavigate();
    const { has, hasFeature } = useSession();
    const canEdit = has(Permissions.ProductWrite);
    const products = useProducts();
    const versions = useProductVersions(productId);
    const product = products.data?.find((p) => p.id === productId);

    const list = versions.data ?? [];
    const draft = list.find((v) => v.status === "Draft");
    const active = list.find((v) => v.id === product?.activeVersionId);
    const latest = [...list].sort((a, b) => b.number - a.number)[0];
    const number = search.v ?? draft?.number ?? active?.number ?? latest?.number;
    const version = useProductVersion(productId, number);
    const previous = list
        .filter((v) => v.status !== "Draft" && number !== undefined && v.number < number)
        .sort((a, b) => b.number - a.number)[0];

    const { newDraft, save, publish, deleteDraft } = useProductMutations();
    const [value, setValue] = React.useState<Draft | null>(null);
    const [publishing, setPublishing] = React.useState(false);
    const [copying, setCopying] = React.useState(false);
    const [deleting, setDeleting] = React.useState(false);

    React.useEffect(() => {
        if (version.data) setValue(draftOf(version.data));
    }, [version.data]);

    const isDraft = version.data?.status === "Draft";
    const readOnly = !canEdit || !isDraft;
    const dirty = !!version.data && !!value && JSON.stringify(value) !== JSON.stringify(draftOf(version.data));
    const problems = version.data?.problems ?? {};
    const problemCount = Object.values(problems).flat().length;
    const tab = search.tab ?? "passport";
    const setSearch = (patch: Partial<ProductSearch>) => void navigate({ to: ".", search: ((s: ProductSearch) => ({ ...s, ...patch })) as never, replace: true });
    const openTab = (t: ProductTab) => setSearch({ tab: t === "passport" ? undefined : t });

    const saveDraft = async () => {
        if (!value) return;
        const saved = await save.mutateAsync({ id: productId, data: value });
        const count = Object.values(saved.problems).flat().length;
        if (count === 0) toast.success("Черновик сохранён");
        else toast.warning(`Черновик сохранён. До публикации исправьте ошибки: ${count}`);
    };

    const createDraft = () =>
        newDraft.mutate({ id: productId }, {
            onSuccess: (v) => {
                toast.success(v.number > 1 ? `Создан черновик версии ${v.number} из версии ${v.number - 1}` : `Создан черновик версии ${v.number}`);
                setSearch({ v: v.number });
            },
        });

    if (products.isLoading || versions.isLoading) {
        return <Skeleton className="m-6 h-10 w-80" />;
    }

    if (!product) {
        return (
            <div className="p-6">
                <ErrorBanner error={products.error ?? versions.error} />
                <EmptyState title="Продукт не найден" />
            </div>
        );
    }

    const allTabs: { id: ProductTab; label: string; count?: number }[] = [
        { id: "passport", label: "Паспорт" },
        { id: "assets", label: "Имущество", count: value?.terms.assetTypeIds.length },
        { id: "pricing", label: "Цена и условия" },
        { id: "rules", label: "Правила допустимости", count: value?.rules.length },
        { id: "form", label: "Форма заявления" },
        { id: "versions", label: "Версии", count: list.length },
        { id: "informing", label: "Информирование" },
        { id: "payment", label: "Оплата" },
    ];
    const tabs = allTabs.filter((t) => t.id !== "informing" || hasFeature(Features.Informing));

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Продукты", to: "/catalog/products" }, { label: product.name }]} />
            <div className="flex items-start justify-between gap-4 px-6 pt-5 pb-4">
                <div className="flex min-w-0 flex-col gap-2.5">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">{product.name}</h1>
                        <Badge variant="code">{product.code}</Badge>
                    </div>
                    {list.length > 0 && (
                        <div role="radiogroup" aria-label="Версия продукта" className="flex w-fit flex-wrap gap-1 rounded-lg bg-zinc-100 p-1">
                            {[...list]
                                .sort((a, b) => a.number - b.number)
                                .map((v) => (
                                    <button
                                        key={v.id}
                                        type="button"
                                        role="radio"
                                        aria-checked={v.number === number}
                                        aria-label={versionLabel(v)}
                                        onClick={() => setSearch({ v: v.number })}
                                        className={cn(
                                            "flex h-7 items-center gap-1.5 rounded-md px-2.5 text-[13px]",
                                            v.number === number ? "bg-background shadow-sm" : "text-zinc-600 hover:text-foreground",
                                        )}
                                    >
                                        <span className={cn("size-1.5 rounded-full", statusDot(v, product.activeVersionId))} aria-hidden />
                                        <span className="font-medium">Версия {v.number}</span>
                                        <span className="text-muted-foreground">{versionNote(v, product.activeVersionId)}</span>
                                    </button>
                                ))}
                        </div>
                    )}
                </div>
                {canEdit && (
                    <div className="flex shrink-0 gap-2">
                        {isDraft ? (
                            <Button onClick={() => setPublishing(true)}>Опубликовать версию {number}</Button>
                        ) : (
                            !draft && (
                                <Button variant="outline" pending={newDraft.isPending} onClick={createDraft}>
                                    Новая версия
                                </Button>
                            )
                        )}
                        <DropdownMenu>
                            <DropdownMenuTrigger asChild>
                                <Button variant="outline" size="icon" className="size-9" aria-label="Ещё действия с продуктом">
                                    <MoreHorizontal />
                                </Button>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align="end">
                                <DropdownMenuItem onSelect={() => setCopying(true)}>
                                    <Copy />
                                    Копировать в новый продукт
                                </DropdownMenuItem>
                                {draft && (
                                    <>
                                        <DropdownMenuSeparator />
                                        <DropdownMenuItem className="text-destructive" onSelect={() => setDeleting(true)}>
                                            <Trash2 className="text-destructive!" />
                                            Удалить черновик версии {draft.number}
                                        </DropdownMenuItem>
                                    </>
                                )}
                            </DropdownMenuContent>
                        </DropdownMenu>
                    </div>
                )}
            </div>

            <div role="tablist" className="flex gap-1 border-b px-6" aria-label="Разделы версии">
                {tabs.map((t) => (
                    <button
                        key={t.id}
                        type="button"
                        role="tab"
                        aria-selected={tab === t.id}
                        onClick={() => openTab(t.id)}
                        className={cn(
                            "-mb-px flex items-center gap-1.5 border-b-2 border-transparent px-2.5 pb-2.5 text-sm text-muted-foreground hover:text-foreground",
                            tab === t.id && "border-foreground font-medium text-foreground",
                        )}
                    >
                        {t.label}
                        {!!t.count && <span className="rounded-full bg-zinc-100 px-1.5 text-xs text-zinc-600">{t.count}</span>}
                    </button>
                ))}
            </div>

            <div className="flex grow flex-col gap-4 px-6 py-5">
                <ErrorBanner error={newDraft.error ?? save.error} />
                {tab === "informing" ? (
                    <ProductInformingTab productId={productId} />
                ) : tab === "payment" ? (
                    <ProductPaymentTab productId={productId} canEdit={canEdit} />
                ) : list.length === 0 ? (
                    <EmptyState title="У продукта нет версий">{canEdit && <span>Создайте новую версию: она откроется черновиком.</span>}</EmptyState>
                ) : version.isLoading || !value || !version.data ? (
                    <Skeleton className="h-60" />
                ) : tab === "versions" ? (
                    <VersionsTab
                        productId={productId}
                        versions={list}
                        activeVersionId={product.activeVersionId}
                        canEdit={canEdit}
                        onOpen={(n) => setSearch({ v: n, tab: undefined })}
                        onDeleteDraft={() => setDeleting(true)}
                        onNewDraft={createDraft}
                    />
                ) : (
                    <>
                        {isDraft && problemCount > 0 && !dirty && <ProblemsBanner problems={problems} />}
                        {!isDraft && (
                            <p className="text-[13px] text-muted-foreground">
                                Версия {version.data.number} опубликована и не меняется.{canEdit && !draft && " Для правок создайте новую версию."}
                                {draft && ` Правки идут в черновике версии ${draft.number}.`}
                            </p>
                        )}
                        {(() => {
                            const props: EditorProps = { version: version.data, previous, value, onChange: setValue, readOnly, problems };
                            switch (tab) {
                                case "assets":
                                    return <AssetsTab {...props} />;
                                case "pricing":
                                    return <PricingTab {...props} />;
                                case "rules":
                                    return <RulesTab {...props} />;
                                case "form":
                                    return <FormTab {...props} />;
                                default:
                                    return <PassportTab {...props} productCode={product.code} activeVersionId={product.activeVersionId} dirty={dirty} onOpen={openTab} />;
                            }
                        })()}
                    </>
                )}
            </div>

            {!readOnly && dirty && (
                <div className="sticky bottom-0 z-10 flex items-center gap-2 border-t bg-background px-6 py-3.5">
                    <span className="size-2 rounded-full bg-amber-500" aria-hidden />
                    <span className="text-[13px] text-muted-foreground">
                        Есть несохранённые изменения{previous ? ` · сравнение с версией ${previous.number}` : ""}
                    </span>
                    <Button
                        variant="outline"
                        className="ml-auto"
                        onClick={() => version.data && setValue(draftOf(version.data))}
                    >
                        Отменить
                    </Button>
                    <Button pending={save.isPending} onClick={() => void saveDraft().catch(() => undefined)}>
                        Сохранить черновик
                    </Button>
                </div>
            )}

            <CopyDialog productId={productId} productName={product.name} number={number} open={copying} onOpenChange={setCopying} />

            {draft && (
                <DeleteDraftDialog
                    open={deleting}
                    onOpenChange={setDeleting}
                    productId={productId}
                    draft={draft}
                    fallback={active ?? [...list].filter((v) => v.status !== "Draft").sort((a, b) => b.number - a.number)[0]}
                    pending={deleteDraft.isPending}
                    onDelete={async () => {
                        await deleteDraft.mutateAsync({ id: productId });
                        const rest = list.filter((v) => v.id !== draft.id);
                        const next = active ?? [...rest].sort((a, b) => b.number - a.number)[0];
                        toast.success(next ? `Черновик версии ${draft.number} удалён. Открыта версия ${next.number}` : `Черновик версии ${draft.number} удалён`);
                        setDeleting(false);
                        setSearch({ v: next?.number, tab: search.tab === "versions" ? "versions" : undefined });
                    }}
                />
            )}

            {isDraft && version.data && value && (
                <PublishDialog
                    open={publishing}
                    onOpenChange={setPublishing}
                    version={version.data}
                    previous={previous}
                    dirty={dirty}
                    onPublish={async (validFrom) => {
                        if (dirty) {
                            const saved = await save.mutateAsync({ id: productId, data: value });
                            if (Object.keys(saved.problems).length > 0) {
                                throw new ApiError(422, { detail: "Версию нельзя опубликовать: исправьте ошибки.", errors: saved.problems });
                            }
                        }
                        const published = await publish.mutateAsync({ id: productId, data: { validFrom, validTo: null } });
                        toast.success(`Версия ${published.number} опубликована с ${formatDate(published.validFrom)}`);
                        setSearch({ v: published.number });
                    }}
                />
            )}
        </div>
    );
}

/** Colour of a version's status dot: draft amber, in force green, the rest grey. */
function statusDot(v: ProductVersion, activeVersionId: number | null): string {
    if (v.status === "Draft") return "bg-amber-500";
    if (v.id === activeVersionId) return "bg-green-600";
    if (v.status === "Published" && !v.validTo) return "bg-sky-600";
    return "bg-zinc-400";
}

/** What a version is today, in two or three words. */
export function versionNote(v: ProductVersion, activeVersionId: number | null): string {
    if (v.status === "Draft") return "черновик";
    if (v.status === "Archived") return "в архиве";
    if (v.id === activeVersionId) return `действует с ${formatDate(v.validFrom)}`;
    if (v.validFrom && v.validFrom > today()) return `с ${formatDate(v.validFrom)}`;
    return v.validTo ? `закрыта ${formatDate(previousDay(v.validTo))}` : `с ${formatDate(v.validFrom)}`;
}

/** Deleting a draft asks once, says what is lost and what stays (вне ТЗ). */
function DeleteDraftDialog({
    open,
    onOpenChange,
    productId,
    draft,
    fallback,
    pending,
    onDelete,
}: {
    open: boolean;
    onOpenChange: (open: boolean) => void;
    productId: number;
    draft: ProductVersion;
    fallback?: ProductVersion;
    pending: boolean;
    onDelete: () => Promise<void>;
}) {
    const diff = useVersionDiff(productId, fallback?.number, open ? draft.number : undefined);
    const [error, setError] = React.useState<unknown>(null);
    React.useEffect(() => {
        if (open) setError(null);
    }, [open]);
    const changes = diff.data?.length;
    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent role="alertdialog">
                <DialogHeader>
                    <DialogTitle>Удалить черновик версии {draft.number}?</DialogTitle>
                    <DialogDescription>
                        {fallback
                            ? changes === undefined
                                ? `Пропадут правки черновика относительно версии ${fallback.number}.`
                                : changes === 0
                                  ? `Черновик не отличается от версии ${fallback.number}.`
                                  : `Пропадут изменения черновика относительно версии ${fallback.number}: ${changes}.`
                            : "Пропадут параметры, форма и правила черновика."}{" "}
                        Опубликованные версии, заявления и договоры не затрагиваются.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={error} />
                <p className="text-[13px] text-muted-foreground">Отменить удаление нельзя. Понадобится черновик — создайте новую версию из действующей.</p>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button variant="destructive" pending={pending} onClick={() => void onDelete().catch(setError)}>
                        Удалить черновик
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

export function versionLabel(v: ProductVersion): string {
    if (v.status === "Draft") return `Версия ${v.number} · черновик`;
    if (v.status === "Archived") return `Версия ${v.number} · в архиве`;
    return `Версия ${v.number} · с ${formatDate(v.validFrom)}${v.validTo ? ` по ${formatDate(previousDay(v.validTo))}` : ""}`;
}

/** Periods are half-open [from, to): the last day in force is the day before «to». */
export function previousDay(iso: string): string {
    const date = new Date(`${iso}T00:00:00Z`);
    date.setUTCDate(date.getUTCDate() - 1);
    return date.toISOString().slice(0, 10);
}

function ProblemsBanner({ problems }: { problems: Record<string, string[]> }) {
    const entries = Object.entries(problems);
    return (
        <div role="alert" className="flex flex-col gap-1.5 rounded-lg border border-orange-200 bg-orange-50 px-3.5 py-2.5 text-[13px] text-orange-900">
            <div className="flex items-center gap-2 font-medium">
                <CircleAlert className="size-4" aria-hidden />
                Версию нельзя опубликовать, пока есть ошибки
            </div>
            <ul className="list-disc pl-6">
                {entries.map(([path, messages]) => (
                    <li key={path}>
                        <span className="font-medium">{pathLabel(path)}:</span> {messages.join(" ")}
                    </li>
                ))}
            </ul>
        </div>
    );
}

/** PRD-6: a new product as a draft copy of the version on screen. */
function CopyDialog({
    productId,
    productName,
    number,
    open,
    onOpenChange,
}: {
    productId: number;
    productName: string;
    number: number | undefined;
    open: boolean;
    onOpenChange: (open: boolean) => void;
}) {
    const navigate = useNavigate();
    const { copy } = useProductMutations();
    const [form, setForm] = React.useState({ code: "", name: "" });
    const errors = copy.error instanceof ApiError ? copy.error.fieldErrors : {};
    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: `${productName} (копия)` });
            copy.reset();
        }
    }, [open]);
    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <form
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        copy.mutate(
                            { id: productId, data: { ...form, fromVersion: number ?? null } },
                            {
                                onSuccess: (p) => {
                                    toast.success(`Продукт «${p.name}» создан из версии ${number}: версия 1 в черновике`);
                                    onOpenChange(false);
                                    void navigate({ to: "/catalog/products/$productId", params: { productId: String(p.id) } });
                                },
                            },
                        );
                    }}
                >
                    <DialogHeader>
                        <DialogTitle>Копировать продукт</DialogTitle>
                        <DialogDescription>Новый продукт получит параметры, форму и правила версии {number} как черновик версии 1.</DialogDescription>
                    </DialogHeader>
                    <ErrorBanner error={copy.error instanceof ApiError && [400, 422].includes(copy.error.status) ? null : copy.error} />
                    <Field label="Наименование" htmlFor="copy-name" error={errors.name}>
                        <Input id="copy-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                    </Field>
                    <Field label="Код" htmlFor="copy-code" error={errors.code}>
                        <Input id="copy-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} autoFocus />
                    </Field>
                    <DialogFooter>
                        <Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={copy.isPending}>
                            Копировать
                        </Button>
                    </DialogFooter>
                </form>
            </DialogContent>
        </Dialog>
    );
}

function PublishDialog({
    open,
    onOpenChange,
    version,
    previous,
    dirty,
    onPublish,
}: {
    open: boolean;
    onOpenChange: (open: boolean) => void;
    version: ProductVersion;
    previous?: ProductVersion;
    dirty: boolean;
    onPublish: (validFrom: string) => Promise<void>;
}) {
    const [validFrom, setValidFrom] = React.useState<string | null>(today());
    const [pending, setPending] = React.useState(false);
    const [error, setError] = React.useState<unknown>(null);

    React.useEffect(() => {
        if (open) {
            setValidFrom(today());
            setError(null);
        }
    }, [open]);

    const formulas = version.formulas.length;
    const rules = version.rules.length;
    const problems = Object.keys(version.problems).length;
    const checks = [
        `Формулы проверены: ${formulas} из ${formulas}`,
        `Правила допустимости проверены: ${rules} из ${rules}`,
        "Виды имущества опубликованы",
        "Периоды версий не пересекаются: проверяется при публикации",
    ];

    const submit = async () => {
        if (!validFrom) return;
        setPending(true);
        setError(null);
        try {
            await onPublish(validFrom);
            onOpenChange(false);
        } catch (e) {
            setError(e);
        } finally {
            setPending(false);
        }
    };

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Опубликовать версию {version.number}?</DialogTitle>
                    <DialogDescription>После публикации версию нельзя изменить. Для правок создаётся версия {version.number + 1}.</DialogDescription>
                </DialogHeader>
                <ErrorBanner error={error} />
                <Field
                    label="Действует с"
                    htmlFor="publish-from"
                    error={validFrom ? null : "Введите дату в формате ДД.ММ.ГГГГ"}
                    hint={
                        previous && validFrom
                            ? `Версия ${previous.number} будет действовать по ${formatDate(previousDay(validFrom))}. Заявления, созданные на версии ${previous.number}, останутся на ней.`
                            : "С этой даты новые заявления создаются на этой версии."
                    }
                >
                    <DateInput id="publish-from" value={validFrom} onValueChange={setValidFrom} />
                </Field>
                <div className="flex flex-col gap-2 rounded-lg border px-4 py-3">
                    <span className="text-[13px] font-medium">Проверки</span>
                    {dirty && <span className="text-[13px] text-muted-foreground">Несохранённые изменения будут сохранены и проверены перед публикацией.</span>}
                    {problems > 0 && !dirty ? (
                        <div className="flex items-center gap-2 text-[13px] text-orange-800">
                            <CircleAlert className="size-4" aria-hidden />
                            Есть ошибки: {problems}. Исправьте их в черновике.
                        </div>
                    ) : (
                        checks.map((c) => (
                            <div key={c} className="flex items-center gap-2 text-[13px]">
                                <CheckCircle2 className="size-4 text-green-700" aria-hidden />
                                {c}
                            </div>
                        ))
                    )}
                </div>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button pending={pending} disabled={!validFrom || (problems > 0 && !dirty)} onClick={() => void submit()}>
                        Опубликовать
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
