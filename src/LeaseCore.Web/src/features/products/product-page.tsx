import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { CheckCircle2, CircleAlert } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { ProductVersion } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Input } from "@/components/ui/input";
import { Breadcrumbs } from "@/components/common/page";
import { formatDate, today } from "@/lib/format";
import { Roles, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useProductMutations, useProductVersion, useProductVersions, useProducts, type SaveDraft } from "./api";
import { ParamsTab } from "./params-tab";
import { FormTab } from "./form-tab";
import { RulesTab } from "./rules-tab";
import { VersionsTab } from "./versions-tab";

export type ProductTab = "params" | "form" | "rules" | "versions";

interface ProductSearch {
    tab?: ProductTab;
    v?: number;
}

export interface EditorProps {
    version: ProductVersion;
    /** The published version before this one: changed values are compared with it. */
    previous?: ProductVersion;
    value: SaveDraft;
    onChange: (value: SaveDraft) => void;
    readOnly: boolean;
    /** FRM-4 problems of the saved draft, keyed by field path. */
    problems: Record<string, string[]>;
}

/** PRD-1 … PRD-4: a product version on its own page (mockups «E2: параметры», «форма», «правила», «публикация»). */
export function ProductPage({ productId }: { productId: number }) {
    const search = useSearch({ from: "/catalog/products/$productId" }) as ProductSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Roles.ProductOwner);
    const products = useProducts();
    const versions = useProductVersions(productId);
    const product = products.data?.find((p) => p.id === productId);

    const list = versions.data ?? [];
    const draft = list.find((v) => v.status === "Draft");
    const latest = [...list].sort((a, b) => b.number - a.number)[0];
    const number = search.v ?? draft?.number ?? latest?.number;
    const version = useProductVersion(productId, number);
    const previous = list
        .filter((v) => v.status !== "Draft" && number !== undefined && v.number < number)
        .sort((a, b) => b.number - a.number)[0];

    const { newDraft, save, publish } = useProductMutations(productId);
    const [value, setValue] = React.useState<SaveDraft | null>(null);
    const [publishing, setPublishing] = React.useState(false);
    const [copying, setCopying] = React.useState(false);

    React.useEffect(() => {
        if (version.data) setValue({ terms: version.data.terms, form: version.data.form, rules: version.data.rules });
    }, [version.data]);

    const isDraft = version.data?.status === "Draft";
    const readOnly = !canEdit || !isDraft;
    const dirty = !!version.data && !!value && JSON.stringify(value) !== JSON.stringify({ terms: version.data.terms, form: version.data.form, rules: version.data.rules });
    const problems = version.data?.problems ?? {};
    const problemCount = Object.values(problems).flat().length;
    const tab = search.tab ?? "params";
    const setSearch = (patch: Partial<ProductSearch>) => void navigate({ to: ".", search: ((s: ProductSearch) => ({ ...s, ...patch })) as never, replace: true });

    const saveDraft = async () => {
        if (!value) return;
        const saved = await save.mutateAsync(value);
        const count = Object.values(saved.problems).flat().length;
        if (count === 0) toast.success("Черновик сохранён");
        else toast.warning(`Черновик сохранён. До публикации исправьте ошибки: ${count}`);
    };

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

    const tabs: { id: ProductTab; label: string; count?: number }[] = [
        { id: "params", label: "Параметры" },
        { id: "form", label: "Форма заявления" },
        { id: "rules", label: "Правила допустимости", count: value?.rules.length },
        { id: "versions", label: "Версии" },
    ];

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Продукты", to: "/catalog/products" }, { label: product.name }]} />
            <div className="flex items-start justify-between gap-4 px-6 pt-5 pb-4">
                <div className="flex flex-col gap-2">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">{product.name}</h1>
                        <Badge variant="code">{product.code}</Badge>
                    </div>
                    <div className="flex flex-wrap gap-1.5" aria-label="Версии продукта">
                        {[...list]
                            .sort((a, b) => a.number - b.number)
                            .map((v) => (
                                <button
                                    key={v.id}
                                    type="button"
                                    onClick={() => setSearch({ v: v.number })}
                                    aria-pressed={v.number === number}
                                    className={cn(
                                        "flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs",
                                        v.number === number ? "border-zinc-900 bg-zinc-100 font-medium" : "text-zinc-600 hover:bg-zinc-50",
                                    )}
                                >
                                    <span
                                        className={cn("size-1.5 rounded-full", v.status === "Draft" ? "bg-amber-500" : v.status === "Published" ? "bg-green-600" : "bg-zinc-400")}
                                        aria-hidden
                                    />
                                    {versionLabel(v)}
                                </button>
                            ))}
                    </div>
                </div>
                {canEdit && (
                    <div className="flex gap-2">
                        <Button variant="outline" onClick={() => setCopying(true)}>
                            Копировать
                        </Button>
                        {isDraft ? (
                            <Button onClick={() => setPublishing(true)}>Опубликовать версию {number}</Button>
                        ) : (
                            !draft && (
                                <Button
                                    variant="outline"
                                    pending={newDraft.isPending}
                                    onClick={() =>
                                        newDraft.mutate(undefined, {
                                            onSuccess: (v) => {
                                                toast.success(`Создан черновик версии ${v.number} из версии ${v.number - 1}`);
                                                setSearch({ v: v.number });
                                            },
                                        })
                                    }
                                >
                                    Новая версия
                                </Button>
                            )
                        )}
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
                        onClick={() => setSearch({ tab: t.id === "params" ? undefined : t.id })}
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
                {isDraft && problemCount > 0 && !dirty && <ProblemsBanner problems={problems} />}
                {!isDraft && version.data && (
                    <p className="text-[13px] text-muted-foreground">
                        Версия {version.data.number} опубликована и не меняется.{canEdit && !draft && " Для правок создайте новую версию."}
                        {draft && ` Правки идут в черновике версии ${draft.number}.`}
                    </p>
                )}
                {version.isLoading || !value || !version.data ? (
                    <Skeleton className="h-60" />
                ) : tab === "versions" ? (
                    <VersionsTab productId={productId} versions={list} onOpen={(n) => setSearch({ v: n, tab: undefined })} />
                ) : (
                    (() => {
                        const props: EditorProps = { version: version.data, previous, value, onChange: setValue, readOnly, problems };
                        return tab === "form" ? <FormTab {...props} /> : tab === "rules" ? <RulesTab {...props} /> : <ParamsTab {...props} />;
                    })()
                )}
            </div>

            {!readOnly && dirty && (
                <div className="sticky bottom-0 flex items-center gap-2 border-t bg-background px-6 py-3.5">
                    <span className="size-2 rounded-full bg-amber-500" aria-hidden />
                    <span className="text-[13px] text-muted-foreground">
                        Есть несохранённые изменения{previous ? ` · сравнение с версией ${previous.number}` : ""}
                    </span>
                    <Button
                        variant="outline"
                        className="ml-auto"
                        onClick={() => version.data && setValue({ terms: version.data.terms, form: version.data.form, rules: version.data.rules })}
                    >
                        Отменить
                    </Button>
                    <Button pending={save.isPending} onClick={() => void saveDraft().catch(() => undefined)}>
                        Сохранить черновик
                    </Button>
                </div>
            )}

            <CopyDialog productId={productId} productName={product.name} number={number} open={copying} onOpenChange={setCopying} />

            {isDraft && version.data && value && (
                <PublishDialog
                    open={publishing}
                    onOpenChange={setPublishing}
                    version={version.data}
                    previous={previous}
                    dirty={dirty}
                    onPublish={async (validFrom) => {
                        if (dirty) {
                            const saved = await save.mutateAsync(value);
                            if (Object.keys(saved.problems).length > 0) {
                                throw new ApiError(422, { detail: "Версию нельзя опубликовать: исправьте ошибки.", errors: saved.problems });
                            }
                        }
                        const published = await publish.mutateAsync({ validFrom, validTo: null });
                        toast.success(`Версия ${published.number} опубликована с ${formatDate(published.validFrom)}`);
                        setSearch({ v: published.number });
                    }}
                />
            )}
        </div>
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
                        <span className="font-mono text-xs text-orange-700">{path}</span> {messages.join(" ")}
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
    const { copy } = useProductMutations(productId);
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
                            { ...form, fromVersion: number ?? null },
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
