import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { ArrowDown, ArrowUp, Info, Plus, X } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { useAssetTypeList } from "@/api/generated/catalog/catalog";
import type {
    AssetOperationsConfiguration,
    AssetInspectionMode,
    AssetTypeDto as AssetType,
    CharacteristicDto as Characteristic,
    CharacteristicType,
    DraftItemRequest as DraftItem,
    PolicyField,
    PolicyFieldKind,
    SchemaItemDto as SchemaItem,
    SchemaVersionDto as SchemaVersion,
} from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { SectionPanel } from "@/components/common/page-header";
import { Breadcrumbs } from "@/components/common/page";
import { PropertyTabs } from "./property-tabs";
import { SearchInput } from "@/components/common/search-input";
import { formatMoment } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { flattenTree, typeLabels, useAssetTypeMutations, useCharacteristics, useSchemaVersions } from "./api";
import { CharacteristicEditor } from "./characteristics-page";

const defaultOperations: AssetOperationsConfiguration = {
    insurance: true, insuranceRequired: false, registration: false, technicalInspection: false,
    inspection: "General", identifierCharacteristic: null, policyFields: [], inspectionIntervalMonths: 12,
};

const policyFieldTypes: Record<PolicyFieldKind, string> = { Text: "Текст", Number: "Число", Date: "Дата", Boolean: "Да / нет" };

function AssetOperationsEditor({ value, onChange, editable, characteristics }: {
    value: AssetOperationsConfiguration;
    onChange: (value: AssetOperationsConfiguration) => void;
    editable: boolean;
    characteristics: { code: string; name: string }[];
}) {
    const patch = (change: Partial<AssetOperationsConfiguration>) => onChange({ ...value, ...change });
    const updateField = (index: number, change: Partial<PolicyField>) => patch({
        policyFields: value.policyFields.map((field, position) => position === index ? { ...field, ...change } : field),
    });
    return <SectionPanel title="Операции с предметом">
        <div className="grid gap-3 lg:grid-cols-2">
            <label className="flex items-center gap-2"><Switch aria-label="Регистрация" checked={value.registration} disabled={!editable}
                onCheckedChange={(registration) => patch({ registration, technicalInspection: registration && value.technicalInspection })} />Регистрация</label>
            <label className="flex items-center gap-2"><Switch checked={value.technicalInspection} disabled={!editable || !value.registration}
                onCheckedChange={(technicalInspection) => patch({ technicalInspection })} />Учёт срока техосмотра</label>
            <label className="flex items-center gap-2"><Switch checked={value.insurance} disabled={!editable}
                onCheckedChange={(insurance) => patch({ insurance, insuranceRequired: insurance && value.insuranceRequired })} />Страхование</label>
            <label className="flex items-center gap-2"><Switch checked={value.insuranceRequired} disabled={!editable || !value.insurance}
                onCheckedChange={(insuranceRequired) => patch({ insuranceRequired })} />Контроль действующего полиса</label>
            <Field label="Форма осмотра" htmlFor="asset-inspection-mode">
                <SelectField id="asset-inspection-mode" value={value.inspection} disabled={!editable}
                    onChange={(inspection) => patch({ inspection: inspection as AssetInspectionMode })}>
                    <option value="None">Без осмотров</option><option value="General">Общий осмотр</option><option value="Vehicle">Осмотр транспорта</option>
                </SelectField>
            </Field>
            <Field label="Идентификационная характеристика" htmlFor="asset-identifier"
                hint="Отображается в реестре объектов. Текстовые и целочисленные идентификаторы можно вставить списком в заявлении.">
                <SelectField id="asset-identifier" value={value.identifierCharacteristic ?? ""} disabled={!editable}
                    onChange={(identifierCharacteristic) => patch({ identifierCharacteristic: identifierCharacteristic || null })}>
                    <option value="">Не выбран</option>
                    {[...new Map(characteristics.map((field) => [field.code, field])).values()].map((field) =>
                        <option key={field.code} value={field.code}>{field.name}</option>)}
                </SelectField>
            </Field>
            {value.inspection !== "None" && <Field label="Период планового осмотра, мес." htmlFor="asset-inspection-interval"
                hint="Пустое поле отключает контроль срока.">
                <NumberInput id="asset-inspection-interval" value={value.inspectionIntervalMonths} disabled={!editable}
                    onValueChange={(inspectionIntervalMonths) => patch({ inspectionIntervalMonths })} />
            </Field>}
        </div>
        {value.insurance && <div className="flex flex-col gap-3 border-t pt-3">
            <h3 className="font-medium">Дополнительные поля полиса</h3>
            {value.policyFields.map((field, index) => <div key={index} className="grid grid-cols-[1fr_1.5fr_1fr_auto_auto] items-end gap-2">
                <Field label="Код" htmlFor={`policy-code-${index}`}><Input id={`policy-code-${index}`} maxLength={64} disabled={!editable}
                    value={field.code} onChange={(event) => updateField(index, { code: event.target.value })} /></Field>
                <Field label="Название" htmlFor={`policy-name-${index}`}><Input id={`policy-name-${index}`} maxLength={120} disabled={!editable}
                    value={field.name} onChange={(event) => updateField(index, { name: event.target.value })} /></Field>
                <Field label="Тип" htmlFor={`policy-type-${index}`}><SelectField id={`policy-type-${index}`} disabled={!editable}
                    value={field.kind} onChange={(kind) => updateField(index, { kind: kind as PolicyFieldKind })}>
                    {Object.entries(policyFieldTypes).map(([kind, label]) => <option key={kind} value={kind}>{label}</option>)}
                </SelectField></Field>
                <label className="flex items-center gap-2 pb-2"><Switch checked={field.required} disabled={!editable}
                    onCheckedChange={(required) => updateField(index, { required })} />Обязательное</label>
                {editable && <Button variant="ghost" size="icon" aria-label="Убрать поле" onClick={() =>
                    patch({ policyFields: value.policyFields.filter((_, position) => position !== index) })}><X /></Button>}
            </div>)}
            {editable && value.policyFields.length < 30 && <Button variant="outline" className="self-start" onClick={() =>
                patch({ policyFields: [...value.policyFields, { code: "", name: "", kind: "Text", required: false }] })}><Plus />Добавить поле полиса</Button>}
        </div>}
    </SectionPanel>;
}

