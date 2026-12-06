import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Lock, Plus, X } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { DictionaryDto as Dictionary, DictionaryField, DictionaryFieldInput, DictionaryFieldType, EntryDto as DictionaryEntry } from "@/api/generated/model";
import { useDictionaryEntryUsage, useDictionaryList, useDictionaryUsage } from "@/api/generated/reference-data/reference-data";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { formatDate, today } from "@/lib/format";
import { Note } from "@/components/common/detail-ui";
import { isActiveOn, plural, useDictionaryMutations, useEntries, useEntryMutations } from "./api";

export const fieldTypeLabels: Record<DictionaryFieldType, string> = { Text: "Текст", Number: "Число", Date: "Дата", Dictionary: "Из справочника" };

/** A form's errors that belong to no field of it go to the banner. */
const bannerError = (error: unknown, fields: Record<string, string[]>) => (error instanceof ApiError && Object.keys(fields).length > 0 ? null : error);

type FieldRow = DictionaryFieldInput & { id: number };

let nextRow = 1;
const rows = (fields: DictionaryField[]): FieldRow[] => fields.map((f) => ({ ...f, id: nextRow++ }));

/**
 * Design R4NewDictModal «Дополнительные поля»: a row per field with its name, type and whether it is required; a field
 * of the type «Из справочника» names the dictionary it takes its values from.
 */
function FieldsEditor({ value, onChange, self, errors }: { value: FieldRow[]; onChange: (rows: FieldRow[]) => void; self?: string; errors: Record<string, string[]> }) {
    const dictionaries = useDictionaryList().data ?? [];
    const set = (id: number, patch: Partial<FieldRow>) => onChange(value.map((r) => (r.id === id ? { ...r, ...patch } : r)));
    return (
        <div className="flex flex-col gap-2">
            <span className="text-sm font-medium">Дополнительные поля</span>
            {value.length > 0 && (
                <div className="grid grid-cols-[minmax(0,1fr)_150px_80px_24px] items-center gap-x-2 gap-y-1.5">
                    <span className="text-xs text-muted-foreground">Название поля</span>
                    <span className="text-xs text-muted-foreground">Тип</span>
                    <span className="text-xs text-muted-foreground">Обязательное</span>
                    <span />
                    {value.map((r, i) => (
                        <React.Fragment key={r.id}>
                            <Input aria-label={`Название поля ${i + 1}`} value={r.name} onChange={(e) => set(r.id, { name: e.target.value })} aria-invalid={!!errors[`fields[${i}].name`]} />
                            <SelectField aria-label={`Тип поля ${i + 1}`} value={r.type} onChange={(selection) => set(r.id, { type: selection as DictionaryFieldType })}>
                                {(Object.keys(fieldTypeLabels) as DictionaryFieldType[]).map((t) => (
                                    <option key={t} value={t}>
                                        {fieldTypeLabels[t]}
                                    </option>
                                ))}
                            </SelectField>
                            <span className="flex justify-center">
                                <Checkbox aria-label={`Обязательное поле ${i + 1}`} checked={r.required} onCheckedChange={(c) => set(r.id, { required: c === true })} />
                            </span>
                            <button type="button" aria-label={`Удалить поле ${i + 1}`} className="flex size-6 items-center justify-center text-muted-foreground hover:bg-zinc-100" onClick={() => onChange(value.filter((x) => x.id !== r.id))}>
                                <X className="size-3.5" aria-hidden />
                            </button>
                            {r.type === "Dictionary" && (
                                <SelectField
                                    aria-label={`Справочник поля ${i + 1}`}
                                    className="col-span-2"
                                    dense
                                    value={r.dictionaryCode ?? ""}
                                    onChange={(selection) => set(r.id, { dictionaryCode: selection || null })}
                                    aria-invalid={!!errors[`fields[${i}].dictionaryCode`]}
                                >
                                    <option value="">Выберите справочник…</option>
                                    {dictionaries
                                        .filter((d) => d.code !== self && !d.isArchived)
                                        .map((d) => (
                                            <option key={d.code} value={d.code}>
                                                {d.name}
                                            </option>
                                        ))}
                                </SelectField>
                            )}
                            {r.type === "Dictionary" && <span className="col-span-2" />}
                            {[errors[`fields[${i}].name`], errors[`fields[${i}].dictionaryCode`]].filter(Boolean).map((m, k) => (
                                <p key={k} role="alert" className="col-span-4 text-xs text-destructive">
                                    {m!.join(" ")}
                                </p>
                            ))}
                        </React.Fragment>
                    ))}
                </div>
            )}
            {errors.fields && (
                <p role="alert" className="text-xs text-destructive">
                    {errors.fields.join(" ")}
                </p>
            )}
            <button
                type="button"
                className="flex items-center gap-1 self-start py-1.5 text-[13px] font-medium"
                onClick={() => onChange([...value, { id: nextRow++, key: null, name: "", type: "Text", dictionaryCode: null, required: false }])}
            >
                <Plus className="size-3.5" aria-hidden />
                Добавить поле
            </button>
        </div>
    );
}

