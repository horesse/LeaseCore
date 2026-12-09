import { useId, useRef, useState, type ReactNode } from "react";
import { ArrowLeft, ArrowRight, Check, ListChecks, Plus, Trash2 } from "lucide-react";
import { useMutation } from "@tanstack/react-query";
import type { BulkItemCheckTarget } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { Button } from "@/components/ui/button";
import { SelectField } from "@/components/ui/select-field";
import { useParty } from "@/features/parties/api";
import { useEntries } from "@/features/reference/api";
import { formatDate, formatMoney, formatNumber, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { FormField, FormValue, JsonSchema } from "./schema-form";

type Errors = Record<string, string[]>;
type Operation = "replace" | "fill" | "clear";
export type BulkField = FormField & { itemField?: boolean; schema?: JsonSchema };
export type ItemFieldDependency = Pick<FormField, "key" | "title" | "dependsOn">;
export type CheckBulkItems = (items: FormValue[], targets: BulkItemCheckTarget[]) => Promise<Errors>;

interface Target {
    index: number;
    item: FormValue;
    fields: ItemFieldDependency[];
}

interface FieldEdit {
    field: BulkField;
    operation: Operation;
    value?: unknown;
}

interface Difference {
    field: BulkField;
    before: unknown;
    after: unknown;
}

const fieldId = (field: BulkField) => field.itemField ? field.key : `characteristics.${field.key}`;
const characteristics = (item: FormValue) => (item.characteristics ?? {}) as FormValue;
const hasValue = (value: unknown) => value != null && (typeof value !== "string" || value.trim() !== "") && (!Array.isArray(value) || value.length > 0);
const equal = (a: unknown, b: unknown) => a === b || JSON.stringify(a) === JSON.stringify(b);
const operationLabels: Record<Operation, string> = { replace: "Заменить у всех", fill: "Заполнить пустые", clear: "Очистить" };

function planChanges({ item, fields }: Target, edits: FieldEdit[], definitions: BulkField[], parents: FormValue) {
    const original = characteristics(item);
    const after = { ...original };
    const next = { ...item };
    const differences: Difference[] = [];
    const change = (field: BulkField, values: FormValue, value: unknown) => {
        const before = values[field.key];
        if (equal(before, value) || (!hasValue(before) && !hasValue(value))) return;
        if (value === undefined) delete values[field.key];
        else values[field.key] = value;
        differences.push({ field, before, after: value });
    };
    const apply = (edit: FieldEdit, values: FormValue) => {
        if (edit.operation === "fill" && hasValue(values[edit.field.key])) return;
        change(edit.field, values, edit.operation === "clear" ? undefined : edit.value);
    };
    for (const edit of edits.filter(({ field }) => field.itemField)) apply(edit, next);
    if (next.purchaseCurrency !== item.purchaseCurrency) delete next.purchaseExchangeRate;

    const byKey = new Map(fields.map((field) => [field.key, field]));
    const visited = new Set<string>();
    const applyCharacteristic = (key: string) => {
        const field = byKey.get(key);
        if (!field || visited.has(key)) return;
        visited.add(key);
        const definition = definitions.find((definition) => !definition.itemField && definition.key === key);
        const edit = edits.find(({ field }) => !field.itemField && field.key === key);
        const parent = field.dependsOn;
        if (parent) applyCharacteristic(parent);
        const validParent = !parent || (hasValue(after[parent]) && after[parent] === parents[parent]);
        const invalidated = parent && !equal(after[parent], original[parent]);
        if (edit && (edit.operation === "clear" || validParent) && (edit.operation !== "fill" || invalidated || !hasValue(after[key]))) {
            change(edit.field, after, edit.operation === "clear" ? undefined : edit.value);
        } else if (invalidated) {
            change(definition ?? { ...field, widget: "text" }, after, undefined);
        }
    };
    for (const { key } of fields) applyCharacteristic(key);
    if (differences.some(({ field }) => !field.itemField)) next.characteristics = after;
    return { item: next, differences };
}

export function BulkItemEditDialog({ items, targets, fields, allFields, groupName, date, schemaNotice, validate, renderValue, onApply, onClose }: {
    items: FormValue[];
    targets: Target[];
    fields: BulkField[];
    allFields: BulkField[];
    groupName: string;
    date?: string;
    schemaNotice?: string;
    validate: CheckBulkItems;
    renderValue: (field: BulkField, id: string, value: unknown, parent: string | null | undefined, setValue: (value: unknown) => void, errorId?: string) => ReactNode;
    onApply: (items: FormValue[], count: number) => void;
    onClose: () => void;
}) {
    const prefix = useId();
    const summary = useRef<HTMLDivElement>(null);
    const [edits, setEdits] = useState<FieldEdit[]>([]);
    const [step, setStep] = useState<"edit" | "review">("edit");
    const [fieldErrors, setFieldErrors] = useState<Errors>({});
    const [noChanges, setNoChanges] = useState(false);
    const check = useMutation({ mutationFn: ({ proposed, changed }: {
        proposed: FormValue[]; changed: BulkItemCheckTarget[]; source: FormValue[];
    }) => validate(proposed, changed) });
    const available = fields.filter((field) => !edits.some((edit) => fieldId(field) === fieldId(edit.field)));
    const parents: FormValue = {};
    for (const { field } of edits) {
        if (!field.dependsOn) continue;
        const key = field.dependsOn;
        const parentEdit = edits.find(({ field }) => !field.itemField && field.key === key);
        const first = characteristics(targets[0].item)[key];
        parents[key] = parentEdit
            ? parentEdit.operation === "clear" ? undefined : parentEdit.value
            : targets.every(({ item }) => characteristics(item)[key] === first) ? first : undefined;
    }

    const plans = targets.map((target) => ({ index: target.index, ...planChanges(target, edits, allFields, parents) }));
    const changed = plans.filter((row) => row.differences.length > 0);
    const byIndex = new Map(changed.map(({ index, item }) => [index, item]));
    const errors = Object.entries(check.data ?? {});
    const currentCheck = check.isSuccess && check.variables.source === items;
    const focusSummary = () => requestAnimationFrame(() => summary.current?.focus());
    const inputId = (field: BulkField) => `${prefix}-${fieldId(field)}`;
    const resetFeedback = () => {
        check.reset();
        setNoChanges(false);
        setFieldErrors({});
    };
    const updateEdit = (field: BulkField, change: Partial<Pick<FieldEdit, "operation" | "value">>) => {
        resetFeedback();
        const affected = new Set([field.key]);
        if (!field.itemField) {
            while (fields.some((candidate) => candidate.dependsOn && affected.has(candidate.dependsOn) && !affected.has(candidate.key))) {
                for (const candidate of fields) if (candidate.dependsOn && affected.has(candidate.dependsOn)) affected.add(candidate.key);
            }
        }
        setEdits(edits.map((edit) => fieldId(edit.field) === fieldId(field) ? { ...edit, ...change }
            : !field.itemField && !edit.field.itemField && affected.has(edit.field.key) ? { ...edit, value: undefined } : edit));
    };
    const addField = (field: BulkField) => {
        resetFeedback();
        setEdits((current) => current.some((edit) => fieldId(edit.field) === fieldId(field)) ? current : [...current, { field, operation: "replace" }]);
        requestAnimationFrame(() => document.getElementById(inputId(field))?.focus());
    };
    const review = () => {
        const missing = Object.fromEntries(edits.flatMap(({ field, operation, value }) =>
            operation !== "clear" && !hasValue(value) ? [[fieldId(field), [field.dependsOn && !hasValue(parents[field.dependsOn])
                ? "Сначала задайте общее значение связанного поля." : "Укажите новое значение."]]] : []));
        setFieldErrors(missing);
        if (Object.keys(missing).length) {
            focusSummary();
            return;
        }
        if (!changed.length) {
            setNoChanges(true);
            focusSummary();
            return;
        }
        setStep("review");
        focusSummary();
        check.mutate({
            proposed: items.map((item, index) => byIndex.get(index) ?? item),
            source: items,
            changed: changed.map(({ index, differences }) => ({
                index,
                characteristics: differences.filter(({ field }) => !field.itemField).map(({ field }) => field.key),
            })),
        }, { onSettled: focusSummary });
    };
    const editField = (field: BulkField) => {
        setStep("edit");
        addField(field);
    };

    return <Modal open onClose={onClose} title="Массовое редактирование" size="wide" footer={<div className="flex w-full flex-wrap items-center justify-between gap-2">
        <div className="flex items-center gap-2">
            {step === "review" && <Button variant="ghost" onClick={() => { setStep("edit"); resetFeedback(); }}><ArrowLeft />Назад</Button>}
            <Button variant="ghost" onClick={onClose}>Отмена</Button>
        </div>
        {step === "edit" ? <Button disabled={!edits.length} onClick={review}>Проверить изменения<ArrowRight /></Button>
            : check.isError ? <Button onClick={review}>Повторить проверку</Button>
            : <Button pending={check.isPending} disabled={!currentCheck || errors.length > 0}
                onClick={() => currentCheck && !errors.length && onApply(check.variables.proposed, check.variables.changed.length)}>
                Применить к черновику
            </Button>}
    </div>}>
        <div className="-mt-2 text-sm text-muted-foreground">{groupName} · выбрано {targets.length}</div>
        <ol aria-label="Этапы редактирования" className="grid grid-cols-2 border-b text-sm">
            {(["edit", "review"] as const).map((stage, i) => <li key={stage} aria-current={step === stage ? "step" : undefined}
                className={cn("flex items-center gap-2 border-b-2 px-2 pb-3", step === stage ? "border-primary font-semibold text-primary" : "border-transparent text-muted-foreground")}>
                <span aria-hidden className="flex size-6 items-center justify-center rounded-full bg-muted text-xs">
                    {step === "review" && stage === "edit" ? <Check className="size-3.5" /> : i + 1}
                </span>
                {stage === "edit" ? "Изменения" : "Проверка"}
            </li>)}
        </ol>
        <div className="max-h-[55vh] min-w-0 overflow-auto pr-1">
            {step === "edit" ? <div className="flex flex-col gap-3">
                {(Object.keys(fieldErrors).length > 0 || noChanges) && <div ref={summary} tabIndex={-1} role="alert" className="border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-900">
                    {noChanges ? "Выбранные операции не меняют ни одного предмета. Укажите другое значение или действие."
                        : "Проверьте значения в отмеченных полях."}
                </div>}
                {edits.map(({ field, operation, value }) => {
                    const key = fieldId(field);
                    const parent = field.dependsOn ? (typeof parents[field.dependsOn] === "string" ? parents[field.dependsOn] as string : null) : undefined;
                    const errorId = fieldErrors[key] ? `${inputId(field)}-error` : undefined;
                    return <section key={key} className={cn("border p-3", fieldErrors[key] && "border-red-300 bg-red-50/30")}>
                        <div className="mb-2 flex items-center justify-between gap-3">
                            <h3 className="text-sm font-semibold">{field.title}{field.unit ? `, ${field.unit}` : ""}</h3>
                            <Button size="icon" variant="ghost" aria-label={`Убрать поле «${field.title}»`} onClick={() => {
                                setEdits(edits.filter((edit) => fieldId(edit.field) !== key));
                                resetFeedback();
                            }}><Trash2 /></Button>
                        </div>
                        <div className="grid gap-3 sm:grid-cols-[minmax(0,1fr)_minmax(0,1.5fr)]">
                            <div>
                                <label className="mb-1 block text-xs text-muted-foreground" htmlFor={`${inputId(field)}-operation`}>Действие</label>
                                <SelectField id={`${inputId(field)}-operation`} aria-label={`Действие — ${field.title}`} value={operation}
                                    onChange={(operation) => updateEdit(field, { operation: operation as Operation })}>
                                    {Object.entries(operationLabels).filter(([option]) => option !== "clear" || (!field.required && !field.itemField))
                                        .map(([option, label]) => <option key={option} value={option}>{label}</option>)}
                                </SelectField>
                            </div>
                            {operation !== "clear" && <div>
                                <label className="mb-1 block text-xs text-muted-foreground" htmlFor={inputId(field)}>Новое значение<span aria-hidden> *</span><span className="sr-only"> — {field.title}</span></label>
                                {renderValue(field, inputId(field), value, parent, (value) => updateEdit(field, { value }), errorId)}
                                {parent === null && <p className="mt-1 text-xs text-muted-foreground">Задайте значение связанного поля для выбранных предметов.</p>}
                            </div>}
                        </div>
                        {errorId && <p id={errorId} className="mt-2 text-sm text-destructive">{fieldErrors[key].join(" ")}</p>}
                    </section>;
                })}
                {available.length > 0 && <div className={cn("flex items-center gap-3", !edits.length && "border border-dashed bg-muted/35 p-4")}>
                    <Plus aria-hidden className="size-4 shrink-0 text-primary" />
                    <SelectField aria-label="Добавить поле" className="sm:!w-72" value="" showSearch
                        onChange={(key) => { const field = available.find((field) => fieldId(field) === key); if (field) addField(field); }}>
                        <option value="">Добавить поле</option>
                        {available.map((field) => <option key={fieldId(field)} value={fieldId(field)}>{field.title}</option>)}
                    </SelectField>
                </div>}
                {!edits.length && <p className="text-sm text-muted-foreground">Добавьте поля, которые хотите изменить у выбранных предметов.</p>}
                {schemaNotice && <p className="text-sm text-muted-foreground">{schemaNotice}</p>}
            </div> : <div className="flex flex-col gap-3">
                <div ref={summary} tabIndex={-1} role={errors.length ? "alert" : "status"} className={cn("border px-4 py-3", errors.length ? "border-red-200 bg-red-50" : "border-blue-200 bg-blue-50/60")}>
                    <div className="flex items-center gap-2 font-semibold"><ListChecks className="size-4" aria-hidden />
                        {check.isError ? "Проверка не завершена" : errors.length ? "Нужно исправить данные" : `Изменится ${changed.length} из ${targets.length}`}
                    </div>
                    <p className="mt-1 text-sm text-muted-foreground">{check.isError ? "Повторите проверку, чтобы применить изменения." : check.isPending ? "Проверяем изменённые предметы…"
                        : errors.length ? "Заполните обязательные поля и исправьте ошибки перед применением."
                            : "После применения сохраните заявление."}</p>
                </div>
                <ErrorBanner error={check.error} />
                {check.isSuccess && !currentCheck && <p role="alert" className="text-sm text-destructive">Предметы изменились. Вернитесь назад и повторите проверку.</p>}
                {errors.length > 0 && <ul aria-label="Ошибки проверки" className="divide-y border">
                    {errors.map(([path, messages]) => {
                        const match = /^items\[(\d+)\](?:\.(.+))?$/.exec(path);
                        const field = fields.find((field) => fieldId(field) === match?.[2]);
                        return <li key={path} className="flex items-start justify-between gap-2 px-3 py-2 text-sm">
                            <span><strong>Предмет № {Number(match?.[1]) + 1}.</strong> {messages.join(" ")}</span>
                            {field && <Button size="sm" variant="link" onClick={() => editField(field)}>Исправить {field.title.toLocaleLowerCase("ru")}</Button>}
                        </li>;
                    })}
                </ul>}
                <div className="max-h-72 overflow-auto border">
                    <table aria-label="Предпросмотр изменений" className="w-full border-separate border-spacing-0 text-left text-sm">
                        <thead className="sticky top-0 bg-zinc-100 text-xs font-medium text-muted-foreground">
                            <tr>{["Предмет", "Поле", "Было", "Станет"].map((label) => <th scope="col" key={label} className="border-b px-3 py-2">{label}</th>)}</tr>
                        </thead>
                        <tbody>{changed.flatMap(({ index, differences }) => differences.map(({ field, before, after }) => <tr key={`${index}/${fieldId(field)}`}>
                            <th scope="row" className="whitespace-nowrap border-b px-3 py-2 font-medium">№ {index + 1}</th>
                            <td className="border-b px-3 py-2">{field.title}</td>
                            <td className="border-b px-3 py-2 text-muted-foreground"><PreviewValue field={field} value={before} date={date} /></td>
                            <td className="border-b bg-emerald-50/65 px-3 py-2 font-medium"><PreviewValue field={field} value={after} date={date} /></td>
                        </tr>))}</tbody>
                    </table>
                </div>
            </div>}
        </div>
    </Modal>;
}

function PreviewValue({ field, value, date }: { field: BulkField; value: unknown; date?: string }) {
    const entries = useEntries(hasValue(value) ? field.dictionaryCode ?? undefined : undefined, date ?? today()).data ?? [];
    const party = useParty(field.widget === "party" && typeof value === "number" ? value : undefined);
    if (!hasValue(value)) return "—";
    if (field.dictionaryCode) return (Array.isArray(value) ? value : [value]).map((code) => entries.find((entry) => entry.code === code)?.name ?? String(code)).join(", ");
    if (typeof value === "boolean") return value ? "Да" : "Нет";
    if (typeof value === "number") {
        if (field.widget === "party") return party.data?.displayName ?? `№ ${value}`;
        return field.key === "cost" && field.itemField ? formatMoney(value) : formatNumber(value);
    }
    if (field.widget === "date" && typeof value === "string") return formatDate(value);
    if (typeof value === "object" && value && "amount" in value && typeof value.amount === "number" && "currency" in value) {
        return `${formatMoney(value.amount)} ${value.currency ?? ""}`;
    }
    return String(value);
}