interface AssetTypesSearch {
    q?: string;
    tab?: "schema" | "versions";
}

/** CHR-2 types with inheritance, CHR-3 schema versions (mockup «E1: вид имущества»). */
export function AssetTypesPage({ typeId }: { typeId?: number }) {
    const search = useSearch({ strict: false }) as AssetTypesSearch;
    const types = useAssetTypeList();
    const selected = types.data?.find((t) => t.id === typeId);

    return (
        <>
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Имущество", to: "/catalog/asset-types" }, ...(selected ? [{ label: selected.name }] : [])]} />
            <PropertyTabs />
            <div className="flex min-h-0 grow">
                <TypeTree types={types.data} loading={types.isLoading} selected={typeId} q={search.q} />
                <div className="flex min-w-0 grow flex-col gap-4 px-6 py-5">
                    {types.error ? (
                        <ErrorBanner error={types.error} />
                    ) : !typeId ? (
                        <EmptyState title="Выберите вид имущества слева">Характеристики вида задаются схемой; дочерние виды наследуют схему родителя.</EmptyState>
                    ) : types.isLoading ? (
                        <Skeleton className="h-8 w-60" />
                    ) : !selected ? (
                        <EmptyState title="Вид имущества не найден" />
                    ) : (
                        <TypeDetails key={selected.id} type={selected} types={types.data ?? []} tab={search.tab ?? "schema"} />
                    )}
                </div>
            </div>
        </>
    );
}

