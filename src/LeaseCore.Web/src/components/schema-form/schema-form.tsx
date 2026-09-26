import * as React from "react";
import { Plus, Trash2 } from "lucide-react";
import type { FormField, FormSchema, JsonSchema } from "@/api/types";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { DateInput } from "@/components/common/date-input";
import { NumberInput } from "@/components/common/number-input";
import { useEntries } from "@/features/reference/api";
import { formatNumber, today } from "@/lib/format";

// PRD-5 renderer: builds the application form from the product version's form schema (JSON Schema + UI metadata)
// without hard-coded fields. Server rules are not duplicated here; their errors come back keyed by path.

type Json = Record<string, unknown>;
export type FormValue = Json;

const enumLabels: Record<string, string> = {
    Annuity: "Аннуитетный",
    Differentiated: "Дифференцированный",
    Seasonal: "Сезонный",
    Guarantor: "Поручитель",
    CoLessee: "Солизингополучатель",
    Agent: "Агент",
};

function property(schema: JsonSchema | undefined, ...path: string[]): JsonSchema | undefined {
    let node = schema;
    for (const key of path) node = node?.properties?.[key];
    return node;
}

function rangeHint(schema: JsonSchema | undefined): string | undefined {
    if (schema?.minimum === undefined && schema?.maximum === undefined) return undefined;
    return `${schema.minimum !== undefined ? formatNumber(schema.minimum) : "…"}–${schema.maximum !== undefined ? formatNumber(schema.maximum) : "…"}`;
}

function FieldShell({ field, id, children, error }: { field: FormField; id: string; children: React.ReactNode; error?: string[] }) {
    if (field.widget === "checkbox") {
        return (
            <div className="flex flex-col gap-1.5 pt-6">
                {children}
                {error && <p className="text-xs text-destructive">{error.join(" ")}</p>}
            </div>
        );
    }
    return (
        <div className="flex flex-col gap-1.5">
            <Label htmlFor={id} className="text-[13px]">
                {field.title}
                {field.unit ? `, ${field.unit}` : ""}
                {field.required && <span className="text-destructive"> *</span>}
            </Label>
            {children}
            {field.hint && !error && <p className="text-xs text-muted-foreground">{field.hint}</p>}
            {error && <p className="text-xs text-destructive">{error.join(" ")}</p>}
        </div>
    );
}

function DictionarySelect({ id, code, value, onChange, disabled }: { id: string; code: string; value: unknown; onChange: (v: unknown) => void; disabled?: boolean }) {
    const entries = useEntries(code, today());
    return (
        <NativeSelect id={id} value={typeof value === "string" ? value : ""} disabled={disabled} onChange={(e) => onChange(e.target.value || undefined)}>
            <option value="">Выберите</option>
            {(entries.data ?? []).map((e) => (
                <option key={e.code} value={e.code}>
                    {e.name}
                </option>
            ))}
        </NativeSelect>
    );
}

function DictionaryChecks({ code, value, onChange, disabled }: { code: string; value: unknown; onChange: (v: unknown) => void; disabled?: boolean }) {
    const entries = useEntries(code, today());
    const selected = Array.isArray(value) ? (value as string[]) : [];
    return (
        <div className="flex flex-wrap gap-4 pt-1">
            {(entries.data ?? []).map((e) => (
                <label key={e.code} className="flex items-center gap-2 text-sm">
                    <Checkbox
                        disabled={disabled}
                        checked={selected.includes(e.code)}
                        onCheckedChange={(v) => onChange(v === true ? [...selected, e.code] : selected.filter((c) => c !== e.code))}
                    />
                    {e.name}
                </label>
            ))}
        </div>
    );
}

