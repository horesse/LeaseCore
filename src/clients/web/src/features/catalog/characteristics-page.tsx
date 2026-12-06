import { FormPage } from "@/components/common/form-page";
import { useUnsavedForm } from "@/lib/use-unsaved-form";
import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import {
    CharacteristicType,
    type CharacteristicDto as Characteristic,
    type CharacteristicRules,
    type SaveCharacteristicRequest,
} from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dropdown } from "antd";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { PropertyTabs } from "./property-tabs";
import { Pagination, paginate } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useDictionaryList as useDictionaries } from "@/api/generated/reference-data/reference-data";
import { typeLabels, useCharacteristicMutations, useCharacteristics } from "./api";

interface CharacteristicsSearch {
    q?: string;
    type?: string;
    archived?: boolean;
    page?: number;
}

/** CHR-1, CHR-5: the characteristic catalog, created and edited in a side panel (mockup «E1: новая характеристика»). */
export function CharacteristicsPage() {
    const toast = useToast();
    const search = useSearch({ from: "/catalog/characteristics" }) as CharacteristicsSearch;
    const navigate = useNavigate();
    const { has } = useSession();
    const canEdit = has(Permissions.ReferenceWrite);
    const characteristics = useCharacteristics(search.archived);
    const dictionaries = useDictionaries();
    const { archive, remove } = useCharacteristicMutations();
    const [deleting, setDeleting] = React.useState<Characteristic | null>(null);
    const edit = (characteristicId: number) => void navigate({ to: "/catalog/characteristics/$characteristicId", params: { characteristicId: String(characteristicId) } });

    const term = (search.q ?? "").trim().toLowerCase();
    const rows = (characteristics.data ?? [])
        .filter((c) => !term || c.code.toLowerCase().includes(term) || c.name.toLowerCase().includes(term))
        .filter((c) => !search.type || c.type === search.type);
    const page = search.page ?? 1;
    const setSearch = (patch: Partial<CharacteristicsSearch>) =>
        void navigate({ to: ".", search: ((s: CharacteristicsSearch) => ({ ...s, page: undefined, ...patch })) as never, replace: true });
    const dictionaryName = (code: string | null) => dictionaries.data?.find((d) => d.code === code)?.name ?? code;

    return (
        <>
            <Breadcrumbs items={[{ label: "Каталог" }, { label: "Имущество", to: "/catalog/asset-types" }, { label: "Библиотека характеристик" }]} />
            <PropertyTabs />
            <PageTitle title="Характеристики">{canEdit && <Button onClick={() => void navigate({ to: "/catalog/characteristics/new" })}>Новая характеристика</Button>}</PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <div className="flex items-center gap-2">
                    <SearchInput
                        className="w-[300px]"
                        aria-label="Поиск"
                        placeholder="Код или название"
                        value={search.q ?? ""}
                        onChange={(e) => setSearch({ q: e.target.value || undefined })}
                    />
                    <SelectField aria-label="Тип" className="w-[180px]" value={search.type ?? ""} onChange={(selection) => setSearch({ type: selection || undefined })}>
                        <option value="">Все типы</option>
                        {CharacteristicType.options.map((t) => (
                            <option key={t} value={t}>
                                {typeLabels[t]}
                            </option>
                        ))}
                    </SelectField>
                    <label className="ml-auto flex items-center gap-2 text-[13px] text-zinc-700">
                        <Checkbox checked={search.archived ?? false} onCheckedChange={(v) => setSearch({ archived: v === true ? true : undefined })} />
                        Показывать архивные
                    </label>
                </div>
                {characteristics.error ? (
                    <ErrorBanner error={characteristics.error} />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-48">Код</TableHead>
                                <TableHead>Название</TableHead>
                                <TableHead>Тип</TableHead>
                                <TableHead className="w-44">Состояние</TableHead>
                                <TableHead className="w-12">
                                    <span className="sr-only">Действия</span>
                                </TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {characteristics.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={5}>
                                              <Skeleton className="h-5" />
                                          </TableCell>
                                      </TableRow>
                                  ))
                                : paginate(rows, page).map((c) => (
                                      <TableRow key={c.id} className="cursor-pointer hover:bg-zinc-50" onClick={() => edit(c.id)}>
                                          <TableCell className="font-mono text-xs">{c.code}</TableCell>
                                          <TableCell>
                                              {c.name}
                                              {c.unit && <span className="text-muted-foreground">, {c.unit}</span>}
                                          </TableCell>
                                          <TableCell className="text-zinc-700">
                                              {typeLabels[c.type]}
                                              {c.dictionaryCode && `: ${dictionaryName(c.dictionaryCode)}`}
                                          </TableCell>
                                          <TableCell>
                                              {c.isArchived ? (
                                                  <Badge variant="outline">В архиве</Badge>
                                              ) : c.isInUse ? (
                                                  <Badge variant="secondary">Используется</Badge>
                                              ) : (
                                                  <span className="text-[13px] text-muted-foreground">Не используется</span>
                                              )}
                                          </TableCell>
                                          <TableCell className="text-right" onClick={(e) => e.stopPropagation()}>
                                              {canEdit && (
                                                  <Dropdown trigger={["click"]} placement="bottomRight" menu={{ items: [
                                                      { key: "1", label: "Изменить", onClick: () => edit(c.id) },
                                                      { key: "2", label: c.isArchived ? "Вернуть из архива" : "В архив", onClick: () =>
                                                                  archive.mutate(
                                                                      { id: c.id, archived: !c.isArchived },
                                                                      { onSuccess: () => toast.success(c.isArchived ? "Характеристика возвращена" : "Характеристика в архиве") },
                                                                  ) },
                                                      ...(!c.isInUse ? [{ key: "3", label: "Удалить", onClick: () => setDeleting(c), danger: true }] : []),
                                                  ] }}>
                                                      <Button variant="ghost" size="icon" aria-label={`Действия с ${c.code}`}>
                                                              <MoreHorizontal />
                                                          </Button>
                                                  </Dropdown>
                                              )}
                                          </TableCell>
                                      </TableRow>
                                  ))}
                        </TableBody>
                    </Table>
                )}
                {!characteristics.isLoading && rows.length === 0 && (
                    <EmptyState title={term || search.type ? "Ничего не нашлось" : "Характеристик пока нет"}>
                        {(term || search.type) && (
                            <Button variant="outline" size="sm" onClick={() => setSearch({ q: undefined, type: undefined })}>
                                Сбросить фильтры
                            </Button>
                        )}
                    </EmptyState>
                )}
                <Pagination total={rows.length} page={page} onPage={(p) => setSearch({ page: p > 1 ? p : undefined })} />
            </div>
            <Modal open={deleting !== null} onClose={() => setDeleting(null)} size="confirm"
                title={`Удалить характеристику «${deleting?.name ?? ""}»?`}
                description="Характеристика исчезнет из библиотеки и перестанет быть доступна для новых схем."
                footer={<>
                    <Button variant="outline" onClick={() => setDeleting(null)}>Отмена</Button>
                    <Button variant="destructive" pending={remove.isPending} onClick={() => {
                        if (!deleting) return;
                        remove.mutate({ id: deleting.id }, {
                            onSuccess: () => { setDeleting(null); toast.success("Характеристика удалена"); },
                        });
                    }}>Удалить</Button>
                </>}>
                <ErrorBanner error={remove.error} />
            </Modal>
        </>
    );
}