function TypeTree({ types, loading, selected, q }: { types?: AssetType[]; loading: boolean; selected?: number; q?: string }) {
    const navigate = useNavigate();
    const { has } = useSession();
    const [creating, setCreating] = React.useState(false);
    const term = (q ?? "").trim().toLowerCase();
    const nodes = flattenTree(types ?? []).filter(({ type }) => !term || type.name.toLowerCase().includes(term) || type.code.toLowerCase().includes(term));

    return (
        <aside className="flex w-[280px] shrink-0 flex-col gap-3 border-r bg-card p-4">
            <div className="flex items-center justify-between">
                <h2 className="text-[15px] font-semibold">Виды</h2>
                {has(Permissions.ProductWrite) && (
                    <Button variant="outline" size="sm" onClick={() => setCreating(true)}>
                        Создать
                    </Button>
                )}
            </div>
            <SearchInput
                aria-label="Поиск вида"
                placeholder="Найти вид"
                value={q ?? ""}
                onChange={(e) => void navigate({ to: ".", search: ((s: AssetTypesSearch) => ({ ...s, q: e.target.value || undefined })) as never, replace: true })}
            />
            {loading ? (
                <div className="flex flex-col gap-2">
                    {[0, 1, 2].map((i) => (
                        <Skeleton key={i} className="h-7" />
                    ))}
                </div>
            ) : nodes.length === 0 ? (
                <p className="px-2 text-[13px] text-muted-foreground">{term ? "Ничего не нашлось" : "Видов пока нет"}</p>
            ) : (
                <div role="tree" aria-label="Дерево видов" className="flex flex-col gap-0.5 overflow-auto">
                    {nodes.map(({ type, depth }) => (
                        <Link
                            key={type.id}
                            role="treeitem"
                            to="/catalog/asset-types/$typeId"
                            params={{ typeId: String(type.id) }}
                            search={{ q }}
                            style={{ paddingLeft: 8 + depth * 16 }}
                            className={cn(
                                "flex h-8 items-center gap-1.5 pr-2 text-[13px] text-zinc-700 hover:bg-zinc-100",
                                type.id === selected && "bg-zinc-100 font-medium text-foreground",
                            )}
                        >
                            <span className="truncate">{type.name}</span>
                            {type.publishedVersion === null && (
                                <Badge variant="draft" className="ml-auto py-0 text-[11px]">
                                    черновик
                                </Badge>
                            )}
                        </Link>
                    ))}
                </div>
            )}
            <CreateTypeSheet open={creating} onOpenChange={setCreating} types={types ?? []} />
        </aside>
    );
}

function CreateTypeSheet({ open, onOpenChange, types }: { open: boolean; onOpenChange: (open: boolean) => void; types: AssetType[] }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { create } = useAssetTypeMutations();
    const [form, setForm] = React.useState({ code: "", name: "", parentId: "" });
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: "", parentId: "" });
            create.reset();
        }
    }, [open]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        create.mutate(
            { data: { code: form.code, name: form.name, parentId: form.parentId ? Number(form.parentId) : null } },
            {
                onSuccess: (t) => {
                    toast.success(`Вид «${t.name}» создан, схема в черновике`);
                    onOpenChange(false);
                    void navigate({ to: "/catalog/asset-types/$typeId", params: { typeId: String(t.id) } });
                },
            },
        );
    };

    return (
        <EditDrawer
            open={open} onOpenChange={onOpenChange}
            title="Новый вид имущества"
            formSubmit={submit}
            footer={<><Button variant="outline" onClick={() => onOpenChange(false)}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={create.isPending}>
                            Создать
                        </Button></>}
        >
                        <ErrorBanner error={create.error instanceof ApiError && create.error.status === 400 ? null : create.error} />
                        <Field label="Наименование" htmlFor="type-name" error={errors.name}>
                            <Input id="type-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                        <Field label="Код" htmlFor="type-code" error={errors.code} hint="Латиница; в формулах виден как [item.assetType]">
                            <Input id="type-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                        </Field>
                        <Field label="Родительский вид" htmlFor="type-parent" hint="Дочерний вид наследует характеристики опубликованной схемы родителя">
                            <SelectField id="type-parent" value={form.parentId} onChange={(selection) => setForm({ ...form, parentId: selection })}>
                                <option value="">Корневой вид</option>
                                {flattenTree(types).map(({ type, depth }) => (
                                    <option key={type.id} value={type.id}>
                                        {"  ".repeat(depth)}
                                        {type.name}
                                    </option>
                                ))}
                            </SelectField>
                        </Field>
        </EditDrawer>
    );
}

