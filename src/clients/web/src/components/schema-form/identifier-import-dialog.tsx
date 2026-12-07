import { useRef, useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { ClipboardPaste, FileSpreadsheet } from "lucide-react";
import type { XlsxImportCell, XlsxImportSheet } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { SelectField } from "@/components/ui/select-field";
import { Textarea } from "@/components/ui/textarea";
import { cn } from "@/lib/utils";
import type { FormField, FormValue } from "./schema-form";

type ImportMode = "text" | "excel";
export type ReadIdentifierWorkbook = (file: File) => Promise<XlsxImportSheet[]>;

const modes = [
    { key: "text", label: "Как текст", icon: ClipboardPaste },
    { key: "excel", label: "Из Excel", icon: FileSpreadsheet },
] as const;

function isHeader(value: string | null | undefined, field: FormField) {
    const name = value?.trim().toLowerCase();
    return name === field.title.toLowerCase() || name === field.key.toLowerCase()
        || (field.key.toLowerCase() === "vin" && name === "вин");
}

function validateRows(rows: XlsxImportCell[], field: FormField, mode: ImportMode, expected: number, unaffected: Set<unknown>) {
    for (const row of rows) {
        if (row.error) return `Строка ${row.row}. ${row.error}`;
        if (/[\t\r\n]/.test(row.value ?? "")) {
            return mode === "text" ? "Вставьте один столбец." : `Строка ${row.row}. В ячейке должно быть одно значение.`;
        }
        if (field.widget === "text" && !row.isText) {
            return `Строка ${row.row}. Сохраните ${field.title} в Excel как текст, чтобы сохранить все символы.`;
        }
        if (field.widget === "integer") {
            const value = row.value ?? "";
            if (!/^[+-]?\d+$/.test(value) || !Number.isSafeInteger(Number(value))) {
                return `Строка ${row.row}. Введите целое число в пределах точного представления.`;
            }
            if (!row.isText && Math.abs(Number(value)) >= 1e15) {
                return `Строка ${row.row}. Сохраните длинный номер в Excel как текст, чтобы сохранить все цифры.`;
            }
        }
    }

    if (rows.length !== expected) return `Ожидается строк: ${expected}. Получено: ${rows.length}.`;
    const values = rows.map((row) => identifierValue(row.value ?? "", field));
    if (field.unique && (new Set(values).size !== values.length || values.some((value) => unaffected.has(value)))) {
        return "В списке или заявлении есть повторяющиеся значения.";
    }

    return null;
}

function identifierValue(value: string, field: FormField) {
    return field.widget === "integer" ? Number(value) : value;
}

export function IdentifierImportDialog({ fields, selected, existing, readWorkbook, onApply, onClose }: {
    fields: FormField[];
    selected: number[];
    existing: FormValue[];
    readWorkbook?: ReadIdentifierWorkbook;
    onApply: (field: string, values: (string | number)[]) => void;
    onClose: () => void;
}) {
    const [mode, setMode] = useState<ImportMode>("text");
    const [fieldKey, setFieldKey] = useState(fields[0].key);
    const [text, setText] = useState("");
    const [sheetIndex, setSheetIndex] = useState<number>();
    const [columnAddress, setColumnAddress] = useState<string>();
    const [skipHeader, setSkipHeader] = useState<boolean>();
    const fileInput = useRef<HTMLInputElement>(null);
    const workbook = useMutation({
        mutationFn: (file: File) => {
            if (!readWorkbook || !file.name.toLowerCase().endsWith(".xlsx")) {
                throw new Error("Выберите книгу Excel (.xlsx).");
            }
            if (file.size > 5 * 1024 * 1024) {
                throw new Error("Размер файла Excel должен быть не больше 5 МБ.");
            }
            return readWorkbook(file);
        },
    });
    const field = fields.find((entry) => entry.key === fieldKey) ?? fields[0];
    const sheets = workbook.data ?? [];
    const suggestedSheet = sheets.findIndex((sheet) => sheet.columns.some((column) => isHeader(column.cells[0]?.value, field)));
    const activeSheet = sheetIndex ?? Math.max(0, suggestedSheet);
    const sheet = sheets[activeSheet];
    const column = sheet?.columns.find((entry) => entry.address === columnAddress)
        ?? sheet?.columns.find((entry) => isHeader(entry.cells[0]?.value, field)) ?? sheet?.columns[0];
    const hasHeader = skipHeader ?? isHeader(column?.cells[0]?.value, field);
    const rows = mode === "text"
        ? text.split(/\r\n|\n|\r/).map((value, i) => ({ row: i + 1, value: value.trim(), isText: true, error: null })).filter((row) => row.value)
        : (column?.cells ?? []).slice(hasHeader ? 1 : 0);

    const incoming = rows.map((row) => identifierValue(row.value ?? "", field));
    const unaffected = new Set(existing.filter((_, i) => !selected.includes(i)).map((item) => item[field.key]));
    const countsMatch = rows.length === selected.length && selected.length > 0;
    const error = rows.length > 0 ? validateRows(rows, field, mode, selected.length, unaffected)
        : column && mode === "excel" ? "В выбранном столбце нет данных после заголовка." : null;

    const resetColumn = () => { setColumnAddress(undefined); setSkipHeader(undefined); };
    const loadFile = (file: File) => {
        setSheetIndex(undefined);
        resetColumn();
        workbook.mutate(file);
    };

    return <Modal open onClose={onClose} title={`Вставить ${field.title}`} size="card"
        description={`Выбрано предметов: ${selected.length}. Значения будут записаны в порядке номеров предметов с заменой заполненных полей.`}
        footer={<>
            <Button variant="outline" onClick={onClose}>Отмена</Button>
            <Button disabled={!countsMatch || !!error || (mode === "excel" && workbook.isPending)}
                onClick={() => onApply(field.key, incoming)}>Заполнить столбец</Button>
        </>}>
        {fields.length > 1 && <SelectField aria-label="Столбец идентификаторов" value={field.key} onChange={(key) => {
            setFieldKey(key);
            setSheetIndex(undefined);
            resetColumn();
        }}>
            {fields.map((entry) => <option key={entry.key} value={entry.key}>{entry.title}</option>)}
        </SelectField>}
        {readWorkbook && <fieldset className="flex flex-wrap gap-2">
            <legend className="sr-only">Источник значений</legend>
            {modes.map(({ key, label, icon: Icon }) => <label key={key} className={cn(
                "flex cursor-pointer items-center gap-2 border px-3 py-2 text-sm focus-within:ring-2 focus-within:ring-primary",
                mode === key ? "border-blue-300 bg-blue-50 text-blue-900" : "hover:bg-zinc-50",
            )}>
                <input type="radio" name="identifier-import-mode" className="sr-only" checked={mode === key} onChange={() => setMode(key)} />
                <Icon className="size-4" aria-hidden />{label}
            </label>)}
        </fieldset>}
        {mode === "text" ? <div className="flex flex-col gap-1">
            <label htmlFor="identifier-import-text" className="text-sm font-medium">Значения столбца</label>
            <Textarea id="identifier-import-text" className="min-h-28 font-mono" placeholder="По одному значению на строку"
                value={text} onChange={(event) => setText(event.target.value)} />
        </div> : <>
            <div className="flex flex-wrap items-center gap-3">
                <input ref={fileInput} aria-label="Файл Excel" type="file" accept=".xlsx" className="hidden"
                    onChange={(event) => {
                        const file = event.target.files?.[0];
                        event.target.value = "";
                        if (file) loadFile(file);
                    }} />
                <Button variant="outline" disabled={workbook.isPending} onClick={() => fileInput.current?.click()}>
                    <FileSpreadsheet aria-hidden />Выбрать файл Excel
                </Button>
                <span className="break-all text-sm text-muted-foreground">{workbook.variables?.name ?? ".xlsx, до 5 МБ"}</span>
            </div>
            {workbook.isPending && <p role="status" className="text-sm text-muted-foreground">Читаем книгу Excel…</p>}
            <ErrorBanner error={workbook.error} />
            {sheet && column && <>
                <div className="grid gap-3 sm:grid-cols-2">
                    <label className="flex flex-col gap-1 text-sm" htmlFor="identifier-import-sheet">Лист
                        <SelectField id="identifier-import-sheet" value={activeSheet} onChange={(value) => { setSheetIndex(Number(value)); resetColumn(); }}>
                            {sheets.map((entry, i) => <option key={i} value={i}>{entry.name}</option>)}
                        </SelectField>
                    </label>
                    <label className="flex flex-col gap-1 text-sm" htmlFor="identifier-import-column">Столбец Excel
                        <SelectField id="identifier-import-column" value={column.address} onChange={(address) => {
                            setColumnAddress(address);
                            setSkipHeader(undefined);
                        }}>
                            {sheet.columns.map((entry) => <option key={entry.address} value={entry.address}>
                                {entry.address}{entry.cells[0]?.value ? ` · ${entry.cells[0].value.slice(0, 40)}` : ""}
                            </option>)}
                        </SelectField>
                    </label>
                </div>
                <label className="flex items-center gap-2 text-sm" htmlFor="identifier-import-header">
                    <Checkbox id="identifier-import-header" checked={hasHeader} onCheckedChange={setSkipHeader} />
                    Первая заполненная ячейка — заголовок
                </label>
            </>}
        </>}
        {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
        {rows.length > 0 && <div className="max-h-48 overflow-auto border">
            <table className="w-full border-separate border-spacing-0 text-left text-[13px]" aria-label="Предпросмотр заполнения">
                <thead className="sticky top-0 bg-zinc-100 text-xs text-zinc-600">
                    <tr>
                        <th className="border-b px-3 py-2" scope="col">Предмет</th>
                        {mode === "excel" && <th className="border-b px-3 py-2" scope="col">Ячейка Excel</th>}
                        <th className="border-b px-3 py-2" scope="col">{field.title}</th>
                    </tr>
                </thead>
                <tbody>{rows.slice(0, selected.length + 1).map((row, i) => <tr key={row.row}>
                    <th scope="row" className="border-b px-3 py-1 font-normal">{i < selected.length ? selected[i] + 1 : "—"}</th>
                    {mode === "excel" && <td className="border-b px-3 py-1 font-mono">{column?.address}{row.row}</td>}
                    <td className="border-b px-3 py-1 font-mono break-all">{row.error ?? row.value}</td>
                </tr>)}</tbody>
            </table>
        </div>}
    </Modal>;
}
