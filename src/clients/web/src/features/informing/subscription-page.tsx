import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Plus, Trash2, Upload, X } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Textarea } from "@/components/ui/textarea";
import { Breadcrumbs } from "@/components/common/page";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { useProducts } from "@/features/products/api";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useTemplateList, useTemplateListFiles } from "@/api/generated/informing/informing";
import type { AttachmentKind, ConditionRow, EventDto, FieldDto, InformingEvent, PreviewDto } from "@/api/generated/model";
import {
    attachmentLabels,
    describeWhen,
    modeLabels,
    opLabels,
    plural,
    useCatalog,
    useFileMutations,
    useSubscription,
    useSubscriptionMutations,
    type ConditionOp,
    type SubscriptionForm,
} from "./api";
import { useCanManageInforming } from "./subscriptions-page";

const ops: ConditionOp[] = ["eq", "ne", "gt", "ge", "lt", "le"];

function blank(definition: EventDto | undefined): SubscriptionForm {
    return {
        name: "",
        event: definition?.event ?? "PaymentDue",
        enabled: true,
        offsetDays: definition?.timing === "Dated" ? -1 : 0,
        workingDaysOnly: false,
        mode: definition?.timing === "Dated" ? "Batch" : "Urgent",
        productIds: [],
        conditions: (definition?.defaultConditions ?? []).map((c) => ({ ...c })),
        formula: null,
        templateId: 0,
        attachments: [],
        repeatEveryDays: null,
        repeatTimes: null,
        version: 0,
    };
}

const symbols: Record<string, string> = { eq: "=", ne: "!=", gt: ">", ge: ">=", lt: "<", le: "<=" } satisfies Record<ConditionOp, string>;

/** The builder's line as the formula engine reads it; the same text the server builds (ConditionFormula). */
function line(row: ConditionRow, field: FieldDto | undefined): string {
    const op = symbols[row.op];
    const value = field?.type === "String" ? `'${row.value.replace(/'/g, "\\'")}'` : field?.type === "Decimal" ? row.value.replace(",", ".") : row.value;
    return `([${row.field}] ${op} ${value})`;
}

function valueText(row: ConditionRow, field: FieldDto | undefined): string {
    if (!field) return row.value;
    if (field.type === "Boolean") return row.value === "true" ? "да" : "нет";
    return field.options?.find((o) => o.code === row.value)?.name ?? row.value;
}

/** «Читается так»: the subscription in one sentence. */
function readout(value: SubscriptionForm, definition: EventDto | undefined, templateName: string | undefined, productNames: Map<number, string>): string {
    if (!definition) return "";
    const parts = [describeWhen(definition, value.offsetDays, value.workingDaysOnly && definition.timing === "Dated")];
    parts.push(value.productIds.length === 0 ? "по договорам всех продуктов" : `по договорам продуктов ${value.productIds.map((id) => `«${productNames.get(id) ?? id}»`).join(", ")}`);
    if (value.formula?.trim()) parts.push(`если ${value.formula.trim()}`);
    else if (value.conditions.length > 0) {
        parts.push(
            "если " +
                value.conditions
                    .map((c) => {
                        const field = definition.fields.find((f) => f.name === c.field);
                        return field?.type === "Boolean" && c.op === "eq" ? `${field.label.toLowerCase()}: ${valueText(c, field)}` : `${field?.label.toLowerCase() ?? c.field} ${opLabels[c.op]} ${valueText(c, field)}`;
                    })
                    .join(" и "),
        );
    }
    let text = parts.join(", ");
    text += value.mode === "Urgent" ? ", сразу отправить" : ", поставить в пакетную рассылку";
    text += ` письмо клиенту${templateName ? ` «${templateName}»` : ""}`;
    if (value.attachments.length > 0) text += ` с вложениями: ${value.attachments.map((a) => `${attachmentLabels[a.kind].toLowerCase()} (${a.kind === "File" ? "файл" : a.format.toUpperCase()})`).join(", ")}`;
    if (value.repeatEveryDays && value.repeatTimes) {
        text += `. Повторять каждые ${value.repeatEveryDays} ${plural(value.repeatEveryDays, "день", "дня", "дней")}, не больше ${value.repeatTimes} ${plural(value.repeatTimes, "раза", "раз", "раз")}, пока условия выполняются`;
    }
    return text + ".";
}

