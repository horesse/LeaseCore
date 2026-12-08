import { SectionPanel } from "@/components/common/page-header";
import * as React from "react";
import { useQuery } from "@tanstack/react-query";
import { Plus, Trash2 } from "lucide-react";
import { assetTypeResolveValues } from "@/api/generated/catalog/catalog";
import type { ResolvedAssetValues as Resolved } from "@/api/generated/model";
import { apiKey } from "@/api/query";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { SelectField } from "@/components/ui/select-field";
import { DateInput } from "@/components/common/date-input";
import { NumberInput } from "@/components/common/number-input";
import { useEntries } from "@/features/reference/api";
import { cn } from "@/lib/utils";
import { formatNumber, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";
import { ItemsWorkbench, type ItemTypeView } from "./items-workbench";
import type { BulkField, CheckBulkItems } from "./bulk-item-edit-dialog";
import type { ReadIdentifierWorkbook } from "./identifier-import-dialog";

// PRD-5 renderer: builds the application form from the product version's form schema (JSON Schema + UI metadata)
// without hard-coded fields. Server rules are not duplicated here; their errors come back keyed by path.

type Json = Record<string, unknown>;
export type FormValue = Json;

// The form schema of a product version (GET /api/product-versions/{id}/form-schema). The API sends it as free JSON,
// not described in the OpenAPI document, so its shape is the renderer's own.

/** One field of a section or of an asset type's schema. */
export interface FormField {
    key: string;
    title: string;
    widget: string;
    dictionaryCode?: string | null;
    unit?: string | null;
    hint?: string | null;
    group?: string | null;
    order?: number;
    required?: boolean;
    sensitive?: boolean;
    unique?: boolean;
    inherited?: boolean;
    /** CHR-6: shown or required by a condition; the form asks the server. */
    conditional?: boolean;
    /** CHR-8: computed by a formula, not typed. */
    computed?: boolean;
    /** CHR-6: code of the dictionary field whose entry is the parent of this one's (марка → модель). */
    dependsOn?: string | null;
    clientTypes?: string[];
    role?: string;
}

export interface FormSchemaSection {
    key: string;
    title: string;
    order: number;
    required: boolean;
    fields: FormField[];
}

export interface FormSchemaAssetType {
    id: number;
    code: string;
    name: string;
    schemaVersionId: number;
    definition: string;
    identifierCharacteristic?: string | null;
    fields: FormField[];
}

export interface JsonSchema {
    type?: string;
    title?: string;
    description?: string;
    properties?: Record<string, JsonSchema>;
    required?: string[];
    items?: JsonSchema;
    enum?: unknown[];
    minimum?: number;
    maximum?: number;
    minLength?: number;
    maxLength?: number;
    minItems?: number;
    [key: string]: unknown;
}

export interface FormSchema {
    productId: number;
    productVersionId: number;
    product: { code: string; name: string; version: number };
    jsonSchema: JsonSchema;
    ui: { sections: FormSchemaSection[]; assetTypes: FormSchemaAssetType[]; leaseback?: boolean; collateral?: boolean };
}

/** What the host page plugs into the form: the party picker and sections it renders itself (files). */
export interface SchemaFormExtensions {
    renderParty?: (args: { id: string; field: FormField; value: unknown; onChange: (v: unknown) => void; disabled?: boolean; invalid?: boolean; item?: Json }) => React.ReactNode;
    renderSection?: (section: FormSchemaSection) => React.ReactNode | undefined;
    readIdentifierWorkbook?: ReadIdentifierWorkbook;
    validateBulkItems?: CheckBulkItems;
    itemTypeView?: ItemTypeView;
}

const Extensions = React.createContext<SchemaFormExtensions>({});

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

function DictionarySelect({
    id,
    code,
    value,
    onChange,
    disabled,
    invalid,
    errorId,
    parent,
    onDate = today(),
}: {
    id: string;
    code: string;
    value: unknown;
    onChange: (v: unknown) => void;
    disabled?: boolean;
    invalid?: boolean;
    errorId?: string;
    /** CHR-6: only children of the entry with this code; «null» while the parent field is empty. */
    parent?: string | null;
    onDate?: string;
}) {
    const entries = useEntries(code, onDate);
    const all = entries.data ?? [];
    const codes = new Map(all.map((e) => [e.id, e.code]));
    const options = parent === undefined ? all : all.filter((e) => e.parentId !== null && codes.get(e.parentId) === parent);
    return (
        <SelectField id={id} value={typeof value === "string" ? value : ""} disabled={disabled || parent === null} aria-invalid={invalid} aria-describedby={errorId}
            onChange={(selection) => onChange(selection || undefined)}>
            <option value="">{parent === null ? "Сначала выберите родительское значение" : "Выберите"}</option>
            {typeof value === "string" && value && !options.some((entry) => entry.code === value) && <option value={value}>{value}</option>}
            {options.map((e) => (
                <option key={e.code} value={e.code}>
                    {e.name}
                </option>
            ))}
        </SelectField>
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
    invalid,
    errorId,
    item,
    parent,
    date,
}: {
    field: FormField;
    schema?: JsonSchema;
    id: string;
    value: unknown;
    onChange: (v: unknown) => void;
    disabled?: boolean;
    invalid?: boolean;
    errorId?: string;
    item?: Json;
    parent?: string | null;
    date?: string;
}) {
    const extensions = React.useContext(Extensions);
    switch (field.widget) {
        case "integer":
        case "decimal":
            return (
                <NumberInput
                    id={id}
                    disabled={disabled}
                    aria-invalid={invalid}
                    aria-describedby={errorId}
                    placeholder={rangeHint(schema)}
                    value={typeof value === "number" ? value : null}
                    onValueChange={(v) => onChange(v ?? undefined)}
                />
            );
        case "money": {
            if (schema?.type === "number") {
                return <NumberInput id={id} disabled={disabled} aria-invalid={invalid} aria-describedby={errorId}
                    value={typeof value === "number" ? value : null} onValueChange={(v) => onChange(v ?? undefined)} />;
            }
            // A Money characteristic (CHR-1): amount and currency together.
            const money = typeof value === "object" && value ? (value as Json) : {};
            const set = (patch: Json) => {
                const next = { ...money, ...patch };
                onChange(next.amount === undefined && !next.currency ? undefined : next);
            };
            return (
                <div className="flex gap-2">
                    <NumberInput id={id} className="grow" disabled={disabled} aria-invalid={invalid} aria-describedby={errorId}
                        value={typeof money.amount === "number" ? money.amount : null} onValueChange={(v) => set({ amount: v ?? undefined })} />
                    <div className="w-24 shrink-0">
                        <DictionarySelect id={`${id}-currency`} code="currencies" value={money.currency} disabled={disabled} onChange={(v) => set({ currency: v })} />
                    </div>
                </div>
            );
        }
        case "checkbox":
            return (
                <label className="flex h-9 items-center gap-2 text-sm">
                    <Checkbox id={id} disabled={disabled} checked={value === true} onCheckedChange={(v) => onChange(v === true)} />
                    {field.title}
                </label>
            );
        case "optional-boolean":
            return <SelectField id={id} disabled={disabled} aria-invalid={invalid} aria-describedby={errorId} value={typeof value === "boolean" ? String(value) : ""}
                onChange={(option) => onChange(option === "" ? undefined : option === "true")}>
                <option value="">Не задано</option>
                <option value="true">Да</option>
                <option value="false">Нет</option>
            </SelectField>;
        case "date":
            return <DateInput id={id} disabled={disabled} className="w-full" aria-invalid={invalid} aria-describedby={errorId}
                value={typeof value === "string" ? value : null} onValueChange={(v) => onChange(v ?? undefined)} />;
        case "select":
            if (field.dictionaryCode) {
                return <DictionarySelect id={id} code={field.dictionaryCode} value={value} onChange={onChange} disabled={disabled}
                    invalid={invalid} errorId={errorId} parent={parent} onDate={date} />;
            }
            return (
                <SelectField id={id} disabled={disabled} value={typeof value === "string" ? value : ""} onChange={(selection) => onChange(selection || undefined)}>
                    <option value="">Выберите</option>
                    {(schema?.enum ?? []).map((option) => (
                        <option key={String(option)} value={String(option)}>
                            {enumLabels[String(option)] ?? String(option)}
                        </option>
                    ))}
                </SelectField>
            );
        case "multiselect":
            return field.dictionaryCode ? <DictionaryChecks code={field.dictionaryCode} value={value} onChange={onChange} disabled={disabled} /> : null;
        case "party":
            // The host page brings the party picker; the product's form preview only shows where it goes.
            return extensions.renderParty ? (
                <>{extensions.renderParty({ id, field, value, onChange, disabled, invalid, item })}</>
            ) : (
                <Input id={id} disabled placeholder="Найти лицо по УНП или названию" />
            );
        case "file":
            return <Input id={id} disabled placeholder="Файлы загружаются в заявлении" />;
        default:
            return <Input id={id} disabled={disabled} aria-invalid={invalid} aria-describedby={errorId}
                value={typeof value === "string" ? value : ""} onChange={(e) => onChange(e.target.value || undefined)} />;
    }
}

function Grid({ children }: { children: React.ReactNode }) {
    return <div className="grid grid-cols-2 gap-x-4 gap-y-3 @min-[600px]:grid-cols-3">{children}</div>;
}

/** CHR-6, CHR-8: which fields the server shows and requires for these values, and the computed ones. */
function useResolved(schemaVersionId: number | undefined, fields: FormField[], value: Json) {
    const needed = fields.some((f) => f.conditional || f.computed);
    const values = useDebounced(value, 400);
    return useQuery({
        queryKey: [...apiKey`/api/asset-schemas/${schemaVersionId}/resolve`, values],
        queryFn: ({ signal }) => assetTypeResolveValues(schemaVersionId!, { date: today(), values }, { signal }),
        enabled: needed && !!schemaVersionId,
        placeholderData: (previous) => previous,
        staleTime: Infinity,
    }).data;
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
    resolved,
    date,
}: {
    fields: FormField[];
    schema?: JsonSchema;
    idPrefix: string;
    value: Json;
    onChange: (v: Json) => void;
    disabled?: boolean;
    errors?: Record<string, string[]>;
    errorPrefix: string;
    resolved?: Resolved;
    date?: string;
}) {
    const groups = new Map<string, FormField[]>();
    const shown = fields
        .filter((f) => !resolved?.hidden.includes(f.key))
        .map((f) => (resolved?.required.includes(f.key) ? { ...f, required: true } : f))
        .map((f) => (f.computed ? { ...f, hint: f.hint ?? "Вычисляется автоматически" } : f));
    for (const f of shown) groups.set(f.group ?? "", [...(groups.get(f.group ?? "") ?? []), f]);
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
                                    value={f.computed && resolved ? resolved.values[f.key] : value[f.key]}
                                    disabled={disabled || f.computed}
                                    invalid={!!errors?.[`${errorPrefix}.${f.key}`]}
                                    date={date}
                                    parent={f.dependsOn ? (typeof value[f.dependsOn] === "string" ? (value[f.dependsOn] as string) : null) : undefined}
                                    onChange={(v) => {
                                        const next = { ...value, [f.key]: v };
                                        if (v !== value[f.key]) {
                                            for (const child of fields.filter((field) => field.dependsOn === f.key)) delete next[child.key];
                                        }
                                        onChange(next);
                                    }}
                                />
                            </FieldShell>
                        ))}
                    </Grid>
                </div>
            ))}
        </>
    );
}

