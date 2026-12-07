import { useState, type ReactNode } from "react";
import { ClipboardPaste, CopyPlus, Layers3, Pencil, Plus, Search, SlidersHorizontal, Trash2 } from "lucide-react";
import { Modal } from "@/components/common/modal";
import { useToast } from "@/components/ui/notification";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Textarea } from "@/components/ui/textarea";
import { useEntries } from "@/features/reference/api";
import { formatMoney, today } from "@/lib/format";
import type { FormSchemaAssetType, FormValue } from "./schema-form";

type Item = FormValue;
type CommonEditor = (type: FormSchemaAssetType, value: Item, change: (item: Item) => void, target?: Item[]) => ReactNode;
type Dialog = "batch" | "fill" | "paste" | "remove";
const values = (item: Item) => (item.characteristics ?? {}) as FormValue;
const filled = (value: unknown) => value !== undefined && value !== null && value !== "" && (!Array.isArray(value) || value.length > 0);

function patchItem(item: Item, patch: Item, type: FormSchemaAssetType): Item {
    const changes = values(patch);
    const next = { ...values(item), ...changes };
    for (const field of type.fields) {
        const parent = field.dependsOn;
        if (parent && !(field.key in changes) && parent in changes && values(item)[parent] !== changes[parent]) {
            delete next[field.key];
        }
    }
    const updated: Item = { ...item, ...patch, characteristics: next };
    if ("purchaseCurrency" in patch && patch.purchaseCurrency !== item.purchaseCurrency) {
        delete updated.purchaseExchangeRate;
    }
    return updated;
}