function Section({ n, title, note, children }: { n: number; title: string; note?: string; children: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-3 rounded-[10px] border p-5" aria-label={title}>
            <h2 className="flex items-baseline gap-2 text-[15px] font-semibold">
                <span className="text-muted-foreground tabular">{n}</span>
                {title}
                {note && <span className="text-xs font-normal text-muted-foreground">{note}</span>}
            </h2>
            {children}
        </section>
    );
}

function Choice({ checked, onSelect, title, text, disabled }: { checked: boolean; onSelect: () => void; title: string; text: string; disabled?: boolean }) {
    return (
        <button
            type="button"
            role="radio"
            aria-checked={checked}
            disabled={disabled}
            onClick={onSelect}
            className={cn("flex flex-1 flex-col gap-1 rounded-lg border p-3 text-left disabled:opacity-60", checked ? "border-selected ring-1 ring-selected" : "hover:bg-accent")}
        >
            <span className="text-sm font-medium">{title}</span>
            <span className="text-xs text-muted-foreground">{text}</span>
        </button>
    );
}

function ConditionEditor({
    row,
    definition,
    error,
    disabled,
    onChange,
    onRemove,
}: {
    row: ConditionRow;
    definition: EventDto;
    error?: string[];
    disabled: boolean;
    onChange: (row: ConditionRow) => void;
    onRemove: () => void;
}) {
    const fields = definition.fields.filter((f) => f.type !== "Date");
    const field = fields.find((f) => f.name === row.field);
    const allowed: ConditionOp[] = field?.type === "Decimal" ? ops : ["eq", "ne"];
    const groups = [...new Set(fields.map((f) => f.group))];
    const pick = (name: string) => {
        const next = fields.find((f) => f.name === name)!;
        onChange({ field: name, op: "eq", value: next.type === "Boolean" ? "false" : (next.options?.[0]?.code ?? "") });
    };
    return (
        <div className="flex flex-col gap-1">
            <div className="flex items-center gap-2" data-testid="condition-row">
                <NativeSelect aria-label="Поле" className="w-72" value={row.field} disabled={disabled} onChange={(e) => pick(e.target.value)}>
                    {!field && <option value={row.field}>{row.field}</option>}
                    {groups.map((g) => (
                        <optgroup key={g} label={g}>
                            {fields
                                .filter((f) => f.group === g)
                                .map((f) => (
                                    <option key={f.name} value={f.name}>
                                        {f.label}
                                    </option>
                                ))}
                        </optgroup>
                    ))}
                </NativeSelect>
                <NativeSelect aria-label="Сравнение" className="w-36" value={row.op} disabled={disabled} onChange={(e) => onChange({ ...row, op: e.target.value })}>
                    {allowed.map((op) => (
                        <option key={op} value={op}>
                            {opLabels[op]}
                        </option>
                    ))}
                </NativeSelect>
                {field?.type === "Boolean" ? (
                    <NativeSelect aria-label="Значение" className="w-40" value={row.value} disabled={disabled} onChange={(e) => onChange({ ...row, value: e.target.value })}>
                        <option value="true">да</option>
                        <option value="false">нет</option>
                    </NativeSelect>
                ) : field?.options ? (
                    <NativeSelect aria-label="Значение" className="w-48" value={row.value} disabled={disabled} onChange={(e) => onChange({ ...row, value: e.target.value })}>
                        {field.options.map((o) => (
                            <option key={o.code} value={o.code}>
                                {o.name}
                            </option>
                        ))}
                    </NativeSelect>
                ) : (
                    <Input
                        aria-label="Значение"
                        className="w-48"
                        value={row.value}
                        disabled={disabled}
                        inputMode={field?.type === "Decimal" ? "decimal" : undefined}
                        onChange={(e) => onChange({ ...row, value: e.target.value })}
                    />
                )}
                {!disabled && (
                    <Button variant="ghost" size="icon" aria-label="Убрать условие" onClick={onRemove}>
                        <X aria-hidden />
                    </Button>
                )}
            </div>
            {error && (
                <p role="alert" className="text-xs text-destructive">
                    {error.join(" ")}
                </p>
            )}
        </div>
    );
}

