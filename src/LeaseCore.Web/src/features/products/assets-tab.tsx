import * as React from "react";
import { useQueries } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { ExternalLink, X } from "lucide-react";
import { get } from "@/api/client";
import type { AssetType, SchemaItem, SchemaVersion } from "@/api/types";
import { Badge } from "@/components/ui/badge";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { cn } from "@/lib/utils";
import { flattenTree, typeLabels, useAssetTypes } from "@/features/catalog/api";
import { useVariables, type SaveDraft } from "./api";
import { usedVariables } from "./formula";
import { VariableChip } from "./formula-view";
import type { EditorProps } from "./product-page";

/** The latest published schema of each asset type: what an application item of that type is filled with. */
export function useAssetSchemas(typeIds: number[]) {
    const results = useQueries({
        queries: typeIds.map((id) => ({
            queryKey: ["asset-types", id, "versions"],
            queryFn: () => get<SchemaVersion[]>(`/api/asset-types/${id}/versions`),
        })),
    });
    const schemas = new Map<number, SchemaVersion | null>();
    typeIds.forEach((id, i) => {
        const published = (results[i].data ?? []).filter((v) => v.status === "Published").sort((a, b) => b.number - a.number)[0];
        if (results[i].data) schemas.set(id, published ?? null);
    });
    return { schemas, isLoading: results.some((r) => r.isLoading) };
}

/** Where the version's formulas use each variable: «Ставка», «Правило «Пробег»». */
export function formulaUsage(value: SaveDraft): Map<string, string[]> {
    const usage = new Map<string, string[]>();
    const add = (where: string, ...expressions: (string | null | undefined)[]) => {
        for (const name of new Set(expressions.flatMap((e) => usedVariables(e)))) usage.set(name, [...(usage.get(name) ?? []), where]);
    };
    const terms = value.terms;
    if (terms.rate.kind === "Formula") add("Ставка", terms.rate.expression);
    if (terms.advance.kind === "Formula") add("Мин. аванс", terms.advance.expression);
    if (terms.commission.kind === "Formula") add("Комиссия", terms.commission.expression);
    for (const rule of value.rules) add(`Правило «${rule.name || rule.code}»`, rule.condition, rule.constraint);
    return usage;
}

/** How a characteristic is filled in an application, in words. */
function formLabel(item: SchemaItem): string {
    if (item.formula) return "считается";
    if (item.requiredWhen) return "обязательна по условию";
    if (item.visibleWhen) return "по условию";
    if (item.dependsOn) return item.required ? "обязательна, после родителя" : "после родителя";
    return item.required ? "обязательна" : "необязательна";
}

type Filter = "all" | "used" | "inherited";

/**
 * PRD-1 «что финансируем» (вне ТЗ: redesign): the asset types of the product and, for each, the characteristics a
 * manager fills in, their names in formulas and where this version uses them. The composition itself is edited in
 * the catalog; the product only picks types.
 */