/** Errors of a section that no field shows, e.g. «terms.amount» or the section itself. */
function sectionErrors(section: FormSchemaSection, errors: Record<string, string[]> | undefined): string[] {
    if (!errors) return [];
    const shown = new Set(section.fields.map((f) => `${section.key}.${f.key}`));
    return Object.entries(errors)
        .filter(([key]) => key === section.key || (section.key === "terms" && key.startsWith("terms.") && !shown.has(key)))
        .flatMap(([, messages]) => messages);
}

export function SchemaForm({
    schema,
    value: controlled,
    onChange,
    errors,
    disabled,
    extensions,
    date,
    visibleSections,
    itemIndex,
    onOpenItem,
}: {
    schema: FormSchema;
    value?: FormValue;
    onChange?: (value: FormValue) => void;
    errors?: Record<string, string[]>;
    disabled?: boolean;
    extensions?: SchemaFormExtensions;
    date?: string;
    visibleSections?: readonly string[];
    itemIndex?: number;
    onOpenItem?: (index: number) => void;
}) {
    const [local, setLocal] = React.useState<FormValue>({});
    const value = controlled ?? local;
    const set = (key: string, v: unknown) => {
        const next = { ...value, [key]: v };
        if (onChange) onChange(next);
        else setLocal(next);
    };
    const root = schema.jsonSchema;
    const terms = (value.terms ?? {}) as Json;
    const currencyField = schema.ui.sections.find((section) => section.key === "terms")?.fields.find((field) => field.key === "currency");
    const financingCurrency = typeof terms.currency === "string" ? terms.currency : undefined;
    const changeCurrency = (currency: unknown) => {
        const items = (value.items as Json[] | undefined)?.map((item) =>
            typeof item.cost === "number" && !item.purchaseCurrency && financingCurrency
                ? { ...item, purchaseCurrency: financingCurrency }
                : item);
        const next = { ...value, items, terms: { ...terms, currency,
            bynSettlement: currency === "BYN" ? false : terms.bynSettlement,
            monthlyInsurancePremium: currency === financingCurrency ? terms.monthlyInsurancePremium : undefined } };
        if (onChange) onChange(next);
        else setLocal(next);
    };

    return (
        <Extensions.Provider value={extensions ?? {}}>
            <div className="flex flex-col gap-4">
                {currencyField && (!visibleSections || visibleSections.includes("currency")) && <SectionPanel title="Валюта сделки" className="scroll-mt-16" id="section-currency">
                    <FieldShell field={{ ...currencyField, required: true }} id="terms-currency" error={errors?.["terms.currency"]}>
                        <Widget field={currencyField} schema={property(root, "terms", "currency")} id="terms-currency"
                            value={financingCurrency} disabled={disabled} invalid={!!errors?.["terms.currency"]} onChange={changeCurrency} />
                    </FieldShell>
                </SectionPanel>}
                {[...schema.ui.sections]
                    .filter((section) => !visibleSections || visibleSections.includes(section.key))
                    .sort((a, b) => a.order - b.order)
                    .map((section) => {
                        const sectionValue = (value[section.key] ?? (section.key === "items" || section.key === "participants" || section.key === "files" ? [] : {})) as Json | Json[];
                        const custom = extensions?.renderSection?.(section);
                        const messages = sectionErrors(section, errors);
                        return (
                            <SectionPanel key={section.key} id={`section-${section.key}`} label={section.title} className="@container scroll-mt-16"
                                title={<>{section.title}{section.required && <span className="text-destructive"> *</span>}</>}>
                                {messages.length > 0 && (
                                    <p role="alert" className="text-xs text-destructive">
                                        {messages.join(" ")}
                                    </p>
                                )}
                                {custom !== undefined ? (
                                    custom
                                ) : section.key === "items" ? (
                                    <ItemsSection
                                        schema={schema}
                                        items={sectionValue as Json[]}
                                        onChange={(items) => set("items", items)}
                                        disabled={disabled}
                                        errors={errors}
                                        financingCurrency={financingCurrency}
                                        date={date}
                                        itemIndex={itemIndex}
                                        onOpenItem={onOpenItem}
                                        leaseback={!!value.leaseback}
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
                                        errors={errors}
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
                                        {section.fields.filter((f) => section.key !== "terms" || f.key !== currencyField?.key
                                            && (f.key !== "bynSettlement" || !!financingCurrency && financingCurrency !== "BYN")).map((f) => {
                                            const error = errors?.[`${section.key}.${f.key}`];
                                            return (
                                                <FieldShell key={f.key} field={f.key === "monthlyInsurancePremium" ? { ...f, unit: financingCurrency } : f}
                                                    id={`${section.key}-${f.key}`} error={error}>
                                                    <Widget
                                                        field={f}
                                                        schema={property(root, section.key, f.key)}
                                                        id={`${section.key}-${f.key}`}
                                                        value={(sectionValue as Json)[f.key]}
                                                        disabled={disabled || f.key === "monthlyInsurancePremium" && !financingCurrency}
                                                        invalid={!!error}
                                                        onChange={(v) => set(section.key, { ...(sectionValue as Json), [f.key]: v })}
                                                    />
                                                </FieldShell>
                                            );
                                        })}
                                    </Grid>
                                )}
                            </SectionPanel>
                        );
                    })}
            </div>
        </Extensions.Provider>
    );
}