function PreviewPanel({ value, errors, disabled }: { value: SubscriptionForm; errors: Record<string, string[]>; disabled: boolean }) {
    const { preview, test } = useSubscriptionMutations();
    const { me } = useSession();
    const [contract, setContract] = React.useState("");
    const [email, setEmail] = React.useState("");
    const [result, setResult] = React.useState<PreviewDto | null>(null);
    const [full, setFull] = React.useState(false);
    const valueKey = JSON.stringify(value);
    React.useEffect(() => setResult(null), [valueKey]);
    const run = () => preview.mutate({ subscription: value, contract: contract.trim() }, { onSuccess: setResult });

    return (
        <div className="flex flex-col gap-3 rounded-[10px] border p-4" aria-label="Проверка на договоре">
            <h2 className="text-sm font-semibold">Проверка на договоре</h2>
            <form
                className="flex gap-2"
                onSubmit={(e) => {
                    e.preventDefault();
                    if (contract.trim()) run();
                }}
            >
                <Input aria-label="Номер договора" placeholder="Номер договора" value={contract} onChange={(e) => setContract(e.target.value)} />
                <Button type="submit" variant="outline" pending={preview.isPending} disabled={!contract.trim() || !value.templateId}>
                    Проверить
                </Button>
            </form>
            {!value.templateId && <p className="text-xs text-muted-foreground">Выберите шаблон письма, чтобы проверить подписку.</p>}
            <ErrorBanner error={preview.error instanceof ApiError && Object.keys(errors).length > 0 ? null : preview.error} />
            {result && (
                <div className="flex flex-col gap-2 text-[13px]" data-testid="preview">
                    <div className="font-medium">
                        Договор {result.contractNumber} · {result.clientName}
                    </div>
                    {result.occurrence && <div className="text-muted-foreground">Событие для проверки: {result.occurrence}</div>}
                    {!result.coversProduct && <div className="text-amber-700">Продукт договора не входит в подписку: письмо по нему не уйдёт.</div>}
                    {result.problem && <div className="text-amber-700">{result.problem}</div>}
                    {result.holds !== null || result.error ? (
                        <div className={cn("rounded-md px-2.5 py-1.5", result.error ? "bg-red-50 text-red-800" : result.holds ? "bg-green-50 text-green-800" : "bg-zinc-100 text-zinc-700")}>
                            {result.error ? `Условие не вычисляется: ${result.error}` : result.holds ? "Условие выполняется: письмо уйдёт." : "Условие не выполняется: письмо будет пропущено."}
                        </div>
                    ) : null}
                    {result.subject && (
                        <div className="flex flex-col gap-1 rounded-md border bg-zinc-50 p-3">
                            <div className="text-xs text-muted-foreground">Кому: {result.recipient ?? "нет адреса"}</div>
                            <div className="font-medium">{result.subject}</div>
                            <div className={cn("whitespace-pre-wrap", !full && "line-clamp-6")}>{result.body}</div>
                            <button type="button" className="self-start text-xs underline" onClick={() => setFull(!full)}>
                                {full ? "Свернуть" : "Показать письмо целиком"}
                            </button>
                            {result.attachments.length > 0 && <div className="text-xs text-muted-foreground">Вложения: {result.attachments.join(", ")}</div>}
                        </div>
                    )}
                    {result.values.length > 0 && (
                        <details>
                            <summary className="cursor-pointer text-xs text-muted-foreground">Значения полей</summary>
                            <dl className="mt-2 grid grid-cols-[1fr_auto] gap-x-3 gap-y-1">
                                {result.values.map((v) => (
                                    <React.Fragment key={v.name}>
                                        <dt className="text-muted-foreground">{v.label}</dt>
                                        <dd className="text-right tabular">{v.value || "—"}</dd>
                                    </React.Fragment>
                                ))}
                            </dl>
                        </details>
                    )}
                    {!disabled && result.subject && (
                        <form
                            className="flex gap-2 border-t pt-3"
                            onSubmit={(e) => {
                                e.preventDefault();
                                test.mutate(
                                    { data: { subscription: value, contract: contract.trim(), email: email.trim() } },
                                    { onSuccess: () => toast.success(`Тестовое письмо отправлено на ${email.trim()}`) },
                                );
                            }}
                        >
                            <Input aria-label="Адрес для теста" placeholder={me?.userName ? `${me.userName}@…` : "Адрес для теста"} value={email} onChange={(e) => setEmail(e.target.value)} />
                            <Button type="submit" variant="outline" pending={test.isPending} disabled={!email.trim()}>
                                Тест
                            </Button>
                        </form>
                    )}
                    <ErrorBanner error={test.error} />
                </div>
            )}
        </div>
    );
}

/**
 * One subscription (Информирование → подписка): when the letter goes, for which products, on which condition, with
 * which template and files, whether it repeats. The aside reads it back in words and checks it on a real contract.
 */