/** The sheet's form: the request with its rules always present, so the rule inputs can read them. */
type SaveCharacteristic = SaveCharacteristicRequest & { rules: CharacteristicRules };

const emptyForm: SaveCharacteristic = {
    code: "",
    name: "",
    type: "Integer",
    dictionaryCode: null,
    unit: null,
    hint: null,
    isSensitive: false,
    rules: {},
};

/** Rules that make sense for a type (CHR-1); the backend refuses the rest. */
function rulesFor(type: CharacteristicType, rules: CharacteristicRules): CharacteristicRules {
    switch (type) {
        case "String":
            return { minLength: rules.minLength ?? null, maxLength: rules.maxLength ?? null, pattern: rules.pattern || null, unique: rules.unique ?? false };
        case "Integer":
            return { min: rules.min ?? null, max: rules.max ?? null, unique: rules.unique ?? false };
        case "Decimal":
        case "Money":
            return { min: rules.min ?? null, max: rules.max ?? null, scale: rules.scale ?? null };
        default:
            return {};
    }
}

export function CharacteristicFormPage({ characteristicId }: { characteristicId?: number }) {
    const navigate = useNavigate();
    const { has } = useSession();
    const items = useCharacteristics(true);
    const characteristic = characteristicId === undefined ? "new" : items.data?.find((item) => item.id === characteristicId);
    const readOnly = !has(Permissions.ReferenceWrite);
    if (!characteristic && items.isLoading) return <Skeleton className="m-6 h-24" />;
    if (!characteristic || (readOnly && characteristic === "new")) return <ErrorBanner error={items.error ?? "Характеристика недоступна."} />;
    return <CharacteristicEditor characteristic={characteristic} readOnly={readOnly} standalone
        onClose={(saved) => void navigate({ to: "/catalog/characteristics", ignoreBlocker: saved })} />;
}