interface Row extends DraftItem {
    name: string;
    code: string;
    type: CharacteristicType;
}

function toRows(items: SchemaItem[]): Row[] {
    return items
        .filter((i) => !i.inherited)
        .sort((a, b) => a.order - b.order)
        .map((i) => ({
            characteristicId: i.characteristicId,
            required: i.required,
            group: i.group,
            visibleWhen: i.visibleWhen ?? null,
            requiredWhen: i.requiredWhen ?? null,
            formula: i.formula ?? null,
            dependsOn: i.dependsOn ?? null,
            name: i.name,
            code: i.code,
            type: i.type,
        }));
}

/** CHR-6, CHR-8: a short summary of a field's conditions for the table. */
function describeConditions(i: { visibleWhen?: string | null; requiredWhen?: string | null; formula?: string | null; dependsOn?: string | null }): string {
    return [i.formula && "вычисляется", i.visibleWhen && "видимость", i.requiredWhen && "обязательность", i.dependsOn && `от ${i.dependsOn}`].filter(Boolean).join(", ");
}

/** CHR-6, CHR-8: conditions and formula of one characteristic of the schema. Formulas are checked when the schema is published. */
function ConditionsSheet({
    row,
    rows,
    editable,
    onClose,
    onSave,
}: {
    row: Row | null;
    rows: { code: string; name: string; type: CharacteristicType }[];
    editable: boolean;
    onClose: () => void;
    onSave: (row: Row) => void;
}) {
    const [form, setForm] = React.useState<Row | null>(row);
    React.useEffect(() => setForm(row), [row]);
    const set = (patch: Partial<Row>) => form && setForm({ ...form, ...patch });
    const masters = rows.filter((r) => r.type === "Dictionary" && r.code !== row?.code);
    return (
        <EditDrawer
            open={!!row} onOpenChange={(open) => !open && onClose()}
            title={<>Условия: {row?.name}</>}
            footer={<><Button variant="outline" onClick={onClose}>
                        {editable ? "Отмена" : "Закрыть"}
                    </Button>
                    {editable && form && <Button onClick={() => onSave(form)}>Применить</Button>}</>}
        >
                    <p className="text-[13px] text-muted-foreground">
                        Формулы как в продукте: переменные <span className="font-mono">[item.chr.код]</span> и <span className="font-mono">[app.date]</span>. Проверяются при
                        публикации схемы.
                    </p>
                    <fieldset disabled={!editable} className="flex flex-col gap-4">
                        <Field label="Показывать, если" htmlFor="cond-visible" hint="Пусто: всегда. Скрытое значение не сохраняется.">
                            <Input id="cond-visible" className="font-mono text-[13px]" value={form?.visibleWhen ?? ""} onChange={(e) => set({ visibleWhen: e.target.value })} />
                        </Field>
                        <Field label="Обязательна, если" htmlFor="cond-required" hint="Например [item.chr.used] = true">
                            <Input id="cond-required" className="font-mono text-[13px]" value={form?.requiredWhen ?? ""} onChange={(e) => set({ requiredWhen: e.target.value })} />
                        </Field>
                        <Field label="Вычисляется по формуле" htmlFor="cond-formula" hint="Например year([app.date]) - [item.chr.year]. Значение не вводится.">
                            <Input id="cond-formula" className="font-mono text-[13px]" value={form?.formula ?? ""} onChange={(e) => set({ formula: e.target.value })} />
                        </Field>
                        {row?.type === "Dictionary" && (
                            <Field label="Зависит от" htmlFor="cond-depends" hint="Значения — дочерние записи выбранного там значения (марка → модель)">
                                <SelectField id="cond-depends" value={form?.dependsOn ?? ""} onChange={(selection) => set({ dependsOn: selection || null })}>
                                    <option value="">Ни от чего</option>
                                    {masters.map((m) => (
                                        <option key={m.code} value={m.code}>
                                            {m.name} ({m.code})
                                        </option>
                                    ))}
                                </SelectField>
                            </Field>
                        )}
                    </fieldset>
        </EditDrawer>
    );
}