/** One field by its widget. */
function Widget({
    field,
    schema,
    id,
    value,
    onChange,
    disabled,
}: {
    field: FormField;
    schema?: JsonSchema;
    id: string;
    value: unknown;
    onChange: (v: unknown) => void;
    disabled?: boolean;
}) {
    switch (field.widget) {
        case "integer":
        case "decimal":
            return (
                <NumberInput
                    id={id}
                    disabled={disabled}
                    placeholder={rangeHint(schema)}
                    value={typeof value === "number" ? value : null}
                    onValueChange={(v) => onChange(v ?? undefined)}
                />
            );
        case "money": {
            const amount = typeof value === "number" ? value : typeof value === "object" && value ? ((value as Json).amount as number) : null;
            return <NumberInput id={id} disabled={disabled} value={amount} onValueChange={(v) => onChange(v ?? undefined)} />;
        }
        case "checkbox":
            return (
                <label className="flex h-9 items-center gap-2 text-sm">
                    <Checkbox id={id} disabled={disabled} checked={value === true} onCheckedChange={(v) => onChange(v === true)} />
                    {field.title}
                </label>
            );
        case "date":
            return <DateInput id={id} disabled={disabled} className="w-full" value={typeof value === "string" ? value : null} onValueChange={(v) => onChange(v ?? undefined)} />;
        case "select":
            if (field.dictionaryCode) {
                return <DictionarySelect id={id} code={field.dictionaryCode} value={value} onChange={onChange} disabled={disabled} />;
            }
            return (
                <NativeSelect id={id} disabled={disabled} value={typeof value === "string" ? value : ""} onChange={(e) => onChange(e.target.value || undefined)}>
                    <option value="">Выберите</option>
                    {(schema?.enum ?? []).map((option) => (
                        <option key={String(option)} value={String(option)}>
                            {enumLabels[String(option)] ?? String(option)}
                        </option>
                    ))}
                </NativeSelect>
            );
        case "multiselect":
            return field.dictionaryCode ? <DictionaryChecks code={field.dictionaryCode} value={value} onChange={onChange} disabled={disabled} /> : null;
        case "party":
            // The party picker comes with applications (day 6); the preview shows where it goes.
            return <Input id={id} disabled placeholder="Найти лицо по УНП или названию" />;
        case "file":
            return <Input id={id} disabled placeholder="Файлы загружаются в заявлении" />;
        default:
            return <Input id={id} disabled={disabled} value={typeof value === "string" ? value : ""} onChange={(e) => onChange(e.target.value || undefined)} />;
    }
}

function Grid({ children }: { children: React.ReactNode }) {
    return <div className="grid grid-cols-3 gap-x-4 gap-y-3">{children}</div>;
}

/** Characteristic fields grouped by their schema group, in schema order. */
function CharacteristicFields({
    fields,
    schema,
    idPrefix,
    value,
    onChange,
    disabled,
    errors,
    errorPrefix,
}: {
    fields: FormField[];
    schema?: JsonSchema;
    idPrefix: string;
    value: Json;
    onChange: (v: Json) => void;
    disabled?: boolean;
    errors?: Record<string, string[]>;
    errorPrefix: string;
}) {
    const groups = new Map<string, FormField[]>();
    for (const f of fields) groups.set(f.group ?? "", [...(groups.get(f.group ?? "") ?? []), f]);
    return (
        <>
            {[...groups.entries()].map(([group, list]) => (
                <div key={group} className="flex flex-col gap-2">
                    {group && <div className="text-xs font-medium text-muted-foreground">{group}</div>}
                    <Grid>
                        {list.map((f) => (
                            <FieldShell key={f.key} field={f} id={`${idPrefix}-${f.key}`} error={errors?.[`${errorPrefix}.${f.key}`]}>
                                <Widget
                                    field={f}
                                    schema={schema?.properties?.[f.key]}
                                    id={`${idPrefix}-${f.key}`}
                                    value={value[f.key]}
                                    disabled={disabled}
                                    onChange={(v) => onChange({ ...value, [f.key]: v })}
                                />
                            </FieldShell>
                        ))}
                    </Grid>
                </div>
            ))}
        </>
    );
}

