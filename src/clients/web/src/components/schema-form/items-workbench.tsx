import { useState, type ReactNode } from "react";
import { Popover } from "antd";
import { useQueries } from "@tanstack/react-query";
import { ClipboardPaste, Columns3, CopyPlus, Layers3, Pencil, Plus, Search, SlidersHorizontal, Trash2 } from "lucide-react";
import { getAssetTypeGetSchemaQueryOptions } from "@/api/generated/catalog/catalog";
import { groupItemsByType, ItemTypePicker } from "@/components/common/item-type-picker";
import { Modal } from "@/components/common/modal";
import { useToast } from "@/components/ui/notification";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { useEntries } from "@/features/reference/api";
import { formatMoney, today } from "@/lib/format";
import type { FormField, FormSchemaAssetType, FormValue } from "./schema-form";
import { IdentifierImportDialog, type ReadIdentifierWorkbook } from "./identifier-import-dialog";
import { BulkItemEditDialog, type BulkField, type CheckBulkItems } from "./bulk-item-edit-dialog";

type Item = FormValue;
type CommonEditor = (type: FormSchemaAssetType, value: Item, change: (item: Item) => void) => ReactNode;
type Dialog = "batch" | "fill" | "paste" | "remove";
export interface ItemTypeView {
    active?: string;
    onChange: (value: string) => void;
    columnsByType: Record<string, string[]>;
    onColumnsChange: (value: Record<string, string[]>) => void;
}

const values = (item: Item) => (item.characteristics ?? {}) as FormValue;
const filled = (value: unknown) => value !== undefined && value !== null && value !== "" && (!Array.isArray(value) || value.length > 0);

function defaultColumns(fields: FormField[], items: Item[], identifier?: string | null) {
    const priority = (field: FormField) => {
        if (field.key === identifier || field.unique) return 0;
        if (/(?:brand|make|model|color|colour|year|manufacturer)/i.test(field.key)) return 1;
        if (items.some((item) => filled(values(item)[field.key]))) return 2;
        return field.required ? 3 : 4;
    };
    return [...fields].sort((a, b) => priority(a) - priority(b)).slice(0, 6);
}