export function AssetsTab({ version, value, onChange, readOnly, problems }: EditorProps) {
    const types = useAssetTypes();
    const ids = value.terms.assetTypeIds;
    const [selected, setSelected] = React.useState<number | undefined>(ids[0]);
    const current = ids.includes(selected ?? -1) ? selected : ids[0];
    const { schemas, isLoading } = useAssetSchemas(ids);
    const variables = useVariables(version.id);
    const [filter, setFilter] = React.useState<Filter>("all");

    const byId = new Map((types.data ?? []).map((t) => [t.id, t]));
    const path = (t: AssetType): string => {
        const parent = t.parentId !== null ? byId.get(t.parentId) : undefined;
        return parent ? `${path(parent)} › ${t.name}` : t.name;
    };
    const setIds = (next: number[]) => onChange({ ...value, terms: { ...value.terms, assetTypeIds: next } });
    const published = flattenTree(types.data ?? []);

    const schema = current !== undefined ? schemas.get(current) : undefined;
    const usage = formulaUsage(value);
    const catalog = new Map((variables.data?.variables ?? []).map((v) => [v.name, v]));
    const items = [...(schema?.items ?? [])].sort((a, b) => Number(b.inherited) - Number(a.inherited) || a.order - b.order);
    const shown = items.filter((i) => (filter === "used" ? usage.has(`item.chr.${i.code}`) : filter === "inherited" ? i.inherited : true));
    const type = current !== undefined ? byId.get(current) : undefined;
    const parent = type?.parentId !== null && type?.parentId !== undefined ? byId.get(type.parentId) : undefined;

    return (
        <div className="grid grid-cols-[280px_minmax(0,1fr)] gap-6">
            <aside className="flex flex-col gap-3">
                <div className="flex flex-col gap-1">
                    <h2 className="text-[15px] font-semibold">Что финансируем</h2>
                    <p className="text-xs text-muted-foreground">Виды имущества из каталога. В заявлении по продукту можно выбрать только их.</p>
                </div>
                {problems["terms.assetTypeIds"] && <p className="text-xs text-destructive">{problems["terms.assetTypeIds"].join(" ")}</p>}
                {ids.map((id) => {
                    const t = byId.get(id);
                    const count = schemas.get(id)?.items.length;
                    return (
                        <div
                            key={id}
                            className={cn("flex items-start gap-2 rounded-lg border px-3 py-2.5", id === current ? "border-zinc-400 bg-zinc-50" : "hover:bg-zinc-50")}
                        >
                            <button type="button" className="flex min-w-0 grow flex-col items-start gap-0.5 text-left" onClick={() => setSelected(id)} aria-pressed={id === current}>
                                <span className="text-sm font-medium">{t?.name ?? `Вид ${id}`}</span>
                                <span className="text-xs text-muted-foreground">
                                    {t ? path(t) : ""}
                                    {count !== undefined ? ` · ${count} хар.` : ""}
                                </span>
                            </button>
                            {!readOnly && (
                                <button
                                    type="button"
                                    aria-label={`Убрать ${t?.name ?? id}`}
                                    className="flex size-6 shrink-0 items-center justify-center rounded text-muted-foreground hover:bg-zinc-200"
                                    onClick={() => setIds(ids.filter((x) => x !== id))}
                                >
                                    <X className="size-3.5" />
                                </button>
                            )}
                        </div>
                    );
                })}
                {ids.length === 0 && <p className="text-[13px] text-muted-foreground">Виды не выбраны: продукт пока ничего не финансирует.</p>}
                {!readOnly && (
                    <div className="flex flex-col gap-1.5">
                        <NativeSelect
                            aria-label="Добавить вид имущества"
                            value=""
                            onChange={(e) => {
                                if (!e.target.value) return;
                                const id = Number(e.target.value);
                                setIds([...ids, id]);
                                setSelected(id);
                            }}
                        >
                            <option value="">Добавить вид…</option>
                            {published
                                .filter(({ type: t }) => !ids.includes(t.id))
                                .map(({ type: t, depth }) => (
                                    <option key={t.id} value={t.id} disabled={t.publishedVersion === null}>
                                        {"  ".repeat(depth)}
                                        {t.name}
                                        {t.publishedVersion === null ? " — нет схемы" : ""}
                                    </option>
                                ))}
                        </NativeSelect>
                        <p className="text-xs text-muted-foreground">Вид без опубликованной схемы характеристик выбрать нельзя. Дочерние виды добавляются отдельно.</p>
                    </div>
                )}
            </aside>

            <section className="flex min-w-0 flex-col gap-3" aria-label="Характеристики вида">
                {!type ? (
                    <EmptyState title="Выберите вид имущества">Здесь будут характеристики, которые менеджер заполняет по предмету, и их имена в формулах.</EmptyState>
                ) : (
                    <>
                        <div className="flex items-start justify-between gap-4">
                            <div className="flex flex-col gap-1">
                                <h2 className="text-[17px] font-semibold">{type.name}: что заполняет менеджер</h2>
                                <span className="text-[13px] text-muted-foreground">
                                    {schema ? `Схема вида, версия ${schema.number}. ` : ""}
                                    {parent ? `Наследует характеристики вида «${parent.name}». ` : ""}
                                    Состав меняется в каталоге, продукт его только использует.
                                </span>
                            </div>
                            <Link
                                to="/catalog/asset-types/$typeId"
                                params={{ typeId: String(type.id) }}
                                className="flex h-8 shrink-0 items-center gap-1.5 rounded-md border px-2.5 text-[13px] font-medium hover:bg-zinc-50"
                            >
                                Открыть вид в каталоге
                                <ExternalLink className="size-3.5" />
                            </Link>
                        </div>
                        <div role="radiogroup" aria-label="Какие характеристики показать" className="flex gap-1.5">
                            {(
                                [
                                    ["all", `Все · ${items.length}`],
                                    ["used", `Влияют на продукт · ${items.filter((i) => usage.has(`item.chr.${i.code}`)).length}`],
                                    ["inherited", `Унаследованы · ${items.filter((i) => i.inherited).length}`],
                                ] as const
                            ).map(([id, label]) => (
                                <button
                                    key={id}
                                    type="button"
                                    role="radio"
                                    aria-checked={filter === id}
                                    onClick={() => setFilter(id)}
                                    className={cn("h-8 rounded-md border px-2.5 text-[13px]", filter === id ? "border-foreground bg-zinc-100 font-medium" : "text-zinc-700 hover:bg-zinc-50")}
                                >
                                    {label}
                                </button>
                            ))}
                        </div>
                        {isLoading ? (
                            <Skeleton className="h-40" />
                        ) : !schema ? (
                            <EmptyState title="У вида нет опубликованной схемы">Опубликуйте схему характеристик в каталоге.</EmptyState>
                        ) : (
                            <Table data-testid="product-characteristics">
                                <TableHeader>
                                    <TableRow>
                                        <TableHead>Характеристика</TableHead>
                                        <TableHead className="w-32">Тип</TableHead>
                                        <TableHead className="w-44">В заявлении</TableHead>
                                        <TableHead className="w-48">В формулах</TableHead>
                                        <TableHead className="w-60">Использует этот продукт</TableHead>
                                    </TableRow>
                                </TableHeader>
                                <TableBody>
                                    {shown.map((item) => {
                                        const name = `item.chr.${item.code}`;
                                        const variable = catalog.get(name);
                                        const where = usage.get(name);
                                        return (
                                            <TableRow key={item.characteristicId}>
                                                <TableCell>
                                                    <div className="flex flex-col">
                                                        <span className="font-medium">{item.name}</span>
                                                        <span className="text-xs text-muted-foreground">{item.inherited ? `от вида «${parent?.name ?? "родитель"}»` : "своя"}</span>
                                                    </div>
                                                </TableCell>
                                                <TableCell className="text-zinc-700">{typeLabels[item.type]}</TableCell>
                                                <TableCell className="text-zinc-700">{formLabel(item)}</TableCell>
                                                <TableCell>
                                                    {item.type === "MultiDictionary" ? (
                                                        <span className="text-xs text-muted-foreground">недоступна</span>
                                                    ) : variable ? (
                                                        <VariableChip variable={variable} name={name} />
                                                    ) : (
                                                        <span className="font-mono text-xs text-muted-foreground" title="Появится после сохранения черновика">
                                                            [{name}]
                                                        </span>
                                                    )}
                                                </TableCell>
                                                <TableCell className="text-[13px] text-zinc-700">{where ? where.join(" · ") : <span className="text-zinc-400">—</span>}</TableCell>
                                            </TableRow>
                                        );
                                    })}
                                </TableBody>
                            </Table>
                        )}
                        {items.some((i) => i.type === "MultiDictionary") && (
                            <p className="text-xs text-muted-foreground">Характеристики с выбором нескольких значений в формулах недоступны.</p>
                        )}
                        {version.status === "Draft" && !readOnly && (
                            <p className="text-xs text-muted-foreground">
                                <Badge variant="outline" className="mr-1.5">
                                    совет
                                </Badge>
                                Добавили вид — сохраните черновик, чтобы его характеристики появились в формулах и песочнице.
                            </p>
                        )}
                    </>
                )}
            </section>
        </div>
    );
}