export function SchemaForm({
    schema,
    value: controlled,
    onChange,
    errors,
    disabled,
}: {
    schema: FormSchema;
    value?: FormValue;
    onChange?: (value: FormValue) => void;
    errors?: Record<string, string[]>;
    disabled?: boolean;
}) {
    const [local, setLocal] = React.useState<FormValue>({});
    const value = controlled ?? local;
    const set = (key: string, v: unknown) => {
        const next = { ...value, [key]: v };
        if (onChange) onChange(next);
        else setLocal(next);
    };
    const root = schema.jsonSchema;

    return (
        <div className="flex flex-col gap-4">
            {[...schema.ui.sections]
                .sort((a, b) => a.order - b.order)
                .map((section) => {
                    const sectionValue = (value[section.key] ?? (section.key === "items" || section.key === "participants" || section.key === "files" ? [] : {})) as Json | Json[];
                    return (
                        <section key={section.key} aria-label={section.title} className="flex flex-col gap-3 rounded-lg border p-4">
                            <h3 className="text-sm font-semibold">
                                {section.title}
                                {section.required && <span className="text-destructive"> *</span>}
                            </h3>
                            {errors?.[section.key] && <p className="text-xs text-destructive">{errors[section.key].join(" ")}</p>}
                            {section.key === "items" ? (
                                <ItemsSection
                                    schema={schema}
                                    items={sectionValue as Json[]}
                                    onChange={(items) => set("items", items)}
                                    disabled={disabled}
                                    errors={errors}
                                />
                            ) : section.key === "participants" || section.key === "files" ? (
                                <ListSection
                                    fields={section.fields}
                                    schema={property(root, section.key)?.items}
                                    idPrefix={section.key}
                                    items={sectionValue as Json[]}
                                    onChange={(items) => set(section.key, items)}
                                    disabled={disabled || section.key === "files"}
                                    addLabel={section.key === "files" ? "Добавить файл" : "Добавить участника"}
                                />
                            ) : section.key === "extra" ? (
                                <CharacteristicFields
                                    fields={section.fields}
                                    schema={property(root, "extra")}
                                    idPrefix="extra"
                                    value={sectionValue as Json}
                                    onChange={(v) => set("extra", v)}
                                    disabled={disabled}
                                    errors={errors}
                                    errorPrefix="extra"
                                />
                            ) : (
                                <Grid>
                                    {section.fields.map((f) => (
                                        <FieldShell key={f.key} field={f} id={`${section.key}-${f.key}`} error={errors?.[`${section.key}.${f.key}`]}>
                                            <Widget
                                                field={f}
                                                schema={property(root, section.key, f.key)}
                                                id={`${section.key}-${f.key}`}
                                                value={(sectionValue as Json)[f.key]}
                                                disabled={disabled}
                                                onChange={(v) => set(section.key, { ...(sectionValue as Json), [f.key]: v })}
                                            />
                                        </FieldShell>
                                    ))}
                                </Grid>
                            )}
                        </section>
                    );
                })}
        </div>
    );
}