const supplierField: FormField = { key: "supplierId", title: "Поставщик", widget: "party", role: "Partner" };

function ItemsSection({
    schema,
    items,
    onChange,
    disabled,
    errors,
    financingCurrency,
    date,
    leaseback,
    itemIndex,
    onOpenItem,
}: {
    schema: FormSchema;
    items: Json[];
    onChange: (items: Json[]) => void;
    disabled?: boolean;
    errors?: Record<string, string[]>;
    financingCurrency?: string;
    date?: string;
    leaseback: boolean;
    itemIndex?: number;
    onOpenItem?: (index: number) => void;
}) {
    const types = schema.ui.assetTypes;
    const { readIdentifierWorkbook, itemTypeView, validateBulkItems } = React.useContext(Extensions);
    const purchaseCurrencyField = schema.ui.sections.find((section) => section.key === "items")?.fields.find((field) => field.key === "purchaseCurrency");
    const list = items.length === 0 ? [{}] : items;
    const update = (index: number, item: Json) => onChange(list.map((x, i) => (i === index ? item : x)));

    if (types.length === 0) {
        return <p className="text-[13px] text-muted-foreground">В продукте нет видов имущества с опубликованной схемой.</p>;
    }

    const renderItem = (index: number) => {
                const item = list[index];
                const type = types.find((t) => t.id === item.assetTypeId);
                const definition = type ? (schema.jsonSchema.$defs as Record<string, JsonSchema> | undefined)?.[type.definition.replace("#/$defs/", "")] : undefined;
                const prefix = `item${index}`;
                const typeError = errors?.[`items[${index}].assetTypeId`];
                const costError = errors?.[`items[${index}].cost`];
                const currencyError = errors?.[`items[${index}].purchaseCurrency`];
                const purchaseCurrency = typeof item.purchaseCurrency === "string" ? item.purchaseCurrency : financingCurrency;
                const supplierError = errors?.[`items[${index}].supplierId`];
                return (
                    <div key={index} id={prefix} data-testid={`item-${index}`} className="flex scroll-mt-4 flex-col gap-3 border border-dashed p-3">
                        <div className="flex items-center justify-between">
                            <span className="text-[13px] font-semibold">
                                Предмет {index + 1}
                                {type ? ` · ${type.name}` : ""}
                            </span>
                            <div className="flex items-center gap-2">
                                {!disabled && type && definition?.properties?.manufacturerSubsidy && item.manufacturerSubsidy == null && (
                                    <Button variant="ghost" size="sm" onClick={() => update(index, { ...item, manufacturerSubsidy: 0 })}>Добавить субсидию</Button>
                                )}
                                {!disabled && itemIndex === undefined && list.length > 1 && (
                                    <Button variant="ghost" size="icon" aria-label={`Убрать предмет ${index + 1}`} onClick={() => onChange(list.filter((_, i) => i !== index))}>
                                        <Trash2 />
                                    </Button>
                                )}
                            </div>
                        </div>
                        <div className="grid grid-cols-2 gap-x-4 gap-y-3 @min-[600px]:grid-cols-3">
                            <div className="flex flex-col gap-1.5">
                                <Label htmlFor={`${prefix}-type`} className="text-[13px]">
                                    Вид имущества<span className="text-destructive"> *</span>
                                </Label>
                                <SelectField
                                    id={`${prefix}-type`}
                                    disabled={disabled}
                                    aria-invalid={!!typeError || undefined}
                                    value={type ? String(type.id) : ""}
                                    onChange={(selection) => {
                                        const next = types.find((t) => t.id === Number(selection));
                                        update(index, next ? { ...item, assetTypeId: next.id, schemaVersionId: next.schemaVersionId, characteristics: {} } : {});
                                    }}
                                >
                                    <option value="">Выберите вид</option>
                                    {types.map((t) => (
                                        <option key={t.id} value={t.id}>
                                            {t.name}
                                        </option>
                                    ))}
                                </SelectField>
                                {typeError && <p className="text-xs text-destructive">{typeError.join(" ")}</p>}
                            </div>
                            {purchaseCurrencyField && <FieldShell field={{ ...purchaseCurrencyField, required: true }}
                                id={`${prefix}-purchaseCurrency`} error={currencyError}>
                                <DictionarySelect id={`${prefix}-purchaseCurrency`} code={purchaseCurrencyField.dictionaryCode ?? "currencies"}
                                    value={purchaseCurrency} disabled={disabled || !type} onDate={date}
                                    onChange={(v) => update(index, { ...item, purchaseCurrency: v, purchaseExchangeRate: undefined })} />
                            </FieldShell>}
                            <div className="flex flex-col gap-1.5">
                                <Label htmlFor={`${prefix}-cost`} className="text-[13px]">
                                    Стоимость покупки{purchaseCurrency ? `, ${purchaseCurrency}` : ""}<span className="text-destructive"> *</span>
                                </Label>
                                <NumberInput
                                    id={`${prefix}-cost`}
                                    disabled={disabled || !type || !purchaseCurrency}
                                    aria-invalid={!!costError || undefined}
                                    value={typeof item.cost === "number" ? item.cost : null}
                                    onValueChange={(v) => update(index, { ...item, cost: v ?? undefined, purchaseCurrency })}
                                />
                                {costError && <p className="text-xs text-destructive">{costError.join(" ")}</p>}
                            </div>
                            {!leaseback && <FieldShell field={supplierField} id={`${prefix}-supplier`} error={supplierError}>
                                <Widget
                                    field={supplierField}
                                    id={`${prefix}-supplier`}
                                    value={item.supplierId}
                                    disabled={disabled}
                                    invalid={!!supplierError}
                                    onChange={(v) => update(index, { ...item, supplierId: v ?? undefined })}
                                />
                            </FieldShell>}
                            {definition?.properties?.manufacturerSubsidy && typeof item.manufacturerSubsidy === "number" && <>
                                <FieldShell field={{ key: "manufacturerSubsidy", title: "Субсидия производителя", unit: purchaseCurrency, widget: "money" }}
                                    id={`${prefix}-subsidy`} error={errors?.[`items[${index}].manufacturerSubsidy`]}>
                                    <NumberInput id={`${prefix}-subsidy`} disabled={disabled} value={typeof item.manufacturerSubsidy === "number" ? item.manufacturerSubsidy : null}
                                        onValueChange={(v) => update(index, { ...item, manufacturerSubsidy: v ?? undefined })} />
                                </FieldShell>
                                {typeof item.manufacturerSubsidy === "number" && item.manufacturerSubsidy > 0 && <FieldShell
                                    field={{ key: "subsidyBasis", title: "Основание субсидии", widget: "text" }} id={`${prefix}-subsidy-basis`}
                                    error={errors?.[`items[${index}].subsidyBasis`]}>
                                    <Input id={`${prefix}-subsidy-basis`} disabled={disabled} maxLength={300}
                                        value={typeof item.subsidyBasis === "string" ? item.subsidyBasis : ""}
                                        onChange={(e) => update(index, { ...item, subsidyBasis: e.target.value })} />
                                </FieldShell>}
                            </>}
                        </div>
                        {type && (
                            <ItemCharacteristics
                                fields={type.fields}
                                schemaVersionId={type.schemaVersionId ?? undefined}
                                schema={definition?.properties?.characteristics}
                                idPrefix={prefix}
                                value={(item.characteristics as Json) ?? {}}
                                onChange={(characteristics) => update(index, { ...item, characteristics })}
                                disabled={disabled}
                                date={date}
                                errors={errors}
                                errorPrefix={`items[${index}].characteristics`}
                            />
                        )}
                        {errors?.[`items[${index}]`] && (
                            <p role="alert" className="text-xs text-destructive">
                                {errors[`items[${index}]`].join(" ")}
                            </p>
                        )}
                    </div>
                );
    };

    if (itemIndex !== undefined) return items[itemIndex] ? renderItem(itemIndex) : null;
    if (!onOpenItem) return <div className="flex flex-col gap-3">
        {list.map((_, index) => renderItem(index))}
        {!disabled && <div><Button variant="outline" size="sm" onClick={() => onChange([...list, {}])}><Plus />Добавить предмет</Button></div>}
    </div>;
    return (
        <div className="flex flex-col gap-4">
            <ItemsWorkbench items={items} types={types} date={date} disabled={disabled} errors={errors} onChange={onChange} onOpenItem={onOpenItem}
                readIdentifierWorkbook={readIdentifierWorkbook} itemTypeView={itemTypeView}
                validateBulkItems={validateBulkItems}
                bulkFields={(type) => {
                    const itemFields: BulkField[] = [{ key: "cost", title: "Стоимость за предмет", widget: "decimal", itemField: true, required: true }];
                    if (purchaseCurrencyField?.dictionaryCode) itemFields.push({ ...purchaseCurrencyField, widget: "select", itemField: true });
                    if (!leaseback) itemFields.push({ ...supplierField, itemField: true });
                    const definition = (schema.jsonSchema.$defs as Record<string, JsonSchema> | undefined)?.[type.definition.replace("#/$defs/", "")];
                    const protectedFields = new Set(type.fields.filter((field) => field.sensitive).map((field) => field.key));
                    while (type.fields.some((field) => field.dependsOn && protectedFields.has(field.key) && !protectedFields.has(field.dependsOn))) {
                        for (const field of type.fields) if (field.dependsOn && protectedFields.has(field.key)) protectedFields.add(field.dependsOn);
                    }
                    return [...type.fields.filter((field) => !field.unique && !field.computed && !protectedFields.has(field.key)
                        && field.key !== type.identifierCharacteristic).map((field) => ({
                        ...field, schema: definition?.properties?.characteristics?.properties?.[field.key],
                        widget: field.widget === "checkbox" ? "optional-boolean" : field.widget,
                    })), ...itemFields];
                }}
                renderBulkValue={(field, id, value, parent, onChange, errorId) => <Widget field={field} schema={field.schema}
                    id={id} date={date} value={value} parent={parent} onChange={onChange} invalid={!!errorId} errorId={errorId} />}
                renderCommon={(type, item, change) => {
                    const fields = type.fields.filter((field) => !field.unique && !field.computed && field.key !== type.identifierCharacteristic)
                        .map((field) => ({ ...field, required: false, widget: field.widget === "checkbox" ? "optional-boolean" : field.widget }));
                    const raw = (item.characteristics ?? {}) as Json;
                    const purchaseCurrency = typeof item.purchaseCurrency === "string" ? item.purchaseCurrency : financingCurrency;
                    return <div className="flex flex-col gap-3 @container">
                        <Grid>
                            {purchaseCurrencyField?.dictionaryCode && <FieldShell field={purchaseCurrencyField} id="batch-currency">
                                <DictionarySelect id="batch-currency" code={purchaseCurrencyField.dictionaryCode} value={purchaseCurrency} onDate={date}
                                    onChange={(value) => change({ ...item, purchaseCurrency: value })} />
                            </FieldShell>}
                            <FieldShell field={{ key: "cost", title: "Стоимость за предмет", widget: "decimal" }} id="batch-cost">
                                <NumberInput id="batch-cost" value={typeof item.cost === "number" ? item.cost : null} onValueChange={(cost) => change({ ...item, cost: cost ?? undefined })} />
                            </FieldShell>
                            {!leaseback && <FieldShell field={supplierField} id="batch-supplier">
                                <Widget field={supplierField} id="batch-supplier" value={item.supplierId} onChange={(supplierId) => change({ ...item, supplierId })} />
                            </FieldShell>}
                        </Grid>
                        <ItemCharacteristics fields={fields} value={raw} idPrefix="batch-char" errorPrefix="batch-char" date={date}
                            schemaVersionId={type.schemaVersionId}
                            onChange={(next) => change({ ...item, characteristics: next })} />
                    </div>;
                }} />
        </div>
    );
}