export function CharacteristicEditor({
    characteristic,
    readOnly,
    standalone = false,
    onClose,
    onCreated,
}: {
    characteristic: Characteristic | "new" | null;
    readOnly?: boolean;
    standalone?: boolean;
    onClose: (saved?: boolean) => void;
    onCreated?: (c: Characteristic) => void;
}) {
    const toast = useToast();
    const { create, update } = useCharacteristicMutations();
    const dictionaries = useDictionaries();
    const isNew = characteristic === "new";
    const existing = characteristic !== "new" ? characteristic : null;
    const [form, setForm] = React.useState<SaveCharacteristic>(emptyForm);
    const mutation = isNew ? create : update;
    const errors = mutation.error instanceof ApiError ? mutation.error.fieldErrors : {};
    const typeLocked = existing?.isInUse ?? false;
    const start = existing ? { ...existing, rules: existing.rules ?? {} } : emptyForm;
    useUnsavedForm(standalone && !readOnly && JSON.stringify(form) !== JSON.stringify(start));

    React.useEffect(() => {
        if (characteristic === "new") setForm(emptyForm);
        else if (characteristic) setForm({ ...characteristic, rules: characteristic.rules ?? {} });
        create.reset();
        update.reset();
    }, [characteristic]);

    const setRule = (patch: CharacteristicRules) => setForm({ ...form, rules: { ...form.rules, ...patch } });
    const isDictionary = form.type === "Dictionary" || form.type === "MultiDictionary";
    const isNumber = form.type === "Integer" || form.type === "Decimal" || form.type === "Money";

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        const body: SaveCharacteristic = {
            ...form,
            dictionaryCode: isDictionary ? form.dictionaryCode : null,
            unit: form.unit || null,
            hint: form.hint || null,
            rules: rulesFor(form.type, form.rules),
        };
        if (isNew) {
            create.mutate({ data: body }, {
                onSuccess: (c) => {
                    toast.success(`Характеристика «${c.name}» создана`);
                    onCreated?.(c);
                    onClose(true);
                },
            });
        } else if (existing) {
            update.mutate({ id: existing.id, data: body }, { onSuccess: () => (toast.success("Характеристика сохранена"), onClose(true)) });
        }
    };

    const title = isNew ? "Новая характеристика" : existing?.name;
    const footer = <>
        <Button variant="outline" onClick={() => onClose()}>{readOnly ? "Закрыть" : "Отмена"}</Button>
        {!readOnly && <Button type="submit" pending={mutation.isPending}>{isNew ? "Создать" : "Сохранить"}</Button>}
    </>;
    const controls = <>
                        <ErrorBanner error={mutation.error instanceof ApiError && mutation.error.status === 400 ? null : mutation.error} />
                        <fieldset disabled={readOnly} className="contents">
                            <div className="grid grid-cols-2 gap-4">
                                <Field label="Название" htmlFor="chr-name" error={errors.name}>
                                    <Input id="chr-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} autoFocus={isNew} />
                                </Field>
                                <Field
                                    label="Код"
                                    htmlFor="chr-code"
                                    error={errors.code}
                                    hint={
                                        <>
                                            В формулах: <span className="font-mono">[item.chr.{form.code || "code"}]</span>
                                        </>
                                    }
                                >
                                    <Input id="chr-code" className="font-mono" value={form.code} disabled={!isNew} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                                </Field>
                            </div>

                            <fieldset className="flex flex-col gap-2">
                                <legend className="pb-2 text-sm font-medium">Тип</legend>
                                <div className="grid grid-cols-4 gap-2" role="radiogroup" aria-label="Тип">
                                    {CharacteristicType.options.map((t) => (
                                        <button
                                            key={t}
                                            type="button"
                                            role="radio"
                                            aria-checked={form.type === t}
                                            disabled={typeLocked || readOnly}
                                            onClick={() => setForm({ ...form, type: t })}
                                            className={cn(
                                                "flex h-14 flex-col items-start justify-center gap-0.5  border px-2.5 text-left disabled:cursor-not-allowed disabled:opacity-60",
                                                form.type === t ? "border-zinc-900 bg-zinc-100 ring-1 ring-zinc-900" : "bg-background hover:bg-zinc-50",
                                            )}
                                        >
                                            <span className="text-[13px] font-medium">{typeLabels[t]}</span>
                                            <span className="font-mono text-[11px] text-muted-foreground">{t}</span>
                                        </button>
                                    ))}
                                </div>
                                <span className="text-xs text-muted-foreground">
                                    {typeLocked
                                        ? "Характеристика уже есть в опубликованной схеме: тип и справочник изменить нельзя."
                                        : "После того как характеристику используют в опубликованной схеме, тип изменить нельзя."}
                                </span>
                                {errors.type && <p className="text-xs text-destructive">{errors.type.join(" ")}</p>}
                            </fieldset>

                            {isNumber && (
                                <div className="flex flex-col gap-3 border p-4">
                                    <h3 className="text-sm font-semibold">Правила проверки</h3>
                                    <div className="grid grid-cols-3 gap-3">
                                        <Field label="Минимум" htmlFor="chr-min">
                                            <NumberInput id="chr-min" value={form.rules.min} onValueChange={(v) => setRule({ min: v })} />
                                        </Field>
                                        <Field label="Максимум" htmlFor="chr-max">
                                            <NumberInput id="chr-max" value={form.rules.max} onValueChange={(v) => setRule({ max: v })} />
                                        </Field>
                                        {form.type === "Integer" ? (
                                            <Field label="Единица" htmlFor="chr-unit">
                                                <Input id="chr-unit" value={form.unit ?? ""} onChange={(e) => setForm({ ...form, unit: e.target.value })} />
                                            </Field>
                                        ) : (
                                            <Field label="Знаков после запятой" htmlFor="chr-scale">
                                                <NumberInput id="chr-scale" value={form.rules.scale} onValueChange={(v) => setRule({ scale: v })} />
                                            </Field>
                                        )}
                                    </div>
                                    {form.type === "Decimal" && (
                                        <Field label="Единица" htmlFor="chr-unit">
                                            <Input id="chr-unit" value={form.unit ?? ""} onChange={(e) => setForm({ ...form, unit: e.target.value })} />
                                        </Field>
                                    )}
                                </div>
                            )}

                            {form.type === "String" && (
                                <div className="flex flex-col gap-3 border p-4">
                                    <h3 className="text-sm font-semibold">Правила проверки</h3>
                                    <div className="grid grid-cols-2 gap-3">
                                        <Field label="Длина от" htmlFor="chr-minlen">
                                            <NumberInput id="chr-minlen" value={form.rules.minLength} onValueChange={(v) => setRule({ minLength: v })} />
                                        </Field>
                                        <Field label="Длина до" htmlFor="chr-maxlen">
                                            <NumberInput id="chr-maxlen" value={form.rules.maxLength} onValueChange={(v) => setRule({ maxLength: v })} />
                                        </Field>
                                    </div>
                                    <Field label="Шаблон (регулярное выражение)" htmlFor="chr-pattern">
                                        <Input id="chr-pattern" className="font-mono" value={form.rules.pattern ?? ""} onChange={(e) => setRule({ pattern: e.target.value })} />
                                    </Field>
                                </div>
                            )}

                            {isDictionary && (
                                <div className="flex flex-col gap-3 border p-4">
                                    <Field label="Справочник" htmlFor="chr-dictionary" error={errors.dictionaryCode} hint="Значение проверяется на действие на дату заявления.">
                                        <SelectField
                                            id="chr-dictionary"
                                            value={form.dictionaryCode ?? ""}
                                            disabled={typeLocked || readOnly}
                                            onChange={(selection) => setForm({ ...form, dictionaryCode: selection || null })}
                                        >
                                            <option value="">Выберите справочник</option>
                                            {(dictionaries.data ?? [])
                                                .filter((d) => !d.isArchived || d.code === existing?.dictionaryCode)
                                                .map((d) => (
                                                    <option key={d.code} value={d.code}>
                                                        {d.name} ({d.code}){d.isArchived && ", в архиве"}
                                                    </option>
                                                ))}
                                        </SelectField>
                                    </Field>
                                </div>
                            )}

                            {form.type === "Boolean" && (
                                <div className="border p-4 text-[13px] text-zinc-700">Галочка «да / нет». Дополнительных правил нет.</div>
                            )}

                            <Field label="Подсказка для менеджера" htmlFor="chr-hint" error={errors.hint}>
                                <Input id="chr-hint" value={form.hint ?? ""} onChange={(e) => setForm({ ...form, hint: e.target.value })} />
                            </Field>
                            {(form.type === "String" || form.type === "Integer") && (
                                <label className="flex items-start gap-2.5 border px-3.5 py-3">
                                    <Checkbox className="mt-0.5" checked={form.rules.unique ?? false} onCheckedChange={(v) => setRule({ unique: v === true })} />
                                    <span className="flex flex-col gap-0.5">
                                        <span className="text-sm font-medium">Уникальна среди действующих договоров</span>
                                        <span className="text-[13px] text-muted-foreground">Например VIN: одно значение не может быть в двух действующих договорах</span>
                                    </span>
                                </label>
                            )}
                            <label className="flex items-start gap-2.5 border px-3.5 py-3">
                                <Checkbox className="mt-0.5" checked={form.isSensitive} onCheckedChange={(v) => setForm({ ...form, isSensitive: v === true })} />
                                <span className="flex flex-col gap-0.5">
                                    <span className="text-sm font-medium">Чувствительные данные</span>
                                    <span className="text-[13px] text-muted-foreground">Партнёр и роли без права pii.read увидят значение скрытым</span>
                                </span>
                            </label>
                        </fieldset>
    </>;

    return standalone ? (
        <FormPage title={title} crumbs={[{ label: "Каталог" }, { label: "Характеристики", to: "/catalog/characteristics" }]}
            onSubmit={readOnly ? undefined : submit} footer={footer}>
            <div className="flex max-w-[820px] flex-col gap-4 border bg-card p-4">{controls}</div>
        </FormPage>
    ) : (
        <EditDrawer open={characteristic !== null} onClose={() => onClose()} title={title} width={560} formSubmit={submit} footer={footer}>
            {controls}
        </EditDrawer>
    );
}