function ItemsSection({
    schema,
    items,
    onChange,
    disabled,
    errors,
}: {
    schema: FormSchema;
    items: Json[];
    onChange: (items: Json[]) => void;
    disabled?: boolean;
    errors?: Record<string, string[]>;
}) {
    const types = schema.ui.assetTypes;
    const list = items.length === 0 ? [{}] : items;
    const update = (index: number, item: Json) => onChange(list.map((x, i) => (i === index ? item : x)));

    if (types.length === 0) {
        return <p className="text-[13px] text-muted-foreground">В продукте нет видов имущества с опубликованной схемой.</p>;
    }

    return (
        <div className="flex flex-col gap-4">
            {list.map((item, index) => {
                const type = types.find((t) => t.id === item.assetTypeId);
                const definition = type ? (schema.jsonSchema.$defs as Record<string, JsonSchema> | undefined)?.[type.definition.replace("#/$defs/", "")] : undefined;
                const prefix = `item${index}`;
                return (
                    <div key={index} className="flex flex-col gap-3 rounded-md border border-dashed p-3">
                        <div className="flex items-end gap-3">
                            <div className="flex w-[260px] flex-col gap-1.5">
                                <Label htmlFor={`${prefix}-type`} className="text-[13px]">
                                    Вид имущества<span className="text-destructive"> *</span>
                                </Label>
                                <NativeSelect
                                    id={`${prefix}-type`}
                                    disabled={disabled}
                                    value={type ? String(type.id) : ""}
                                    onChange={(e) => {
                                        const next = types.find((t) => t.id === Number(e.target.value));
                                        update(index, next ? { assetTypeId: next.id, schemaVersionId: next.schemaVersionId, characteristics: {} } : {});
                                    }}
                                >
                                    <option value="">Выберите вид</option>
                                    {types.map((t) => (
                                        <option key={t.id} value={t.id}>
                                            {t.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                            </div>
                            <div className="flex w-[200px] flex-col gap-1.5">
                                <Label htmlFor={`${prefix}-cost`} className="text-[13px]">
                                    Стоимость<span className="text-destructive"> *</span>
                                </Label>
                                <NumberInput
                                    id={`${prefix}-cost`}
                                    disabled={disabled || !type}
                                    value={typeof item.cost === "number" ? item.cost : null}
                                    onValueChange={(v) => update(index, { ...item, cost: v ?? undefined })}
                                />
                            </div>
                            {!disabled && list.length > 1 && (
                                <Button variant="ghost" size="icon" className="ml-auto" aria-label={`Убрать предмет ${index + 1}`} onClick={() => onChange(list.filter((_, i) => i !== index))}>
                                    <Trash2 />
                                </Button>
                            )}
                        </div>
                        {type && (
                            <CharacteristicFields
                                fields={type.fields}
                                schema={definition?.properties?.characteristics}
                                idPrefix={prefix}
                                value={(item.characteristics as Json) ?? {}}
                                onChange={(characteristics) => update(index, { ...item, characteristics })}
                                disabled={disabled}
                                errors={errors}
                                errorPrefix={`items[${index}].characteristics`}
                            />
                        )}
                        {errors?.[`items[${index}]`] && <p className="text-xs text-destructive">{errors[`items[${index}]`].join(" ")}</p>}
                    </div>
                );
            })}
            {!disabled && (
                <div>
                    <Button variant="outline" size="sm" onClick={() => onChange([...list, {}])}>
                        <Plus />
                        Добавить предмет
                    </Button>
                </div>
            )}
        </div>
    );
}

function ListSection({
    fields,
    schema,
    idPrefix,
    items,
    onChange,
    disabled,
    addLabel,
}: {
    fields: FormField[];
    schema?: JsonSchema;
    idPrefix: string;
    items: Json[];
    onChange: (items: Json[]) => void;
    disabled?: boolean;
    addLabel: string;
}) {
    return (
        <div className="flex flex-col gap-3">
            {items.map((item, index) => (
                <div key={index} className="flex items-end gap-3">
                    <Grid>
                        {fields.map((f) => (
                            <FieldShell key={f.key} field={f} id={`${idPrefix}${index}-${f.key}`}>
                                <Widget
                                    field={f}
                                    schema={schema?.properties?.[f.key]}
                                    id={`${idPrefix}${index}-${f.key}`}
                                    value={item[f.key]}
                                    disabled={disabled}
                                    onChange={(v) => onChange(items.map((x, i) => (i === index ? { ...x, [f.key]: v } : x)))}
                                />
                            </FieldShell>
                        ))}
                    </Grid>
                    {!disabled && (
                        <Button variant="ghost" size="icon" aria-label="Убрать" onClick={() => onChange(items.filter((_, i) => i !== index))}>
                            <Trash2 />
                        </Button>
                    )}
                </div>
            ))}
            {items.length === 0 && <p className="text-[13px] text-muted-foreground">Пока никого</p>}
            {!disabled && (
                <div>
                    <Button variant="outline" size="sm" onClick={() => onChange([...items, {}])}>
                        <Plus />
                        {addLabel}
                    </Button>
                </div>
            )}
        </div>
    );
}