export function SubscriptionPage({ subscriptionId, productId }: { subscriptionId?: number; productId?: number }) {
    const catalog = useCatalog();
    const stored = useSubscription(subscriptionId);
    if (catalog.error || stored.error) {
        return (
            <div className="p-6">
                <ErrorBanner error={catalog.error ?? stored.error} />
            </div>
        );
    }
    if (!catalog.data || (subscriptionId !== undefined && !stored.data)) {
        return (
            <div className="flex flex-col gap-3 p-6">
                <Skeleton className="h-8 w-96" />
                <Skeleton className="h-96" />
            </div>
        );
    }
    const initial = stored.data
        ? { ...stored.data, version: stored.data.version }
        : { ...blank(catalog.data.events.find((e) => e.event === "PaymentDue")), productIds: productId ? [productId] : [] };
    return <SubscriptionEditor key={`${subscriptionId ?? "new"}:${stored.data?.version ?? 0}`} id={subscriptionId} initial={initial} events={catalog.data.events} />;
}

function SubscriptionEditor({ id, initial, events }: { id?: number; initial: SubscriptionForm; events: EventDto[] }) {
    const navigate = useNavigate();
    const canManage = useCanManageInforming();
    const readOnly = !canManage;
    const [value, setValue] = React.useState<SubscriptionForm>(initial);
    const [formulaMode, setFormulaMode] = React.useState(!!initial.formula);
    const [deleting, setDeleting] = React.useState(false);
    const { create, update, remove } = useSubscriptionMutations();
    const templates = useTemplateList();
    const files = useTemplateListFiles();
    const { upload } = useFileMutations();
    const products = useProducts();
    const functions = useCatalog().data?.functions ?? [];
    const fileInput = React.useRef<HTMLInputElement>(null);
    const definition = events.find((e) => e.event === value.event)!;
    const save = id === undefined ? create : update;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const productNames = new Map((products.data ?? []).map((p) => [p.id, p.name]));
    const template = templates.data?.find((t) => t.id === value.templateId);
    const set = (patch: Partial<SubscriptionForm>) => setValue((v) => ({ ...v, ...patch }));
    const dated = definition.timing === "Dated";
    const before = value.offsetDays < 0 ? "before" : value.offsetDays > 0 ? "after" : "on";

    const changeEvent = (event: InformingEvent) => {
        const next = events.find((e) => e.event === event)!;
        const keep = value.conditions.filter((c) => next.fields.some((f) => f.name === c.field));
        set({
            event,
            offsetDays: next.timing === "Dated" ? (definition.timing === "Dated" ? value.offsetDays : -1) : 0,
            mode: next.timing === "Dated" ? value.mode : "Urgent",
            conditions: keep.length > 0 || value.conditions.length > 0 ? keep : next.defaultConditions.map((c) => ({ ...c })),
            repeatEveryDays: next.timing === "Dated" ? value.repeatEveryDays : null,
            repeatTimes: next.timing === "Dated" ? value.repeatTimes : null,
            workingDaysOnly: next.timing === "Dated" && value.workingDaysOnly,
        });
    };

    const submit = () => {
        const body = { ...value, formula: formulaMode ? value.formula : null };
        if (id === undefined) {
            create.mutate({ data: body }, {
                onSuccess: (s) => {
                    toast.success(`Подписка «${s.name}» создана`);
                    void navigate({ to: "/informing/subscriptions/$subscriptionId", params: { subscriptionId: String(s.id) } });
                },
            });
        } else {
            update.mutate({ id, data: body }, { onSuccess: (s) => toast.success(`Подписка «${s.name}» сохранена`) });
        }
    };

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Администрирование" }, { label: "Информирование", to: "/informing" }, { label: id === undefined ? "Новая подписка" : initial.name }]} />
            <div className="flex items-center justify-between gap-4 px-6 pt-5 pb-4">
                <div className="flex items-center gap-3">
                    <h1 className="text-[22px] font-semibold tracking-tight">{id === undefined ? "Новая подписка" : initial.name}</h1>
                    <label className="flex items-center gap-2 text-[13px]">
                        <Switch checked={value.enabled} disabled={readOnly} onCheckedChange={(enabled) => set({ enabled })} aria-label="Подписка включена" />
                        {value.enabled ? "Включена" : "Выключена"}
                    </label>
                </div>
                {!readOnly && (
                    <div className="flex items-center gap-2">
                        {id !== undefined && (
                            <Button variant="ghost" className="text-destructive" onClick={() => setDeleting(true)}>
                                <Trash2 aria-hidden /> Удалить
                            </Button>
                        )}
                        <Button variant="outline" asChild>
                            <Link to="/informing">Отмена</Link>
                        </Button>
                        <Button pending={save.isPending} onClick={submit}>
                            Сохранить
                        </Button>
                    </div>
                )}
            </div>
            <div className="grid grid-cols-[minmax(0,1fr)_360px] gap-6 px-6 pb-8">
                <div className="flex flex-col gap-4">
                    <ErrorBanner error={save.error} />
                    <Field label="Название" htmlFor="name" error={errors.name}>
                        <Input id="name" value={value.name} disabled={readOnly} onChange={(e) => set({ name: e.target.value })} placeholder="Напоминание об оплате" />
                    </Field>

                    <Section n={1} title="Когда отправлять">
                        <div className="grid grid-cols-2 gap-4">
                            <Field label="Событие" htmlFor="event" hint={definition.description} error={errors.event}>
                                <NativeSelect id="event" value={value.event} disabled={readOnly} onChange={(e) => changeEvent(e.target.value as InformingEvent)}>
                                    <optgroup label="Сразу при событии">
                                        {events
                                            .filter((e) => e.timing === "Instant")
                                            .map((e) => (
                                                <option key={e.event} value={e.event}>
                                                    {e.name}
                                                </option>
                                            ))}
                                    </optgroup>
                                    <optgroup label="По дате">
                                        {events
                                            .filter((e) => e.timing === "Dated")
                                            .map((e) => (
                                                <option key={e.event} value={e.event}>
                                                    {e.name}
                                                </option>
                                            ))}
                                    </optgroup>
                                </NativeSelect>
                            </Field>
                            {dated && (
                                <Field label={`Относительно ${definition.dateLabel}`} error={errors.offsetDays}>
                                    <div className="flex items-center gap-2">
                                        <NativeSelect
                                            aria-label="До или после"
                                            className="w-32"
                                            value={before}
                                            disabled={readOnly}
                                            onChange={(e) => {
                                                const days = Math.abs(value.offsetDays) || 1;
                                                set({ offsetDays: e.target.value === "before" ? -days : e.target.value === "after" ? days : 0 });
                                            }}
                                        >
                                            <option value="before">За</option>
                                            <option value="on">В день</option>
                                            <option value="after">Через</option>
                                        </NativeSelect>
                                        {before !== "on" && (
                                            <>
                                                <Input
                                                    aria-label="Дней"
                                                    className="w-20 text-right"
                                                    inputMode="numeric"
                                                    value={Math.abs(value.offsetDays)}
                                                    disabled={readOnly}
                                                    onChange={(e) => {
                                                        const days = Math.max(0, Number(e.target.value.replace(/\D/g, "")) || 0);
                                                        set({ offsetDays: before === "before" ? -days : days });
                                                    }}
                                                />
                                                <span className="text-[13px] text-muted-foreground">{before === "before" ? "дн. до" : "дн. после"}</span>
                                            </>
                                        )}
                                    </div>
                                </Field>
                            )}
                        </div>
                        <div className="flex flex-col gap-2">
                            <Label>Режим отправки</Label>
                            <div className="flex gap-3" role="radiogroup" aria-label="Режим отправки">
                                <Choice
                                    checked={value.mode === "Urgent"}
                                    disabled={readOnly}
                                    onSelect={() => set({ mode: "Urgent" })}
                                    title={modeLabels.Urgent}
                                    text={dated ? "Письмо уходит в день отправки с 9:00. Для важного." : "Письмо уходит сразу, как наступило событие: договор заключён, платёж получен."}
                                />
                                <Choice
                                    checked={value.mode === "Batch"}
                                    disabled={readOnly}
                                    onSelect={() => set({ mode: "Batch" })}
                                    title={modeLabels.Batch}
                                    text="Письмо копится и уходит в ближайшую рассылку по расписанию из настроек. Для напоминаний и плановых писем."
                                />
                            </div>
                        </div>
                        {dated && (
                            <label className="flex items-center gap-2 text-[13px]">
                                <Checkbox checked={value.workingDaysOnly} disabled={readOnly} onCheckedChange={(c) => set({ workingDaysOnly: c === true })} />
                                Считать по рабочим дням: выходной или праздник сдвигает письмо на предыдущий рабочий день
                            </label>
                        )}
                    </Section>

                    <Section n={2} title="Для каких продуктов">
                        <div className="flex gap-3" role="radiogroup" aria-label="Продукты">
                            <Choice
                                checked={value.productIds.length === 0}
                                disabled={readOnly}
                                onSelect={() => set({ productIds: [] })}
                                title="Все продукты"
                                text="Подписка общая, новые продукты подхватывают её сами. Отключить её для продукта можно на его странице."
                            />
                            <Choice
                                checked={value.productIds.length > 0}
                                disabled={readOnly || !products.data?.length}
                                onSelect={() => value.productIds.length === 0 && products.data?.[0] && set({ productIds: [products.data[0].id] })}
                                title="Выбранные продукты"
                                text="Только договоры этих продуктов, любой их версии."
                            />
                        </div>
                        {value.productIds.length > 0 && (
                            <div className="flex flex-wrap items-center gap-2" aria-label="Выбранные продукты">
                                {value.productIds.map((pid) => (
                                    <Badge key={pid} variant="outline" className="h-7 gap-1.5 px-2.5 text-[13px] font-normal">
                                        {productNames.get(pid) ?? `Продукт ${pid}`}
                                        {!readOnly && value.productIds.length > 1 && (
                                            <button type="button" aria-label={`Убрать ${productNames.get(pid) ?? pid}`} onClick={() => set({ productIds: value.productIds.filter((x) => x !== pid) })}>
                                                <X className="size-3.5" aria-hidden />
                                            </button>
                                        )}
                                    </Badge>
                                ))}
                                {!readOnly && (
                                    <NativeSelect
                                        aria-label="Добавить продукт"
                                        dense
                                        className="w-56"
                                        value=""
                                        onChange={(e) => e.target.value && set({ productIds: [...value.productIds, Number(e.target.value)] })}
                                    >
                                        <option value="">+ Продукт</option>
                                        {(products.data ?? [])
                                            .filter((p) => !value.productIds.includes(p.id))
                                            .map((p) => (
                                                <option key={p.id} value={p.id}>
                                                    {p.name}
                                                </option>
                                            ))}
                                    </NativeSelect>
                                )}
                            </div>
                        )}
                    </Section>

                    <Section n={3} title="Условия отправки" note="проверяются в момент отправки">
                        {formulaMode ? (
                            <Field
                                label="Формула"
                                htmlFor="formula"
                                error={errors.formula ?? errors.conditions}
                                hint={`Логическое выражение, как в формулах продукта: [поле], and, or, not, ${functions.join(", ")}. Пустое значение поля требует coalesce().`}
                            >
                                <Textarea
                                    id="formula"
                                    className="min-h-20 font-mono text-[13px]"
                                    value={value.formula ?? ""}
                                    disabled={readOnly}
                                    onChange={(e) => set({ formula: e.target.value })}
                                />
                            </Field>
                        ) : (
                            <div className="flex flex-col gap-2">
                                {value.conditions.length === 0 && <p className="text-[13px] text-muted-foreground">Без условий: письмо уходит при каждом событии.</p>}
                                {value.conditions.map((c, i) => (
                                    <ConditionEditor
                                        key={i}
                                        row={c}
                                        definition={definition}
                                        disabled={readOnly}
                                        error={errors[`conditions[${i}]`]}
                                        onChange={(row) => set({ conditions: value.conditions.map((x, j) => (j === i ? row : x)) })}
                                        onRemove={() => set({ conditions: value.conditions.filter((_, j) => j !== i) })}
                                    />
                                ))}
                                {errors.conditions && (
                                    <p role="alert" className="text-xs text-destructive">
                                        {errors.conditions.join(" ")}
                                    </p>
                                )}
                            </div>
                        )}
                        {!readOnly && (
                            <div className="flex items-center gap-2">
                                {!formulaMode && (
                                    <Button
                                        variant="dashed"
                                        size="sm"
                                        onClick={() => {
                                            const field = definition.fields.find((f) => f.type !== "Date")!;
                                            set({ conditions: [...value.conditions, { field: field.name, op: "eq", value: field.type === "Boolean" ? "false" : (field.options?.[0]?.code ?? "") }] });
                                        }}
                                    >
                                        <Plus aria-hidden /> Условие
                                    </Button>
                                )}
                                <Button
                                    variant="ghost"
                                    size="sm"
                                    onClick={() => {
                                        if (!formulaMode) {
                                            const text = value.conditions.map((c) => line(c, definition.fields.find((f) => f.name === c.field))).join(" and ");
                                            set({ formula: text });
                                        } else {
                                            set({ formula: null });
                                        }
                                        setFormulaMode(!formulaMode);
                                    }}
                                >
                                    {formulaMode ? "Вернуться к конструктору" : "Написать формулой"}
                                </Button>
                            </div>
                        )}
                        <p className="text-xs text-muted-foreground">
                            Условия связаны «и». Если условие не выполнено в момент отправки, письмо не уходит, а в журнале появляется запись «Пропущено» с причиной.
                        </p>
                    </Section>

                    <Section n={4} title="Кому">
                        <p className="text-[13px]">Клиент договора, основной e-mail из карточки лица.</p>
                        <p className="text-xs text-muted-foreground">Рассылка идёт только клиентам. У клиента нет e-mail: письмо пропускается с причиной «нет адреса».</p>
                    </Section>

                    <Section n={5} title="Письмо и вложения">
                        <Field label="Шаблон письма" htmlFor="template" error={errors.templateId}>
                            <div className="flex items-center gap-3">
                                <NativeSelect id="template" className="w-96" value={value.templateId || ""} disabled={readOnly} onChange={(e) => set({ templateId: Number(e.target.value) || 0 })}>
                                    <option value="">Выберите шаблон</option>
                                    {(templates.data ?? []).map((t) => (
                                        <option key={t.id} value={t.id}>
                                            {t.name}
                                        </option>
                                    ))}
                                </NativeSelect>
                                {template ? (
                                    <Link to="/informing/templates/$templateId" params={{ templateId: String(template.id) }} className="text-[13px] underline">
                                        Открыть шаблон
                                    </Link>
                                ) : (
                                    !readOnly && (
                                        <Link to="/informing/templates/new" className="text-[13px] underline">
                                            Новый шаблон
                                        </Link>
                                    )
                                )}
                            </div>
                        </Field>
                        <div className="flex flex-col gap-2" aria-label="Вложения">
                            {value.attachments.map((a, i) => (
                                <div key={i} className="flex flex-col gap-1">
                                    <div className="flex items-center gap-2" data-testid="attachment-row">
                                        <NativeSelect
                                            aria-label="Вложение"
                                            className="w-56"
                                            value={a.kind}
                                            disabled={readOnly}
                                            onChange={(e) => {
                                                const kind = e.target.value as AttachmentKind;
                                                set({
                                                    attachments: value.attachments.map((x, j) =>
                                                        j === i ? { kind, format: kind === "File" ? "Pdf" : x.format, fileId: kind === "File" ? (files.data?.[0]?.id ?? null) : null } : x,
                                                    ),
                                                });
                                            }}
                                        >
                                            {(Object.keys(attachmentLabels) as AttachmentKind[]).map((k) => (
                                                <option key={k} value={k}>
                                                    {attachmentLabels[k]}
                                                </option>
                                            ))}
                                        </NativeSelect>
                                        {a.kind === "File" ? (
                                            <NativeSelect
                                                aria-label="Файл"
                                                className="w-72"
                                                value={a.fileId ?? ""}
                                                disabled={readOnly}
                                                onChange={(e) => set({ attachments: value.attachments.map((x, j) => (j === i ? { ...x, fileId: Number(e.target.value) || null } : x)) })}
                                            >
                                                <option value="">Выберите файл</option>
                                                {(files.data ?? []).map((f) => (
                                                    <option key={f.id} value={f.id}>
                                                        {f.name}
                                                    </option>
                                                ))}
                                            </NativeSelect>
                                        ) : (
                                            <NativeSelect
                                                aria-label="Формат"
                                                className="w-28"
                                                value={a.format}
                                                disabled={readOnly}
                                                onChange={(e) => set({ attachments: value.attachments.map((x, j) => (j === i ? { ...x, format: e.target.value as "Docx" | "Pdf" } : x)) })}
                                            >
                                                <option value="Pdf">PDF</option>
                                                <option value="Docx">DOCX</option>
                                            </NativeSelect>
                                        )}
                                        {!readOnly && (
                                            <Button variant="ghost" size="icon" aria-label="Убрать вложение" onClick={() => set({ attachments: value.attachments.filter((_, j) => j !== i) })}>
                                                <X aria-hidden />
                                            </Button>
                                        )}
                                    </div>
                                    {errors[`attachments[${i}]`] && (
                                        <p role="alert" className="text-xs text-destructive">
                                            {errors[`attachments[${i}]`].join(" ")}
                                        </p>
                                    )}
                                </div>
                            ))}
                            {errors.attachments && (
                                <p role="alert" className="text-xs text-destructive">
                                    {errors.attachments.join(" ")}
                                </p>
                            )}
                            {!readOnly && (
                                <div className="flex items-center gap-2">
                                    <Button variant="dashed" size="sm" onClick={() => set({ attachments: [...value.attachments, { kind: "Schedule", format: "Pdf", fileId: null }] })}>
                                        <Plus aria-hidden /> Документ договора
                                    </Button>
                                    <Button variant="dashed" size="sm" pending={upload.isPending} onClick={() => fileInput.current?.click()}>
                                        <Upload aria-hidden /> Загрузить файл
                                    </Button>
                                    <input
                                        ref={fileInput}
                                        type="file"
                                        className="hidden"
                                        aria-label="Файл для вложения"
                                        accept=".pdf,.docx,.xlsx,.jpg,.jpeg,.png"
                                        onChange={(e) => {
                                            const file = e.target.files?.[0];
                                            e.target.value = "";
                                            if (file) upload.mutate(file, { onSuccess: (f) => set({ attachments: [...value.attachments, { kind: "File", format: "Pdf", fileId: f.id }] }) });
                                        }}
                                    />
                                </div>
                            )}
                            <ErrorBanner error={upload.error} />
                        </div>
                        <p className="text-xs text-muted-foreground">
                            Документ договора печатается в момент отправки по шаблону печатной формы продукта (договор, допсоглашение, график) или из данных лицевого
                            счёта (акт сверки с даты договора по день отправки). Загруженный файл прикладывается как есть.
                        </p>
                    </Section>

                    {dated && (
                        <Section n={6} title="Повторы">
                            <label className="flex flex-wrap items-center gap-2 text-[13px]">
                                <Checkbox
                                    checked={value.repeatEveryDays !== null}
                                    disabled={readOnly}
                                    onCheckedChange={(c) => set(c === true ? { repeatEveryDays: 3, repeatTimes: 2 } : { repeatEveryDays: null, repeatTimes: null })}
                                    aria-label="Повторять"
                                />
                                Повторять каждые
                                <Input
                                    aria-label="Каждые дней"
                                    className="h-8 w-16 text-right"
                                    value={value.repeatEveryDays ?? ""}
                                    disabled={readOnly || value.repeatEveryDays === null}
                                    onChange={(e) => set({ repeatEveryDays: Number(e.target.value.replace(/\D/g, "")) || 1 })}
                                />
                                дн., не больше
                                <Input
                                    aria-label="Повторов"
                                    className="h-8 w-16 text-right"
                                    value={value.repeatTimes ?? ""}
                                    disabled={readOnly || value.repeatEveryDays === null}
                                    onChange={(e) => set({ repeatTimes: Number(e.target.value.replace(/\D/g, "")) || 1 })}
                                />
                                раз, пока условия выполняются
                            </label>
                            {(errors.repeatEveryDays || errors.repeatTimes) && (
                                <p role="alert" className="text-xs text-destructive">
                                    {[...(errors.repeatEveryDays ?? []), ...(errors.repeatTimes ?? [])].join(" ")}
                                </p>
                            )}
                            <p className="text-xs text-muted-foreground">Повтор уходит, только если предыдущее письмо отправлено и условие ещё выполняется: оплаченный платёж повторов не получит.</p>
                        </Section>
                    )}
                </div>
                <aside className="sticky top-4 flex flex-col gap-4 self-start">
                    <div className="flex flex-col gap-2 rounded-[10px] border bg-zinc-50 p-4" aria-label="Читается так">
                        <h2 className="text-sm font-semibold">Читается так</h2>
                        <p className="text-[13px] leading-relaxed" data-testid="readout">
                            {readout({ ...value, formula: formulaMode ? value.formula : null }, definition, template?.name, productNames)}
                        </p>
                    </div>
                    <PreviewPanel value={{ ...value, formula: formulaMode ? value.formula : null }} errors={errors} disabled={readOnly} />
                </aside>
            </div>
            <Dialog open={deleting} onOpenChange={setDeleting}>
                <DialogContent>
                    <DialogHeader>
                        <DialogTitle>Удалить подписку «{initial.name}»?</DialogTitle>
                        <DialogDescription>Новые письма по ней не появятся, письма в очереди будут пропущены. Журнал отправленных писем останется.</DialogDescription>
                    </DialogHeader>
                    <ErrorBanner error={remove.error} />
                    <DialogFooter>
                        <Button variant="outline" onClick={() => setDeleting(false)}>
                            Отмена
                        </Button>
                        <Button
                            variant="destructive"
                            pending={remove.isPending}
                            onClick={() => remove.mutate({ id: id! }, { onSuccess: () => (toast.success("Подписка удалена"), void navigate({ to: "/informing" })) })}
                        >
                            Удалить
                        </Button>
                    </DialogFooter>
                </DialogContent>
            </Dialog>
        </div>
    );
}