export function ItemsWorkbench({ items, types, errors, date, disabled, onChange, onOpenItem, readIdentifierWorkbook, itemTypeView, renderCommon,
    bulkFields, renderBulkValue, validateBulkItems }: {
    items: Item[];
    types: FormSchemaAssetType[];
    errors?: Record<string, string[]>;
    date?: string;
    disabled?: boolean;
    onChange: (items: Item[]) => void;
    onOpenItem?: (index: number) => void;
    readIdentifierWorkbook?: ReadIdentifierWorkbook;
    itemTypeView?: ItemTypeView;
    renderCommon: CommonEditor;
    bulkFields: (type: FormSchemaAssetType) => BulkField[];
    renderBulkValue: React.ComponentProps<typeof BulkItemEditDialog>["renderValue"];
    validateBulkItems?: CheckBulkItems;
}) {
    const toast = useToast();
    const [query, setQuery] = useState("");
    const [selected, setSelected] = useState<number[]>([]);
    const [dialog, setDialog] = useState<Dialog | null>(null);
    const [count, setCount] = useState("20");
    const [typeId, setTypeId] = useState(types.length === 1 ? types[0].id : 0);
    const [patch, setPatch] = useState<Item>({});
    const [localGroup, setLocalGroup] = useState<string>();
    const [localColumns, setLocalColumns] = useState<Record<string, string[]>>({});
    const columnsByType = itemTypeView?.columnsByType ?? localColumns;
    const setColumnsByType = itemTypeView?.onColumnsChange ?? setLocalColumns;
    const rows = items.map((item, index) => ({ item, index, type: types.find((type) => type.id === item.assetTypeId) }));
    const groups = groupItemsByType(rows, ({ item, type }) => ({
        key: String(item.assetTypeId ?? ""),
        name: type?.name ?? (item.assetTypeId == null ? "Без вида имущества" : "Вид вне текущей схемы"),
    }));
    const group = groups.find((entry) => entry.key === (itemTypeView?.active ?? localGroup)) ?? groups[0];
    const groupKey = group?.key ?? "";
    const groupRows = group?.items ?? [];
    const groupType = groupRows[0]?.type;
    const groupIndexes = new Set(groupRows.map((row) => row.index));
    const picked = selected.filter((index) => groupIndexes.has(index)).sort((a, b) => a - b);
    const batchType = types.find((type) => type.id === typeId);
    const identifier = groupType?.identifierCharacteristic;
    const previousVersions = [...new Set(picked.map((index) => items[index].schemaVersionId)
        .filter((id): id is number => typeof id === "number" && id !== groupType?.schemaVersionId))];
    const previousSchemas = useQueries({ queries: previousVersions.map((id) => getAssetTypeGetSchemaQueryOptions(id)) });
    const identifiers = (groupType?.fields ?? []).filter((field) =>
        (field.key === identifier || field.unique) && (field.widget === "text" || field.widget === "integer") && !field.computed && !field.sensitive
        && previousSchemas.every(({ data }) => data?.items.some((item) => item.code === field.key && !item.formula)
            && (field.unique || data.operations?.identifierCharacteristic === field.key)))
        .sort((a, b) => Number(b.key === identifier) - Number(a.key === identifier));
    const availableColumns = groupType?.fields.filter((field) => !field.sensitive) ?? [];
    const defaults = defaultColumns(availableColumns, groupRows.map((row) => row.item), identifier);
    const savedColumns = columnsByType[groupKey];
    const visibleColumns = savedColumns ? savedColumns.flatMap((key) => availableColumns.filter((field) => field.key === key)) : defaults;
    const filtered = groupRows.filter(({ item, index }) => [index + 1, group?.name, ...availableColumns.map((field) => values(item)[field.key])]
        .some((value) => String(value ?? "").toLocaleLowerCase().includes(query.trim().toLocaleLowerCase())));
    const allVisible = filtered.length > 0 && filtered.every(({ index }) => picked.includes(index));
    const quantity = Number(count);
    const validCount = Number.isInteger(quantity) && quantity > 0 && quantity <= 200;
    const editableFields = groupType ? bulkFields(groupType) : [];
    const incompatible = new Set(availableColumns.filter((field) => previousSchemas.some(({ data }) =>
        data?.operations?.identifierCharacteristic === field.key
        || !data?.items.some((item) => item.code === field.key && !item.formula && (item.dependsOn ?? null) === (field.dependsOn ?? null))))
        .map((field) => field.key));
    // Keep characteristics whose dependency would be cleared under a different, historical schema out of a mixed edit.
    for (const { data } of previousSchemas) {
        for (const field of data?.items ?? []) {
            if (field.dependsOn && (incompatible.has(field.code) || !availableColumns.some((current) => current.key === field.code))) {
                incompatible.add(field.dependsOn);
            }
        }
    }
    const fields = editableFields.filter((field) => field.itemField || !incompatible.has(field.key));
    const targets = dialog === "fill" ? picked.map((index) => {
        const item = items[index];
        const version = previousVersions.indexOf(Number(item.schemaVersionId));
        const fields = version === -1 ? groupType?.fields ?? [] : (previousSchemas[version].data?.items ?? [])
            .map(({ code, name, dependsOn }) => ({ key: code, title: name, dependsOn }));
        return { index, item, fields };
    }) : [];
    const close = () => setDialog(null);
    const open = (next: Dialog) => {
        if (next === "batch") setTypeId(groupType?.id ?? (types.length === 1 ? types[0].id : 0));
        setPatch({});
        setDialog(next);
    };
    const selectGroup = (key: string) => {
        (itemTypeView?.onChange ?? setLocalGroup)(key);
        setSelected([]);
        setQuery("");
    };
    const add = () => {
        const type = groupType ?? (types.length === 1 ? types[0] : undefined);
        onChange([...items, type ? { assetTypeId: type.id, schemaVersionId: type.schemaVersionId } : {}]);
        onOpenItem?.(items.length);
    };
    const saveBatch = () => {
        if (!batchType || !validCount) return;
        const start = items.filter((item) => Object.keys(item).length > 0);
        onChange([...start, ...Array.from({ length: quantity }, () => ({
            ...structuredClone(patch), assetTypeId: batchType.id, schemaVersionId: batchType.schemaVersionId,
        }))]);
        selectGroup(String(batchType.id));
        close();
        toast.success(`Добавлено объектов: ${quantity}`);
    };
    const pasteColumn = (key: string, identifiers: (string | number)[]) => {
        if (disabled || identifiers.length !== picked.length) return;
        const byIndex = new Map(picked.map((index, i) => [index, identifiers[i]]));
        onChange(items.map((item, index) => byIndex.has(index)
            ? { ...item, characteristics: { ...values(item), [key]: byIndex.get(index) } } : item));
        close();
    };

    return <>
        <div className="flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-2 text-sm"><Layers3 className="size-4 text-primary" /><strong>{items.length}</strong><span className="text-muted-foreground">в заявлении</span></div>
            {!disabled && <div className="flex flex-wrap gap-2">
                <Button variant="outline" size="sm" onClick={add}><Plus />Добавить предмет</Button>
                <Button variant="outline" size="sm" onClick={() => open("batch")}><CopyPlus />Добавить партию</Button>
            </div>}
        </div>
        {items.length === 0 && <p className="p-3 text-sm text-muted-foreground">В заявлении пока нет предметов.</p>}
        {items.length > 0 && <>
            <ItemTypePicker groups={groups} active={group?.key} onSelect={selectGroup} />
            <div className={`flex flex-wrap items-center justify-between gap-2 border p-2.5 ${picked.length > 0 ? "border-blue-200 bg-blue-50" : "bg-zinc-50"}`}>
                {picked.length > 0 ? <div className="flex flex-wrap items-center gap-2">
                    <span role="status" className="px-1 text-[13px] font-semibold">Выбрано {picked.length} из {groupRows.length}</span>
                    {validateBulkItems && <Button size="sm" disabled={!groupType || disabled} onClick={() => open("fill")}>
                        <SlidersHorizontal />Массовое редактирование
                    </Button>}
                    {identifiers.length > 0 && <Button variant="outline" size="sm" onClick={() => open("paste")}><ClipboardPaste />Вставить {identifiers.length === 1 ? identifiers[0].title : "идентификаторы"}</Button>}
                    <Button variant="ghost" size="icon" aria-label="Удалить выбранные предметы" onClick={() => open("remove")}><Trash2 /></Button>
                    <Button variant="ghost" size="sm" onClick={() => setSelected([])}>Снять выбор</Button>
                    {!groupType && <span className="text-xs text-muted-foreground">Укажите вид имущества в карточках предметов</span>}
                </div> : <label className="relative min-w-[205px] grow sm:max-w-[300px]">
                    <Search className="pointer-events-none absolute left-2.5 top-3 z-[1] size-4 text-muted-foreground" aria-hidden />
                    <Input className="pl-8" aria-label="Поиск по предметам" placeholder={groups.length > 1 ? "Поиск в группе" : "Поиск по предметам"}
                        value={query} onChange={(e) => setQuery(e.target.value)} />
                </label>}
                <div className="ml-auto flex flex-wrap gap-2">
                    {query && <Button variant="ghost" size="sm" onClick={() => setQuery("")}>Сбросить поиск</Button>}
                    {availableColumns.length > 0 && <Popover trigger="click" placement="bottomRight" content={
                        <div className="flex flex-col gap-2">
                            <fieldset className="max-h-64 overflow-auto">
                                <legend className="mb-1 text-sm font-medium">Характеристики в таблице</legend>
                                {availableColumns.map((field) => <label key={field.key} className="flex items-center gap-2 p-1 text-[13px]">
                                    <Checkbox checked={visibleColumns.some((entry) => entry.key === field.key)}
                                        onCheckedChange={(checked) => {
                                            const keys = visibleColumns.map((entry) => entry.key);
                                            setColumnsByType({ ...columnsByType, [groupKey]: checked ? [...keys, field.key] : keys.filter((key) => key !== field.key) });
                                        }} />
                                    {field.title}
                                </label>)}
                            </fieldset>
                            <Button variant="ghost" size="sm" onClick={() => {
                                setColumnsByType(Object.fromEntries(Object.entries(columnsByType).filter(([key]) => key !== groupKey)));
                            }}>Сбросить столбцы</Button>
                        </div>
                    }>
                        <Button variant="outline" size="sm"><Columns3 />Столбцы</Button>
                    </Popover>}
                </div>
            </div>
            <div className="max-h-[510px] overflow-auto border [scrollbar-gutter:stable]">
                <table className="w-full border-separate border-spacing-0 text-left text-[13px]" aria-label="Список предметов лизинга">
                    <thead className="sticky top-0 z-[1] bg-zinc-100 text-xs text-zinc-600">
                        <tr>
                            {!disabled && <th className="w-10 border-b px-2.5 py-3" scope="col">
                                <Checkbox aria-label="Выбрать все видимые предметы" checked={allVisible}
                                    ref={(element) => { if (element) element.indeterminate = !allVisible && filtered.some(({ index }) => picked.includes(index)); }}
                                    onCheckedChange={() => setSelected(allVisible ? picked.filter((i) => !filtered.some((r) => r.index === i)) : [...new Set([...picked, ...filtered.map((r) => r.index)])])} />
                            </th>}
                            <th className="w-10 border-b px-2 py-3" scope="col">№</th>
                            <th className="min-w-[115px] border-b px-2 py-3" scope="col">Вид имущества</th>
                            {visibleColumns.map((field) => <th key={field.key} className="border-b px-2 py-3" scope="col">{field.title}</th>)}
                            <th className="min-w-[90px] border-b px-2 py-3 text-right" scope="col">Стоимость</th>
                            <th className="w-12 border-b px-2 py-3" scope="col"><span className="sr-only">Действия</span></th>
                        </tr>
                    </thead>
                    <tbody>
                        {filtered.map(({ item, index, type }) => {
                            const invalid = Object.keys(errors ?? {}).some((key) => key === `items[${index}]` || key.startsWith(`items[${index}].`));
                            return <tr key={index} className={picked.includes(index) ? "bg-blue-50" : "hover:bg-zinc-50"}>
                                {!disabled && <td className="border-b px-2.5 py-1"><Checkbox aria-label={`Выбрать предмет ${index + 1}`}
                                    checked={picked.includes(index)} onCheckedChange={(checked) => setSelected(checked ? [...picked, index] : picked.filter((i) => i !== index))} /></td>}
                                <th scope="row" className="border-b px-2 py-1 font-mono font-normal text-muted-foreground">{index + 1}</th>
                                <td className="border-b px-2 py-1 font-medium">{type?.name ?? "Выберите вид"}{invalid && <span className="ml-1 text-destructive" title="Есть ошибки">!</span>}</td>
                                {visibleColumns.map((field) => {
                                    const value = values(item)[field.key];
                                    return <td key={field.key} className="border-b px-2 py-1 whitespace-nowrap">
                                        {field.dictionaryCode && filled(value) ? <DictionaryValue code={field.dictionaryCode} value={value} date={date} />
                                            : filled(value) ? <span className={field.unique || field.key === identifier ? "font-mono text-xs" : undefined}>{characteristicText(value)}</span>
                                                : <span className="text-muted-foreground">—</span>}
                                    </td>;
                                })}
                                <td className="border-b px-2 py-1 text-right whitespace-nowrap">{typeof item.cost === "number" ? formatMoney(item.cost) : "—"}</td>
                                <td className="border-b px-2 py-1">
                                    <Button id={`item${index}`} variant="ghost" size="icon" aria-label={`Открыть предмет ${index + 1}`} onClick={() => onOpenItem?.(index)}><Pencil /></Button>
                                </td>
                            </tr>;
                        })}
                    </tbody>
                </table>
                {!filtered.length && <p className="p-4 text-sm text-muted-foreground">Предметы по этому запросу не найдены.</p>}
            </div>
            <p className="text-xs text-muted-foreground">Показано {filtered.length} из {groupRows.length}. Откройте строку для доступа ко всем полям предмета.</p>
        </>}
        <Modal open={dialog === "batch"} onClose={close} title="Добавить партию" size="card"
            description="Создайте несколько предметов одного вида. Заполненные здесь значения получит каждый предмет."
            footer={<><Button variant="outline" onClick={close}>Отмена</Button><Button disabled={!batchType || !validCount} onClick={saveBatch}>Добавить предметы{validCount ? ` · ${quantity}` : ""}</Button></>}>
            <div className="grid grid-cols-[minmax(0,1fr)_140px] gap-3">
                <label className="flex flex-col gap-1 text-sm">Вид имущества
                    <SelectField value={typeId || ""} onChange={(value) => { setTypeId(Number(value)); setPatch({}); }}>
                        <option value="">Выберите вид</option>{types.map((type) => <option key={type.id} value={type.id}>{type.name}</option>)}
                    </SelectField>
                </label>
                <label className="flex flex-col gap-1 text-sm">Количество
                    <Input type="number" min={1} max={200} step={1} value={count} onChange={(e) => setCount(e.target.value)} />
                </label>
            </div>
            {batchType && renderCommon(batchType, patch, setPatch)}
        </Modal>
        {dialog === "fill" && !disabled && validateBulkItems && groupType && targets.length > 0 &&
            <BulkItemEditDialog items={items} targets={targets} fields={fields} allFields={[...groupType.fields, ...editableFields.filter((field) => field.itemField)]}
                groupName={groupType.name} date={date} validate={validateBulkItems} renderValue={renderBulkValue} onClose={close}
                schemaNotice={previousSchemas.some((query) => query.isPending) ? "Загружаем схемы выбранных предметов…"
                    : fields.length < editableFields.length ? "Список полей учитывает схемы всех выбранных предметов." : undefined}
                onApply={(next, count) => {
                    onChange(next);
                    close();
                    toast.success(`Изменено предметов: ${count}. Сохраните заявление.`);
                }} />}
        {dialog === "paste" && identifiers.length > 0 && !disabled && <IdentifierImportDialog
            fields={identifiers} selected={picked} existing={items.map(values)} readWorkbook={readIdentifierWorkbook} onApply={pasteColumn} onClose={close} />}
        <Modal open={dialog === "remove"} onClose={close} title={`Удалить выбранные предметы (${picked.length})?`} size="confirm"
            footer={<><Button variant="outline" onClick={close}>Отмена</Button><Button variant="destructive" onClick={() => {
                onChange(items.filter((_, index) => !picked.includes(index)));
                setSelected([]);
                close();
            }}>Удалить</Button></>} />
    </>;
}

function characteristicText(value: unknown): string {
    if (typeof value === "boolean") return value ? "Да" : "Нет";
    if (Array.isArray(value)) return value.join(", ");
    if (value && typeof value === "object" && "amount" in value && "currency" in value && typeof value.amount === "number") {
        return `${formatMoney(value.amount)} ${value.currency ?? ""}`;
    }
    return String(value);
}

function DictionaryValue({ code, value, date }: { code: string; value: unknown; date?: string }) {
    const entries = useEntries(code, date ?? today()).data ?? [];
    return <>{(Array.isArray(value) ? value : [value]).map((key) => entries.find((entry) => entry.code === key)?.name ?? String(key)).join(", ")}</>;
}