function describeType(c: Characteristic | undefined): string | undefined {
    if (!c) return undefined;
    const range = c.rules.min !== null && c.rules.min !== undefined && c.rules.max !== null && c.rules.max !== undefined ? `, ${c.rules.min}–${c.rules.max}` : "";
    const unit = c.unit ? ` ${c.unit}` : "";
    const dictionary = c.dictionaryCode ? `: ${c.dictionaryCode}` : "";
    return `${typeLabels[c.type]}${dictionary}${range}${range ? unit : ""}`;
}

function TypeDetails({ type, types, tab }: { type: AssetType; types: AssetType[]; tab: "schema" | "versions" }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Permissions.ProductWrite);
    const versions = useSchemaVersions(type.id);
    const parent = types.find((t) => t.id === type.parentId);
    const parentVersions = useSchemaVersions(parent?.id);
    const characteristics = useCharacteristics(true);
    const { newDraft, saveDraft, publish } = useAssetTypeMutations();

    const draft = versions.data?.find((v) => v.status === "Draft");
    const published = versions.data?.filter((v) => v.status === "Published").sort((a, b) => b.number - a.number)[0];
    const current = draft ?? published;
    const parentVersion = parentVersions.data?.filter((v) => v.status === "Published").sort((a, b) => b.number - a.number)[0];
    const inherited = parent ? (parentVersion?.items ?? []) : [];
    const children = types.filter((t) => t.parentId === type.id);

    const [rows, setRows] = React.useState<Row[]>([]);
    const [operations, setOperations] = React.useState<AssetOperationsConfiguration>();
    const [adding, setAdding] = React.useState(false);
    const [creatingCharacteristic, setCreatingCharacteristic] = React.useState(false);

    // Local edits start from the stored version and survive refetches of anything else.
    const original = React.useMemo(() => (current ? toRows(current.items) : []), [current]);
    React.useEffect(() => {
        setRows(original);
        setOperations(undefined);
    }, [original]);
    const shape = (list: Row[]) =>
        JSON.stringify(list.map(({ characteristicId, required, group, visibleWhen, requiredWhen, formula, dependsOn }) => ({ characteristicId, required, group, visibleWhen, requiredWhen, formula, dependsOn })));
    const effectiveOperations = operations ?? current?.operations ?? parentVersion?.operations ?? defaultOperations;
    const dirty = shape(rows) !== shape(original) || operations !== undefined;
    const editable = canEdit && !!draft;
    const [conditions, setConditions] = React.useState<Row | null>(null);

    const items = (): DraftItem[] =>
        rows.map((r) => ({
            characteristicId: r.characteristicId,
            required: r.required,
            group: r.group?.trim() || null,
            visibleWhen: r.visibleWhen?.trim() || null,
            requiredWhen: r.requiredWhen?.trim() || null,
            formula: r.formula?.trim() || null,
            dependsOn: r.dependsOn || null,
        }));
    const save = () => saveDraft.mutateAsync({ id: type.id, data: { items: items(), operations } });
    const doPublish = async () => {
        try {
            if (dirty) await save();
            const version = await publish.mutateAsync({ id: type.id });
            toast.success(`Схема v${version.number} опубликована: вид доступен в продуктах`);
        } catch {
            // Shown in the banner.
        }
    };

    const add = (c: Characteristic) => {
        setRows((previous) => [...previous, { characteristicId: c.id, required: false, group: null, name: c.name, code: c.code, type: c.type }]);
        setAdding(false);
    };
    const move = (index: number, delta: number) => {
        const next = [...rows];
        const [row] = next.splice(index, 1);
        next.splice(index + delta, 0, row);
        setRows(next);
    };
    const error = saveDraft.error ?? publish.error ?? newDraft.error;

    return (
        <>
            <div className="flex items-start justify-between gap-4">
                <div className="flex flex-col gap-1.5">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">{type.name}</h1>
                        <Badge variant="code">{type.code}</Badge>
                        {current && (
                            <Badge variant={draft ? "draft" : "success"} data-testid="schema-status">
                                Схема v{current.number} · {draft ? "черновик" : "опубликована"}
                            </Badge>
                        )}
                    </div>
                    <p className="text-[13px] text-muted-foreground">
                        {parent ? `Дочерний вид «${parent.name}»: наследует его характеристики` : "Корневой вид"}
                        {children.length > 0 && ` · дочерние виды ${children.map((c) => `«${c.name}»`).join(", ")} унаследуют эти характеристики`}
                    </p>
                </div>
                {canEdit && (
                    <div className="flex gap-2">
                        {draft ? (
                            <Button onClick={() => void doPublish()} pending={publish.isPending}>
                                Опубликовать схему
                            </Button>
                        ) : (
                            <Button
                                variant="outline"
                                pending={newDraft.isPending}
                                onClick={() => newDraft.mutate({ id: type.id }, { onSuccess: (v) => toast.success(`Создан черновик схемы v${v.number}`) })}
                            >
                                Изменить схему
                            </Button>
                        )}
                    </div>
                )}
            </div>

            <div role="tablist" className="flex gap-1 border-b" aria-label="Разделы вида">
                {(["schema", "versions"] as const).map((t) => (
                    <button
                        key={t}
                        type="button"
                        role="tab"
                        aria-selected={tab === t}
                        onClick={() => void navigate({ to: ".", search: ((s: AssetTypesSearch) => ({ ...s, tab: t === "schema" ? undefined : t })) as never, replace: true })}
                        className={cn(
                            "-mb-px border-b-2 border-transparent px-2.5 pb-2.5 text-sm text-muted-foreground hover:text-foreground",
                            tab === t && "border-foreground font-medium text-foreground",
                        )}
                    >
                        {t === "schema" ? "Схема характеристик" : "Версии схемы"}
                    </button>
                ))}
            </div>

            <ErrorBanner error={error} />

            {versions.isLoading ? (
                <Skeleton className="h-40" />
            ) : tab === "versions" ? (
                <VersionsTable versions={versions.data ?? []} />
            ) : (
                <>
                    <AssetOperationsEditor value={effectiveOperations} onChange={setOperations} editable={editable}
                        characteristics={[...inherited, ...rows]} />
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-20">
                                    <span className="sr-only">Порядок</span>
                                </TableHead>
                                <TableHead>Характеристика</TableHead>
                                <TableHead>Тип</TableHead>
                                <TableHead className="w-56">Группа</TableHead>
                                <TableHead className="w-28">Обязательна</TableHead>
                                <TableHead className="w-40">Условия</TableHead>
                                <TableHead className="w-12">
                                    <span className="sr-only">Убрать</span>
                                </TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {inherited.map((i) => (
                                <TableRow key={`inherited-${i.characteristicId}`} className="bg-zinc-50/60 text-zinc-600">
                                    <TableCell />
                                    <TableCell>
                                        <div className="flex flex-col">
                                            <span>{i.name}</span>
                                            <span className="font-mono text-[11px] text-muted-foreground">{i.code} · от «{parent?.name}»</span>
                                        </div>
                                    </TableCell>
                                    <TableCell>{typeLabels[i.type]}</TableCell>
                                    <TableCell>{i.group ?? "—"}</TableCell>
                                    <TableCell>{i.required ? "Да" : "Нет"}</TableCell>
                                    <TableCell className="text-xs">{describeConditions(i)}</TableCell>
                                    <TableCell />
                                </TableRow>
                            ))}
                            {rows.map((row, index) => (
                                <TableRow key={row.characteristicId} data-testid={`schema-row-${row.code}`}>
                                    <TableCell>
                                        {editable && (
                                            <div className="flex">
                                                <Button variant="ghost" size="icon" aria-label={`Выше: ${row.name}`} disabled={index === 0} onClick={() => move(index, -1)}>
                                                    <ArrowUp />
                                                </Button>
                                                <Button
                                                    variant="ghost"
                                                    size="icon"
                                                    aria-label={`Ниже: ${row.name}`}
                                                    disabled={index === rows.length - 1}
                                                    onClick={() => move(index, 1)}
                                                >
                                                    <ArrowDown />
                                                </Button>
                                            </div>
                                        )}
                                    </TableCell>
                                    <TableCell>
                                        <div className="flex flex-col">
                                            <span className="font-medium">{row.name}</span>
                                            <span className="font-mono text-[11px] text-muted-foreground">{row.code}</span>
                                        </div>
                                    </TableCell>
                                    <TableCell className="text-zinc-700">{describeType(characteristics.data?.find((c) => c.id === row.characteristicId)) ?? typeLabels[row.type]}</TableCell>
                                    <TableCell>
                                        {editable ? (
                                            <Input
                                                aria-label={`Группа: ${row.name}`}
                                                className="h-8 text-[13px]"
                                                placeholder="Основное"
                                                value={row.group ?? ""}
                                                onChange={(e) => setRows(rows.map((r) => (r === row ? { ...r, group: e.target.value } : r)))}
                                            />
                                        ) : (
                                            (row.group ?? "—")
                                        )}
                                    </TableCell>
                                    <TableCell>
                                        <Switch
                                            aria-label={`Обязательна: ${row.name}`}
                                            checked={row.required}
                                            disabled={!editable}
                                            onCheckedChange={(v) => setRows(rows.map((r) => (r === row ? { ...r, required: v } : r)))}
                                        />
                                    </TableCell>
                                    <TableCell>
                                        <Button
                                            variant="ghost"
                                            size="sm"
                                            className="h-7 px-2 text-xs"
                                            aria-label={`Условия: ${row.name}`}
                                            onClick={() => setConditions(row)}
                                            disabled={!editable && !describeConditions(row)}
                                        >
                                            {describeConditions(row) || (editable ? "Задать" : "—")}
                                        </Button>
                                    </TableCell>
                                    <TableCell>
                                        {editable && (
                                            <Button variant="ghost" size="icon" aria-label={`Убрать из схемы: ${row.name}`} onClick={() => {
                                                setRows(rows.filter((r) => r !== row));
                                                if (row.code === effectiveOperations.identifierCharacteristic)
                                                    setOperations({ ...effectiveOperations, identifierCharacteristic: null });
                                            }}>
                                                <X />
                                            </Button>
                                        )}
                                    </TableCell>
                                </TableRow>
                            ))}
                            {rows.length === 0 && inherited.length === 0 && (
                                <TableRow>
                                    <TableCell colSpan={7} className="h-16 text-center text-muted-foreground">
                                        В схеме пока нет характеристик
                                    </TableCell>
                                </TableRow>
                            )}
                        </TableBody>
                    </Table>

                    {editable &&
                        (adding ? (
                            <AddCharacteristic
                                characteristics={(characteristics.data ?? []).filter(
                                    (c) => !c.isArchived && !rows.some((r) => r.characteristicId === c.id) && !inherited.some((i) => i.characteristicId === c.id),
                                )}
                                onAdd={add}
                                onCreate={() => setCreatingCharacteristic(true)}
                                onClose={() => setAdding(false)}
                            />
                        ) : (
                            <div>
                                <Button variant="outline" size="sm" onClick={() => setAdding(true)}>
                                    <Plus />
                                    Добавить характеристику
                                </Button>
                            </div>
                        ))}

                    <div className="flex items-start gap-2 border bg-zinc-50 px-3.5 py-2.5 text-[13px] text-zinc-700">
                        <Info className="mt-0.5 size-4 shrink-0 text-muted-foreground" aria-hidden />
                        После публикации вид сразу доступен в продуктах. Уже заполненные предметы останутся на версии схемы, по которой их заполняли.
                    </div>

                    {editable && dirty && (
                        <div className="sticky bottom-0 -mx-6 mt-auto flex items-center gap-2 border-t bg-background px-6 py-3.5">
                            <span className="text-[13px] text-muted-foreground">Есть несохранённые изменения</span>
                            <Button variant="outline" className="ml-auto" onClick={() => setRows(original)}>
                                Отменить
                            </Button>
                            <Button pending={saveDraft.isPending} onClick={() => void save().then(() => toast.success("Черновик схемы сохранён"), () => undefined)}>
                                Сохранить черновик
                            </Button>
                        </div>
                    )}
                </>
            )}

            <ConditionsSheet
                row={conditions}
                rows={[...inherited.map((i) => ({ code: i.code, name: i.name, type: i.type })), ...rows]}
                editable={editable}
                onClose={() => setConditions(null)}
                onSave={(next) => {
                    setRows(rows.map((r) => (r.characteristicId === next.characteristicId ? next : r)));
                    setConditions(null);
                }}
            />

            <CharacteristicEditor
                characteristic={creatingCharacteristic ? "new" : null}
                onClose={() => setCreatingCharacteristic(false)}
                onCreated={(c) => {
                    add(c);
                    setCreatingCharacteristic(false);
                }}
            />
        </>
    );
}