const toInput = (rows: FieldRow[]): DictionaryFieldInput[] =>
    rows.map((r) => ({ key: r.key, name: r.name, type: r.type, dictionaryCode: r.type === "Dictionary" ? r.dictionaryCode : null, required: r.required }));

/** Design R4NewDictModal «Новый справочник»: code, name, whether entries form a tree, the fields beyond code and name. */
export function NewDictionaryModal({ open, onClose }: { open: boolean; onClose: () => void }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { create } = useDictionaryMutations();
    const [form, setForm] = React.useState({ code: "", name: "", isHierarchical: false });
    const [fields, setFields] = React.useState<FieldRow[]>([]);
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: "", isHierarchical: false });
            setFields([]);
            create.reset();
        }
    }, [open]);

    const submit = () =>
        create.mutate(
            { data: { ...form, fields: toInput(fields) } },
            {
                onSuccess: (d) => {
                    toast.success(`Справочник «${d.name}» создан`);
                    onClose();
                    void navigate({ to: "/reference/dictionaries/$code", params: { code: d.code }, search: {} as never });
                },
            },
        );

    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            size="card"
            title="Новый справочник"
            description="У каждой записи есть код, название и срок действия. Дополнительные поля — по желанию."
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={create.isPending} disabled={!form.code.trim() || !form.name.trim()}>
                        Создать справочник
                    </Button>
                </>
            }
        >
            <ErrorBanner error={bannerError(create.error, errors)} />
            <div className="grid grid-cols-[200px_minmax(0,1fr)] gap-3.5">
                <Field label="Код" htmlFor="dict-code" error={errors.code}>
                    <Input id="dict-code" className="font-mono text-xs" placeholder="leasing-purposes" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} autoFocus />
                </Field>
                <Field label="Название" htmlFor="dict-name" error={errors.name}>
                    <Input id="dict-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                </Field>
            </div>
            <label className="flex items-center gap-2.5 text-[13px]">
                <Checkbox checked={form.isHierarchical} onCheckedChange={(c) => setForm({ ...form, isHierarchical: c === true })} />
                Записи образуют дерево (у записи может быть родитель)
            </label>
            <FieldsEditor value={fields} onChange={setFields} errors={errors} />
        </EditDrawer>
    );
}

/**
 * Design R4 «Переименовать»: the name and description of a user dictionary (the code stays: characteristics and
 * formulas refer to it) and the fields of its entries; a system dictionary changes only its fields.
 */