export function ItemsWorkbench({ items, types, errors, date, disabled, onChange, onOpenItem, renderCommon }: {
    items: Item[];
    types: FormSchemaAssetType[];
    errors?: Record<string, string[]>;
    date?: string;
    disabled?: boolean;
    onChange: (items: Item[]) => void;
    onOpenItem?: (index: number) => void;
    renderCommon: CommonEditor;
}) {
    const toast = useToast();
    const [query, setQuery] = useState("");
    const [selected, setSelected] = useState<number[]>([]);
    const [dialog, setDialog] = useState<Dialog | null>(null);
    const [count, setCount] = useState("20");
    const [typeId, setTypeId] = useState(types.length === 1 ? types[0].id : 0);
    const [patch, setPatch] = useState<Item>({});
    const [paste, setPaste] = useState("");
    const [overwrite, setOverwrite] = useState(false);
    const [fieldKey, setFieldKey] = useState("");
    const picked = selected.filter((index) => index < items.length).sort((a, b) => a - b);
    const sameType = picked.length > 0 && picked.every((index) => items[index].assetTypeId === items[picked[0]].assetTypeId)
        ? types.find((type) => type.id === items[picked[0]].assetTypeId) : undefined;
    const batchType = types.find((type) => type.id === typeId);
    const identifiers = sameType?.fields.filter((field) => field.unique && field.widget === "text" && !field.computed) ?? [];
    const identifier = identifiers.find((field) => field.key === fieldKey) ?? identifiers[0];
    const visibleColumns = [...new Map(types.filter((type) => items.some((item) => item.assetTypeId === type.id))
        .flatMap((type) => type.fields.filter((field) => !field.sensitive && !field.computed &&
            (field.unique || /^(brand|make|model|color|colour|year|vin)$/i.test(field.key) || /марка|модель|цвет|VIN/i.test(field.title))))
        .map((field) => [field.key, field])).values()]
        .sort((a, b) => Number(!!b.unique) - Number(!!a.unique)).slice(0, 5);
    const rows = items.map((item, index) => ({ item, index, type: types.find((type) => type.id === item.assetTypeId) }));
    const filtered = rows.filter(({ item, index, type }) => [index + 1, type?.name, ...Object.values(values(item))]
        .some((value) => String(value ?? "").toLocaleLowerCase().includes(query.trim().toLocaleLowerCase())));
    const allVisible = filtered.length > 0 && filtered.every(({ index }) => picked.includes(index));
    const lines = paste.trim().split(/\r?\n/).map((line) => line.trim()).filter(Boolean);
    const otherValues = new Set(rows.filter(({ index }) => !picked.includes(index)).map(({ item }) => values(item)[identifier?.key ?? ""]));
    const pasteError = lines.length > 0 && (lines.length !== picked.length ? `Ожидается строк: ${picked.length}. Вставлено: ${lines.length}.`
        : new Set(lines).size !== lines.length || lines.some((line) => otherValues.has(line)) ? "В списке или заявлении есть повторяющиеся значения."
            : lines.some((line) => line.includes("\t")) ? "Вставьте один столбец." : undefined);
    const quantity = Number(count);
    const validCount = Number.isInteger(quantity) && quantity > 0 && quantity <= 200;
    const close = () => setDialog(null);
    const open = (next: Dialog) => { setPatch({}); setPaste(""); setOverwrite(false); setDialog(next); };
    const add = () => {
        const type = types.length === 1 ? types[0] : undefined;
        onChange([...items, type ? { assetTypeId: type.id, schemaVersionId: type.schemaVersionId } : {}]);
        onOpenItem?.(items.length);
    };
    const saveBatch = () => {
        if (!batchType || !validCount) return;
        const start = items.filter((item) => Object.keys(item).length > 0);
        onChange([...start, ...Array.from({ length: quantity }, () => ({
            ...structuredClone(patch), assetTypeId: batchType.id, schemaVersionId: batchType.schemaVersionId,
        }))]);
        setQuery("");
        setSelected([]);
        close();
        toast.success(`Добавлено объектов: ${quantity}`);
    };
    const fill = () => {
        if (!sameType) return;
        onChange(items.map((item, index) => {
            if (!picked.includes(index)) return item;
            const characteristics = Object.fromEntries(Object.entries(values(patch))
                .filter(([key, value]) => filled(value) && (overwrite || !filled(values(item)[key]))));
            const fields = Object.fromEntries(Object.entries(patch)
                .filter(([key, value]) => key !== "characteristics" && filled(value) && (overwrite || !filled(item[key]))));
            return patchItem(item, { ...fields, characteristics }, sameType);
        }));
        close();
        toast.success("Общие значения применены");
    };
    const pasteColumn = () => {
        if (!identifier || pasteError || lines.length !== picked.length) return;
        const byIndex = new Map(picked.map((index, i) => [index, lines[i]]));
        onChange(items.map((item, index) => byIndex.has(index)
            ? { ...item, characteristics: { ...values(item), [identifier.key]: byIndex.get(index) } } : item));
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
            <div className="flex flex-wrap items-center justify-between gap-2 border bg-zinc-50 p-2.5">
                {picked.length > 0 ? <div className="flex flex-wrap items-center gap-2">
                    <span role="status" className="px-1 text-[13px] font-semibold">Выбрано {picked.length} из {items.length}</span>
                    <Button variant="outline" size="sm" disabled={!sameType} onClick={() => open("fill")}><SlidersHorizontal />Заполнить общие поля</Button>
                    {identifiers.length > 0 && <Button variant="outline" size="sm" onClick={() => open("paste")}><ClipboardPaste />Вставить {identifiers.length === 1 ? identifiers[0].title : "идентификаторы"}</Button>}
                    <Button variant="ghost" size="icon" aria-label="Удалить выбранные предметы" onClick={() => open("remove")}><Trash2 /></Button>
                    <Button variant="ghost" size="sm" onClick={() => setSelected([])}>Снять выбор</Button>
                    {!sameType && <span className="text-xs text-muted-foreground">Для массового заполнения выберите один вид имущества</span>}
                </div> : <label className="relative min-w-[205px] grow sm:max-w-[300px]">
                    <Search className="pointer-events-none absolute left-2.5 top-3 z-[1] size-4 text-muted-foreground" aria-hidden />
                    <Input className="pl-8" aria-label="Поиск по предметам" placeholder="Поиск по предметам" value={query} onChange={(e) => setQuery(e.target.value)} />
                </label>}
                {query && <Button variant="ghost" size="sm" onClick={() => setQuery("")}>Сбросить поиск</Button>}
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
                                    const own = type?.fields.find((entry) => entry.key === field.key);
                                    const value = values(item)[field.key];
                                    return <td key={field.key} className="border-b px-2 py-1 whitespace-nowrap">
                                        {own?.dictionaryCode && filled(value) ? <DictionaryValue code={own.dictionaryCode} value={value} date={date} />
                                            : filled(value) ? <span className={own?.unique ? "font-mono text-xs" : undefined}>{String(value)}</span>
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
            <p className="text-xs text-muted-foreground">Показано {filtered.length} из {items.length}. Откройте строку для доступа ко всем полям предмета.</p>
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
        <Modal open={dialog === "fill"} onClose={close} title={`Общие поля · ${picked.length} предметов`} size="card"
            description="Введите значения для выбранных предметов. Поля, которые вы оставите пустыми, сохранят свои значения."
            footer={<><Button variant="outline" onClick={close}>Отмена</Button><Button
                disabled={!Object.entries(patch).some(([key, value]) => key === "characteristics" ? Object.values(values(patch)).some(filled) : filled(value))}
                onClick={fill}>Применить к выбранным</Button></>}>
            <label className="flex items-center gap-2 text-sm" htmlFor="items-overwrite"><Checkbox id="items-overwrite" checked={overwrite} onCheckedChange={(checked) => setOverwrite(checked === true)} />Заменить уже заполненные значения</label>
            {sameType && renderCommon(sameType, patch, setPatch, picked.map((index) => items[index]))}
        </Modal>
        <Modal open={dialog === "paste"} onClose={close} title={`Вставить ${identifier?.title ?? "идентификаторы"}`} size="card"
            description={`Вставьте ${picked.length} значений, по одному на строку. Они заменят значения в выбранных строках по порядку номеров.`}
            footer={<><Button variant="outline" onClick={close}>Отмена</Button><Button disabled={!paste.trim() || Boolean(pasteError)} onClick={pasteColumn}>Заполнить столбец</Button></>}>
            {identifiers.length > 1 && <SelectField aria-label="Столбец идентификаторов" value={identifier?.key ?? ""} onChange={setFieldKey}>
                {identifiers.map((field) => <option key={field.key} value={field.key}>{field.title}</option>)}
            </SelectField>}
            <Textarea aria-label="Значения столбца" className="min-h-32 font-mono" value={paste} onChange={(e) => setPaste(e.target.value)} />
            {pasteError && <p role="alert" className="text-sm text-destructive">{pasteError}</p>}
        </Modal>
        <Modal open={dialog === "remove"} onClose={close} title={`Удалить выбранные предметы (${picked.length})?`} size="confirm"
            footer={<><Button variant="outline" onClick={close}>Отмена</Button><Button variant="destructive" onClick={() => {
                onChange(items.filter((_, index) => !picked.includes(index)));
                setSelected([]);
                close();
            }}>Удалить</Button></>} />
    </>;
}

function DictionaryValue({ code, value, date }: { code: string; value: unknown; date?: string }) {
    const entries = useEntries(code, date ?? today()).data ?? [];
    return <>{(Array.isArray(value) ? value : [value]).map((key) => entries.find((entry) => entry.code === key)?.name ?? String(key)).join(", ")}</>;
}