function ItemCharacteristics(props: React.ComponentProps<typeof CharacteristicFields> & { schemaVersionId?: number }) {
    const { schemaVersionId, ...rest } = props;
    const resolved = useResolved(schemaVersionId, rest.fields, rest.value);
    return <CharacteristicFields {...rest} resolved={resolved} />;
}

function ListSection({
    fields,
    schema,
    idPrefix,
    items,
    onChange,
    disabled,
    addLabel,
    errors,
}: {
    fields: FormField[];
    schema?: JsonSchema;
    idPrefix: string;
    items: Json[];
    onChange: (items: Json[]) => void;
    disabled?: boolean;
    addLabel: string;
    errors?: Record<string, string[]>;
}) {
    return (
        <div className="flex flex-col gap-3">
            {items.map((item, index) => (
                <div key={index} className={cn("flex items-start gap-3")} data-testid={`${idPrefix}-${index}`}>
                    <div className="grid grow grid-cols-2 gap-x-4 gap-y-3">
                        {fields.map((f) => {
                            const error = errors?.[`${idPrefix}[${index}].${f.key}`];
                            return (
                                <FieldShell key={f.key} field={f} id={`${idPrefix}${index}-${f.key}`} error={error}>
                                    <Widget
                                        field={f}
                                        schema={schema?.properties?.[f.key]}
                                        id={`${idPrefix}${index}-${f.key}`}
                                        value={item[f.key]}
                                        disabled={disabled}
                                        invalid={!!error}
                                        item={item}
                                        onChange={(v) => onChange(items.map((x, i) => (i === index ? { ...x, [f.key]: v } : x)))}
                                    />
                                </FieldShell>
                            );
                        })}
                    </div>
                    {!disabled && (
                        <Button variant="ghost" size="icon" className="mt-6" aria-label={`Убрать участника ${index + 1}`} onClick={() => onChange(items.filter((_, i) => i !== index))}>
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