export function EditDictionaryModal({ dictionary, open, onClose }: { dictionary: Dictionary; open: boolean; onClose: () => void }) {
    const toast = useToast();
    const { update } = useDictionaryMutations();
    const [form, setForm] = React.useState({ name: dictionary.name, description: dictionary.description ?? "" });
    const [fields, setFields] = React.useState<FieldRow[]>([]);
    const errors = update.error instanceof ApiError ? update.error.fieldErrors : {};
    const renamed = form.name.trim() !== dictionary.name;

    React.useEffect(() => {
        if (open) {
            setForm({ name: dictionary.name, description: dictionary.description ?? "" });
            setFields(rows(dictionary.fields));
            update.reset();
        }
    }, [open]);

    const submit = () =>
        update.mutate(
            { code: dictionary.code, data: { name: form.name, description: form.description.trim() || null, fields: toInput(fields) } },
            { onSuccess: (d) => (toast.success(`Справочник «${d.name}» сохранён`), onClose()) },
        );

    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            size="card"
            title={dictionary.isSystem ? "Поля справочника" : "Переименовать справочник"}
            description={dictionary.isSystem ? `«${dictionary.name}» системный: название и код не меняются` : undefined}
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={update.isPending} disabled={!form.name.trim()}>
                        Сохранить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={bannerError(update.error, errors)} />
            {!dictionary.isSystem && (
                <>
                    <div className="grid grid-cols-[200px_minmax(0,1fr)] gap-3.5">
                        <Field label="Код" hint="Не меняется: по нему справочник связан с характеристиками и формулами">
                            <div className="flex h-9 items-center gap-2 border bg-zinc-50 px-3 font-mono text-xs text-zinc-600">
                                <Lock className="size-3.5 text-zinc-400" aria-hidden />
                                {dictionary.code}
                            </div>
                        </Field>
                        <Field label="Название" htmlFor="dict-rename" error={errors.name} hint={renamed ? `Было: «${dictionary.name}»` : undefined}>
                            <Input id="dict-rename" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus />
                        </Field>
                    </div>
                    <Field label="Описание" htmlFor="dict-description" error={errors.description}>
                        <Textarea id="dict-description" rows={2} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} />
                    </Field>
                </>
            )}
            <FieldsEditor value={fields} onChange={setFields} self={dictionary.code} errors={errors} />
            {dictionary.fields.some((f) => !fields.some((r) => r.key === f.key)) && <Note>Убранное поле пропадёт из таблицы и формы записи; его значения в записях сохранятся.</Note>}
        </EditDrawer>
    );
}

/** «Где используется»: the characteristics on the dictionary and the products whose formulas read it. */
export function DictionaryUsageModal({ dictionary, open, onClose }: { dictionary: Dictionary; open: boolean; onClose: () => void }) {
    const usage = useDictionaryUsage(dictionary.code, { query: { enabled: open } });
    const data = usage.data;
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title="Где используется"
            description={`Справочник «${dictionary.name}»`}
            footer={
                <Button type="button" variant="outline" onClick={onClose}>
                    Закрыть
                </Button>
            }
        >
            <ErrorBanner error={usage.error} />
            {!data ? (
                <Skeleton className="h-10" />
            ) : data.characteristics.length + data.products.length === 0 ? (
                <p className="text-[13px] text-muted-foreground">Нигде: ни в характеристиках, ни в формулах продуктов.</p>
            ) : (
                <div className="divide-y border text-[13px]">
                    {data.characteristics.map((c) => (
                        <Link key={`c${c.id}`} to="/catalog/characteristics" search={{ q: c.code, archived: c.isArchived || undefined }} className="flex justify-between gap-3 px-3 py-2.5 hover:bg-zinc-50">
                            <span>
                                Характеристика «{c.name}»{c.isArchived && <span className="text-muted-foreground"> · в архиве</span>}
                            </span>
                            <span className="text-right text-muted-foreground">{c.assetTypes.length > 0 ? `виды: ${c.assetTypes.join(", ")}` : "не входит в виды имущества"}</span>
                        </Link>
                    ))}
                    {data.products.map((p) => (
                        <Link key={`p${p.productId}`} to="/catalog/products/$productId" params={{ productId: String(p.productId) }} className="flex justify-between gap-3 px-3 py-2.5 hover:bg-zinc-50">
                            <span>Формулы продукта «{p.name}»</span>
                            <span className="text-muted-foreground">
                                {p.versions.length > 1 ? "версии" : "версия"} {p.versions.join(", ")}
                            </span>
                        </Link>
                    ))}
                </div>
            )}
        </EditDrawer>
    );
}

/** Deleting cannot be undone, so the code is typed to confirm it. */
export function DeleteDictionaryModal({ dictionary, entryCount, open, onClose }: { dictionary: Dictionary; entryCount: number; open: boolean; onClose: () => void }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { remove } = useDictionaryMutations();
    const [typed, setTyped] = React.useState("");
    const confirmed = typed.trim() === dictionary.code;

    React.useEffect(() => {
        setTyped("");
        remove.reset();
    }, [open]);

    const submit = () => {
        if (!confirmed) return;
        remove.mutate(
            { code: dictionary.code },
            {
                onSuccess: () => {
                    toast.success(`Справочник «${dictionary.name}» удалён`);
                    onClose();
                    void navigate({ to: "/reference/dictionaries", search: {} as never });
                },
            },
        );
    };

    return (
        <Modal
            open={open}
            onClose={onClose}
            size="confirm"
            title={`Удалить справочник «${dictionary.name}»?`}
            description={`Он нигде не используется. Вместе с ним удалятся записи (${entryCount}). Восстановить справочник будет нельзя.`}
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" variant="destructive" disabled={!confirmed} pending={remove.isPending}>
                        Удалить справочник
                    </Button>
                </>
            }
        >
            <ErrorBanner error={remove.error} />
            <Field
                label={
                    <span className="font-normal text-zinc-700">
                        Чтобы подтвердить, введите код <b className="font-mono font-medium">{dictionary.code}</b>
                    </span>
                }
                htmlFor="dict-confirm"
            >
                <Input id="dict-confirm" className="font-mono" autoComplete="off" value={typed} onChange={(e) => setTyped(e.target.value)} autoFocus />
            </Field>
        </Modal>
    );
}