function AddCharacteristic({
    characteristics,
    onAdd,
    onCreate,
    onClose,
}: {
    characteristics: Characteristic[];
    onAdd: (c: Characteristic) => void;
    onCreate: () => void;
    onClose: () => void;
}) {
    const [term, setTerm] = React.useState("");
    const matches = characteristics.filter((c) => !term || c.name.toLowerCase().includes(term.toLowerCase()) || c.code.toLowerCase().includes(term.toLowerCase()));

    return (
        <div className="flex w-[420px] flex-col gap-1 border p-2">
            <div className="flex items-center gap-2">
                <Input aria-label="Найти характеристику" placeholder="Найти характеристику" value={term} onChange={(e) => setTerm(e.target.value)} autoFocus />
                <Button variant="ghost" size="icon" aria-label="Закрыть" onClick={onClose}>
                    <X />
                </Button>
            </div>
            <div role="listbox" aria-label="Характеристики" className="flex max-h-64 flex-col overflow-auto">
                {matches.map((c) => (
                    <button
                        key={c.id}
                        type="button"
                        role="option"
                        aria-selected={false}
                        className="flex items-center justify-between px-2 py-2 text-left text-[13px] hover:bg-zinc-100"
                        onClick={() => onAdd(c)}
                    >
                        <span>
                            {c.name} <span className="font-mono text-[11px] text-muted-foreground">{c.code}</span>
                        </span>
                        <span className="text-xs text-muted-foreground">{typeLabels[c.type]}</span>
                    </button>
                ))}
                {matches.length === 0 && <p className="px-2 py-2 text-[13px] text-muted-foreground">Ничего не нашлось</p>}
            </div>
            <div className="border-t pt-1">
                <Button variant="ghost" size="sm" onClick={onCreate}>
                    <Plus />
                    Создать новую характеристику
                </Button>
            </div>
        </div>
    );
}

function VersionsTable({ versions }: { versions: SchemaVersion[] }) {
    return (
        <Table>
            <TableHeader>
                <TableRow>
                    <TableHead className="w-24">Версия</TableHead>
                    <TableHead className="w-40">Статус</TableHead>
                    <TableHead>Опубликована</TableHead>
                    <TableHead className="text-right">Характеристик</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {[...versions]
                    .sort((a, b) => b.number - a.number)
                    .map((v) => (
                        <TableRow key={v.id}>
                            <TableCell className="tabular">v{v.number}</TableCell>
                            <TableCell>{v.status === "Draft" ? <Badge variant="draft">Черновик</Badge> : <Badge variant="success">Опубликована</Badge>}</TableCell>
                            <TableCell className="tabular">{formatMoment(v.publishedAt)}</TableCell>
                            <TableCell className="tabular text-right">{v.items.length}</TableCell>
                        </TableRow>
                    ))}
            </TableBody>
        </Table>
    );
}