/** The value of a field «Из справочника»: the entries of that dictionary in force today. */
function EntrySelect({ id, code, value, onChange }: { id: string; code: string; value: string; onChange: (v: string) => void }) {
    const entries = useEntries(code, today());
    return (
        <SelectField id={id} value={value} onChange={(selection) => onChange(selection)}>
            <option value="">—</option>
            {(entries.data ?? []).map((e) => (
                <option key={e.id} value={e.code}>
                    {e.name}
                </option>
            ))}
            {value && entries.data && !entries.data.some((e) => e.code === value) && <option value={value}>{value}</option>}
        </SelectField>
    );
}

const contracts = (n: number) => `${n} ${plural(n, "договоре", "договорах", "договорах")}`;

/**
 * Design R4EntryModal: an entry with its code (it does not change), name, the dictionary's fields, the start of its
 * period and synonyms to find it by; how many open contracts hold it; «В архив» ends its period today, the documents
 * that hold it keep it.
 */
export function EntryModal({
    dictionary,
    entry,
    entries,
    open,
    onClose,
}: {
    dictionary: Dictionary;
    /** None for a new entry. */
    entry: DictionaryEntry | null;
    entries: DictionaryEntry[];
    open: boolean;
    onClose: () => void;
}) {
    const toast = useToast();
    const { create, update, close, reopen } = useEntryMutations();
    const isNew = entry === null;
    const save = isNew ? create : update;
    const usage = useDictionaryEntryUsage(dictionary.code, entry?.id ?? 0, { query: { enabled: open && !!entry } });
    const empty = () => ({
        code: entry?.code ?? "",
        name: entry?.name ?? "",
        validFrom: entry?.validFrom ?? today(),
        parentId: entry?.parentId ? String(entry.parentId) : "",
        value: entry?.value ?? (null as number | null),
        synonyms: entry?.synonyms ?? "",
        attributes: { ...(entry?.attributes ?? {}) } as Record<string, string>,
    });
    const [form, setForm] = React.useState(empty);
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const active = entry ? isActiveOn(entry, today()) || entry.validFrom > today() : true;
    const coefficient = entries.some((e) => e.value !== null) || dictionary.fields.length === 0;

    React.useEffect(() => {
        if (open) {
            setForm(empty());
            create.reset();
            update.reset();
            close.reset();
            reopen.reset();
        }
    }, [open, entry?.id]);

    const attr = (key: string, v: string) => setForm({ ...form, attributes: { ...form.attributes, [key]: v } });
    const done = (message: string) => ({ onSuccess: () => (toast.success(message), onClose()) });
    const submit = () => {
        const attributes: Record<string, string> = Object.fromEntries(dictionary.fields.map((f) => [f.key, form.attributes[f.key] ?? ""]));
        if (isNew) {
            const order = Math.max(0, ...entries.map((e) => e.sortOrder)) + 10;
            create.mutate(
                {
                    code: dictionary.code,
                    data: {
                        code: form.code,
                        name: form.name,
                        sortOrder: order,
                        validFrom: form.validFrom,
                        validTo: null,
                        parentId: form.parentId ? Number(form.parentId) : null,
                        value: form.value,
                        attributes,
                        synonyms: form.synonyms,
                    },
                },
                done(`Запись «${form.name}» добавлена`),
            );
        } else {
            update.mutate(
                { code: dictionary.code, id: entry.id, data: { name: form.name, sortOrder: entry.sortOrder, value: form.value, attributes, synonyms: form.synonyms, validFrom: form.validFrom } },
                done(`Запись «${form.name}» сохранена`),
            );
        }
    };

    const archive = () => {
        if (!entry) return;
        if (active) close.mutate({ code: dictionary.code, id: entry.id, data: { validTo: today() } }, done(`«${entry.name}» в архиве`));
        else reopen.mutate({ code: dictionary.code, id: entry.id }, done(`«${entry.name}» снова действует`));
    };

    const parents = entries.filter((e) => e.id !== entry?.id && isActiveOn(e, today()));
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title={isNew ? "Новая запись" : entry.name}
            description={
                <>
                    {dictionary.name}
                    {!isNew && (
                        <>
                            {" "}
                            · запись <span className="font-mono text-xs">{entry.code}</span>
                        </>
                    )}
                </>
            }
            onSubmit={submit}
            footer={
                <>
                    {!isNew && (
                        <Button type="button" variant="outline" className="mr-auto" pending={close.isPending || reopen.isPending} onClick={archive}>
                            {active ? "В архив" : "Вернуть из архива"}
                        </Button>
                    )}
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={save.isPending} disabled={!form.code.trim() || !form.name.trim() || !form.validFrom}>
                        {isNew ? "Добавить" : "Сохранить"}
                    </Button>
                </>
            }
        >
            <ErrorBanner error={bannerError(save.error, errors) ?? close.error ?? reopen.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Код" htmlFor="entry-code" error={errors.code}>
                    <Input
                        id="entry-code"
                        className="font-mono text-xs read-only:bg-zinc-50"
                        readOnly={!isNew}
                        value={form.code}
                        onChange={(e) => setForm({ ...form, code: e.target.value })}
                        autoFocus={isNew}
                    />
                </Field>
                <Field label="Название" htmlFor="entry-name" error={errors.name}>
                    <Input id="entry-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus={!isNew} />
                </Field>
                {dictionary.fields.map((f) => {
                    const id = `entry-field-${f.key}`;
                    const v = form.attributes[f.key] ?? "";
                    return (
                        <Field key={f.key} label={f.required ? f.name : `${f.name}`} htmlFor={id} error={errors[`attributes.${f.key}`]}>
                            {f.type === "Dictionary" ? (
                                <EntrySelect id={id} code={f.dictionaryCode!} value={v} onChange={(x) => attr(f.key, x)} />
                            ) : f.type === "Date" ? (
                                <DateInput id={id} value={v || null} onValueChange={(x) => attr(f.key, x ?? "")} />
                            ) : (
                                <Input id={id} inputMode={f.type === "Number" ? "decimal" : undefined} value={v} onChange={(e) => attr(f.key, e.target.value)} />
                            )}
                        </Field>
                    );
                })}
                <Field label="Действует с" htmlFor="entry-from" error={errors.validFrom}>
                    <DateInput id="entry-from" value={form.validFrom} onValueChange={(v) => setForm({ ...form, validFrom: v ?? "" })} />
                </Field>
                {dictionary.isHierarchical && (
                    <Field label="Родитель" htmlFor="entry-parent" error={errors.parentId}>
                        <SelectField id="entry-parent" value={form.parentId} disabled={!isNew} onChange={(selection) => setForm({ ...form, parentId: selection })}>
                            <option value="">Без родителя</option>
                            {parents.map((e) => (
                                <option key={e.id} value={e.id}>
                                    {e.name}
                                </option>
                            ))}
                        </SelectField>
                    </Field>
                )}
                {coefficient && (
                    <Field label="Коэффициент" htmlFor="entry-value" error={errors.value} hint="Для формул: lookup('код_справочника', код_записи)">
                        <NumberInput id="entry-value" className="text-left" value={form.value} onValueChange={(v) => setForm({ ...form, value: v })} />
                    </Field>
                )}
                <Field label="Синонимы для поиска" htmlFor="entry-synonyms" error={errors.synonyms} className="col-span-2">
                    <Input id="entry-synonyms" placeholder="Через запятую" value={form.synonyms} onChange={(e) => setForm({ ...form, synonyms: e.target.value })} />
                </Field>
            </div>
            {!isNew && (
                <div className="flex items-center justify-between bg-zinc-100 px-3.5 py-3 text-[13px]">
                    {usage.data ? (
                        <span>{usage.data.contracts > 0 ? `Используется в ${contracts(usage.data.contracts)}` : "В действующих договорах не используется"}</span>
                    ) : (
                        <Skeleton className="h-4 w-48" />
                    )}
                    {entry.validTo && <span className="text-muted-foreground">В архиве с {formatDate(entry.validTo)}</span>}
                </div>
            )}
        </EditDrawer>
    );
}
