import { Card } from "antd";
import { FormPage } from "@/components/common/form-page";
import { useUnsavedForm } from "@/lib/use-unsaved-form";
import * as React from "react";
import { Link } from "@tanstack/react-router";
import { Plus, Trash2, Upload, X } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Textarea } from "@/components/ui/textarea";
import { Modal } from "@/components/common/modal";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { useProducts } from "@/features/products/api";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { useLetterGetSettings, useTemplateList, useTemplateListFiles } from "@/api/generated/informing/informing";
import type { AttachmentKind, ConditionRow, DeliveryMode, EventDto, FieldDto, InformingEvent, PreviewDto } from "@/api/generated/model";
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
                <SelectField aria-label="Поле" className="w-72" value={row.field} disabled={disabled} onChange={(selection) => pick(selection)}>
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
                </SelectField>
                <SelectField aria-label="Сравнение" className="w-36" value={row.op} disabled={disabled} onChange={(selection) => onChange({ ...row, op: selection })}>
                    {allowed.map((op) => (
                        <option key={op} value={op}>
                            {opLabels[op]}
                        </option>
                    ))}
                </SelectField>
                {field?.type === "Boolean" ? (
                    <SelectField aria-label="Значение" className="w-40" value={row.value} disabled={disabled} onChange={(selection) => onChange({ ...row, value: selection })}>
                        <option value="true">да</option>
                        <option value="false">нет</option>
                    </SelectField>
                ) : field?.options ? (
                    <SelectField aria-label="Значение" className="w-48" value={row.value} disabled={disabled} onChange={(selection) => onChange({ ...row, value: selection })}>
                        {field.options.map((o) => (
                            <option key={o.code} value={o.code}>
                                {o.name}
                            </option>
                        ))}
                    </SelectField>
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
    const toast = useToast();
    const { preview, test } = useSubscriptionMutations();
    const { me } = useSession();
    const [contract, setContract] = React.useState("");
    const [email, setEmail] = React.useState("");
    const [result, setResult] = React.useState<PreviewDto | null>(null);
    const [full, setFull] = React.useState(false);
    const valueKey = JSON.stringify(value);
    React.useEffect(() => setResult(null), [valueKey]);
    const run = () => preview.mutate({ subscription: value, contract: contract.trim() }, { onSuccess: setResult });

    const sendTest = () =>
        test.mutate(
            { data: { subscription: value, contract: contract.trim(), email: email.trim() } },
            { onSuccess: () => toast.success(`Тестовое письмо отправлено на ${email.trim()}`) },
        );
    return (
        <div className="flex flex-col gap-3 border bg-card p-4" aria-label="Проверка на договоре">
            <h2 className="text-sm font-semibold">Проверка на договоре</h2>
            <div className="flex gap-2">
                <Input
                    aria-label="Номер договора"
                    placeholder="Номер договора"
                    value={contract}
                    onChange={(e) => setContract(e.target.value)}
                    onKeyDown={(e) => e.key === "Enter" && (e.preventDefault(), contract.trim() && value.templateId && run())}
                />
                <Button type="button" variant="outline" pending={preview.isPending} disabled={!contract.trim() || !value.templateId} onClick={run}>
                    Проверить
                </Button>
            </div>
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
                        <div className={cn("px-2.5 py-1.5", result.error ? "bg-red-50 text-red-800" : result.holds ? "bg-green-50 text-green-800" : "bg-zinc-100 text-zinc-700")}>
                            {result.error ? `Условие не вычисляется: ${result.error}` : result.holds ? "Условие выполняется: письмо уйдёт." : "Условие не выполняется: письмо будет пропущено."}
                        </div>
                    ) : null}
                    {result.subject && (
                        <div className="flex flex-col gap-1 border bg-zinc-50 p-3">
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
                        <div className="flex gap-2 border-t pt-3">
                            <Input
                                aria-label="Адрес для теста"
                                placeholder={me?.userName ? `${me.userName}@…` : "Адрес для теста"}
                                value={email}
                                onChange={(e) => setEmail(e.target.value)}
                                onKeyDown={(e) => e.key === "Enter" && (e.preventDefault(), email.trim() && sendTest())}
                            />
                            <Button type="button" variant="outline" pending={test.isPending} disabled={!email.trim()} onClick={sendTest}>
                                Тест
                            </Button>
                        </div>
                    )}
                    <ErrorBanner error={test.error} />
                </div>
            )}
        </div>
    );
}

function Group({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <Card variant="outlined" title={<h2 className="text-sm font-semibold">{title}</h2>} aria-label={title}>
            <div className="flex flex-col gap-3">{children}</div>
        </Card>
    );
}

function WhenCard({ checked, disabled, onSelect, children }: { checked: boolean; disabled?: boolean; onSelect: () => void; children: React.ReactNode }) {
    return (
        <label
            className={cn(
                "flex h-10 cursor-pointer items-center gap-3  border bg-card px-3.5 text-[13px]",
                checked && "border-selected ring-1 ring-selected",
                disabled && "cursor-default opacity-50",
            )}
        >
            <input type="radio" name="when" checked={checked} disabled={disabled} onChange={onSelect} />
            {children}
        </label>
    );
}

const repeatPresets = [1, 3, 7, 14];

/**
 * Design I2 «Подписка»: one modal with the name, the event and the template, when the letter goes, to whom, for which
 * contracts (products and the condition), the attachments and the subscription read back in words. The check on a real
 * contract opens under it.
 */
export function SubscriptionPage({ subscriptionId, productId, onClose }: { subscriptionId?: number; productId?: number; onClose: () => void }) {
    const catalog = useCatalog();
    const stored = useSubscription(subscriptionId);
    const loading = !catalog.data || (subscriptionId !== undefined && !stored.data);
    const error = catalog.error ?? stored.error;
    if (error || loading) {
        return (
            <FormPage title="Подписка" crumbs={[{ label: "Подписки", to: "/informing/subscriptions" }]} footer={<Button variant="outline" onClick={onClose}>Назад</Button>}>
                {error ? <ErrorBanner error={error} /> : <Skeleton className="h-96" />}
            </FormPage>
        );
    }
    const initial = stored.data
        ? { ...stored.data, version: stored.data.version }
        : { ...blank(catalog.data!.events.find((e) => e.event === "PaymentDue")), productIds: productId ? [productId] : [] };
    return <SubscriptionEditor key={`${subscriptionId ?? "new"}:${stored.data?.version ?? 0}`} id={subscriptionId} initial={initial} events={catalog.data!.events} onClose={onClose} />;
}

function SubscriptionEditor({ id, initial, events, onClose }: { id?: number; initial: SubscriptionForm; events: EventDto[]; onClose: () => void }) {
    const toast = useToast();
    const canManage = useCanManageInforming();
    const readOnly = !canManage;
    const [value, setValue] = React.useState<SubscriptionForm>(initial);
    const [formulaMode, setFormulaMode] = React.useState(!!initial.formula);
    const [deleting, setDeleting] = React.useState(false);
    const [checking, setChecking] = React.useState(false);
    const { create, update, remove } = useSubscriptionMutations();
    const templates = useTemplateList();
    const files = useTemplateListFiles();
    const settings = useLetterGetSettings();
    const { upload } = useFileMutations();
    const products = useProducts();
    const functions = useCatalog().data?.functions ?? [];
    const fileInput = React.useRef<HTMLInputElement>(null);
    const allowNavigation = useUnsavedForm(!readOnly && (JSON.stringify(value) !== JSON.stringify(initial) || formulaMode !== !!initial.formula));
    const definition = events.find((e) => e.event === value.event)!;
    const save = id === undefined ? create : update;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const productNames = new Map((products.data ?? []).map((p) => [p.id, p.name]));
    const template = templates.data?.find((t) => t.id === value.templateId);
    const set = (patch: Partial<SubscriptionForm>) => setValue((v) => ({ ...v, ...patch }));
    const dated = definition.timing === "Dated";
    const when = value.offsetDays < 0 ? "before" : value.offsetDays > 0 ? "after" : "now";
    const days = Math.abs(value.offsetDays);
    const batches = settings.data?.batchTimes.join(" и ") ?? "по расписанию";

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
            create.mutate({ data: body }, { onSuccess: (s) => (allowNavigation(), toast.success(`Подписка «${s.name}» создана`), onClose()) });
        } else {
            update.mutate({ id, data: body }, { onSuccess: (s) => (allowNavigation(), toast.success(`Подписка «${s.name}» сохранена`), onClose()) });
        }
    };

    const attachmentName = (a: SubscriptionForm["attachments"][number]) =>
        a.kind === "File" ? (files.data?.find((f) => f.id === a.fileId)?.name ?? "Файл") : `${attachmentLabels[a.kind]}.${a.format.toLowerCase()}`;

    return (
        <>
            <FormPage
                crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Подписки", to: "/informing/subscriptions" }]}
                title={id === undefined ? "Новая подписка" : "Подписка"}
                onSubmit={readOnly ? undefined : (event) => { event.preventDefault(); submit(); }}
                footer={
                    <div className="flex w-full items-center justify-between gap-3">
                        <label className="flex items-center gap-2.5 text-[13px]">
                            <Switch checked={value.enabled} disabled={readOnly} onCheckedChange={(enabled) => set({ enabled })} aria-label="Подписка включена" />
                            {value.enabled ? "Включена" : "Выключена"}
                        </label>
                        <div className="flex items-center gap-2">
                            {!readOnly && id !== undefined && (
                                <Button type="button" variant="ghost" className="text-destructive" onClick={() => setDeleting(true)}>
                                    <Trash2 aria-hidden /> Удалить
                                </Button>
                            )}
                            <Button type="button" variant="outline" onClick={onClose}>
                                {readOnly ? "Закрыть" : "Отмена"}
                            </Button>
                            {!readOnly && (
                                <Button type="submit" pending={save.isPending}>
                                    Сохранить
                                </Button>
                            )}
                        </div>
                    </div>
                }
            >
                <div className="flex flex-col gap-4">
                    <ErrorBanner error={save.error} />
                    <div className="grid grid-cols-[minmax(0,1.7fr)_minmax(0,1fr)_minmax(0,1fr)] gap-3">
                        <Field label="Название" htmlFor="name" error={errors.name}>
                            <Input id="name" value={value.name} disabled={readOnly} onChange={(e) => set({ name: e.target.value })} placeholder="Напоминание о платеже" />
                        </Field>
                        <Field label="Событие" htmlFor="event" error={errors.event}>
                            <SelectField id="event" value={value.event} disabled={readOnly} onChange={(selection) => changeEvent(selection as InformingEvent)}>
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
                            </SelectField>
                        </Field>
                        <Field label="Шаблон письма" htmlFor="template" error={errors.templateId}>
                            <SelectField id="template" value={value.templateId || ""} disabled={readOnly} onChange={(selection) => set({ templateId: Number(selection) || 0 })}>
                                <option value="">Выберите шаблон</option>
                                {(templates.data ?? []).map((t) => (
                                    <option key={t.id} value={t.id}>
                                        {t.name}
                                    </option>
                                ))}
                            </SelectField>
                            {template ? (
                                <Link to="/informing/templates/$templateId" params={{ templateId: String(template.id) }} className="text-xs underline">
                                    Открыть шаблон
                                </Link>
                            ) : (
                                !readOnly && (
                                    <Link to="/informing/templates/new" className="text-xs underline">
                                        Новый шаблон
                                    </Link>
                                )
                            )}
                        </Field>
                    </div>
                    <p className="-mt-2 text-xs text-muted-foreground">{definition.description}</p>

                    <Group title="Когда отправлять">
                        <div className="grid grid-cols-3 gap-3" role="radiogroup" aria-label="Когда отправлять">
                            <WhenCard checked={when === "now"} disabled={readOnly} onSelect={() => set({ offsetDays: 0 })}>
                                {dated ? `В день ${definition.dateLabel}` : "Сразу"}
                            </WhenCard>
                            <WhenCard checked={when === "before"} disabled={readOnly || !dated} onSelect={() => set({ offsetDays: -(days || 1) })}>
                                До события
                            </WhenCard>
                            <WhenCard checked={when === "after"} disabled={readOnly || !dated} onSelect={() => set({ offsetDays: days || 1 })}>
                                После события
                            </WhenCard>
                        </div>
                        <div className="grid grid-cols-4 gap-3">
                            <Field label={when === "after" ? "Через сколько дней" : "За сколько дней"} htmlFor="offset" error={errors.offsetDays}>
                                <Input
                                    id="offset"
                                    inputMode="numeric"
                                    value={when === "now" ? "" : days}
                                    placeholder={when === "now" ? "в день события" : undefined}
                                    disabled={readOnly || when === "now"}
                                    onChange={(e) => {
                                        const n = Math.max(1, Number(e.target.value.replace(/\D/g, "")) || 1);
                                        set({ offsetDays: when === "before" ? -n : n });
                                    }}
                                />
                            </Field>
                            <Field label="Каких дней" htmlFor="day-kind" hint={dated ? "По производственному календарю" : undefined}>
                                <SelectField
                                    id="day-kind"
                                    value={value.workingDaysOnly ? "working" : "calendar"}
                                    disabled={readOnly || !dated}
                                    onChange={(selection) => set({ workingDaysOnly: selection === "working" })}
                                >
                                    <option value="calendar">календарных</option>
                                    <option value="working">рабочих</option>
                                </SelectField>
                            </Field>
                            <Field label="Повторять" htmlFor="repeat" error={errors.repeatEveryDays ?? errors.repeatTimes}>
                                <div className="flex gap-2">
                                    <SelectField
                                        id="repeat"
                                        value={value.repeatEveryDays ?? ""}
                                        disabled={readOnly || !dated}
                                        onChange={(selection) => {
                                            const every = Number(selection) || null;
                                            set({ repeatEveryDays: every, repeatTimes: every ? (value.repeatTimes ?? 2) : null });
                                        }}
                                    >
                                        <option value="">нет</option>
                                        {[...new Set([...repeatPresets, ...(value.repeatEveryDays ? [value.repeatEveryDays] : [])])]
                                            .sort((a, b) => a - b)
                                            .map((n) => (
                                                <option key={n} value={n}>
                                                    {n === 1 ? "каждый день" : `каждые ${n} ${plural(n, "день", "дня", "дней")}`}
                                                </option>
                                            ))}
                                    </SelectField>
                                    {value.repeatEveryDays !== null && (
                                        <Input
                                            aria-label="Повторов"
                                            className="w-20 shrink-0 text-right"
                                            value={value.repeatTimes ?? ""}
                                            disabled={readOnly}
                                            onChange={(e) => set({ repeatTimes: Number(e.target.value.replace(/\D/g, "")) || 1 })}
                                        />
                                    )}
                                </div>
                            </Field>
                            <Field label="Режим" htmlFor="mode" hint={`Срочно — сразу, пакет — в ${batches}`} error={errors.mode}>
                                <SelectField id="mode" value={value.mode} disabled={readOnly} onChange={(selection) => set({ mode: selection as DeliveryMode })}>
                                    <option value="Urgent">{modeLabels.Urgent}</option>
                                    <option value="Batch">{modeLabels.Batch}</option>
                                </SelectField>
                            </Field>
                        </div>
                        {value.repeatEveryDays !== null && (
                            <p className="text-xs text-muted-foreground">
                                Не больше {value.repeatTimes ?? 0} {plural(value.repeatTimes ?? 0, "повтора", "повторов", "повторов")}. Повтор уходит, только если условие ещё выполняется:
                                оплаченный платёж повторов не получит.
                            </p>
                        )}
                    </Group>

                    <Group title="Кому">
                        <div className="grid grid-cols-4 gap-3">
                            <div className="flex items-start gap-3 border border-foreground px-3.5 py-3 text-[13px] ring-1 ring-foreground">
                                <Checkbox checked disabled aria-label="Клиенту" className="mt-0.5" />
                                <span className="flex flex-col gap-0.5">
                                    Клиенту
                                    <span className="text-xs text-muted-foreground">основная почта лица</span>
                                </span>
                            </div>
                            <p className="col-span-3 self-center text-xs text-muted-foreground">
                                Рассылка идёт только клиентам договора. Нет почты у клиента: письмо ждёт её и уходит само, когда почту внесут в карточку.
                            </p>
                        </div>
                    </Group>

                    <Group title="Для каких договоров">
                        <div className="flex flex-col gap-1.5">
                            <span className="text-xs font-medium text-zinc-600">Продукты</span>
                            <div className="flex flex-wrap items-center gap-2" aria-label="Продукты подписки">
                                {value.productIds.length === 0 && <Badge variant="outline" className="h-8 px-3 text-[13px] font-normal">Все продукты</Badge>}
                                {value.productIds.map((pid) => (
                                    <Badge key={pid} variant="outline" className="h-8 gap-1.5 px-3 text-[13px] font-normal">
                                        {productNames.get(pid) ?? `Продукт ${pid}`}
                                        {!readOnly && (
                                            <button type="button" aria-label={`Убрать ${productNames.get(pid) ?? pid}`} onClick={() => set({ productIds: value.productIds.filter((x) => x !== pid) })}>
                                                <X className="size-3.5" aria-hidden />
                                            </button>
                                        )}
                                    </Badge>
                                ))}
                                {!readOnly && (
                                    <SelectField
                                        aria-label="Добавить продукт"
                                        dense
                                        className="w-56"
                                        value=""
                                        onChange={(selection) => selection && set({ productIds: [...value.productIds, Number(selection)] })}
                                    >
                                        <option value="">{value.productIds.length === 0 ? "Только выбранные…" : "+ Продукт"}</option>
                                        {(products.data ?? [])
                                            .filter((p) => !value.productIds.includes(p.id))
                                            .map((p) => (
                                                <option key={p.id} value={p.id}>
                                                    {p.name}
                                                </option>
                                            ))}
                                    </SelectField>
                                )}
                            </div>
                        </div>
                        <div className="flex flex-col gap-2">
                            <span className="text-xs font-medium text-zinc-600">Условия · проверяются в момент отправки</span>
                            {formulaMode ? (
                                <Field
                                    label="Формула"
                                    htmlFor="formula"
                                    error={errors.formula ?? errors.conditions}
                                    hint={`Логическое выражение, как в формулах продукта: [поле], and, or, not, ${functions.join(", ")}. Пустое значение поля требует coalesce().`}
                                >
                                    <Textarea id="formula" className="min-h-20 font-mono text-[13px]" value={value.formula ?? ""} disabled={readOnly} onChange={(e) => set({ formula: e.target.value })} />
                                </Field>
                            ) : (
                                <>
                                    {value.conditions.length === 0 && <p className="text-[13px] text-muted-foreground">Без условий: письмо уходит по каждому договору.</p>}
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
                                </>
                            )}
                            {!readOnly && (
                                <div className="flex items-center gap-2">
                                    {!formulaMode && (
                                        <Button
                                            type="button"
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
                                        type="button"
                                        variant="ghost"
                                        size="sm"
                                        onClick={() => {
                                            if (!formulaMode) {
                                                set({ formula: value.conditions.map((c) => line(c, definition.fields.find((f) => f.name === c.field))).join(" and ") });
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
                        </div>
                    </Group>

                    <Group title="Вложения">
                        <div className="flex flex-wrap items-center gap-2" aria-label="Вложения">
                            {value.attachments.map((a, i) => (
                                <span key={i} className="flex h-8 items-center gap-1.5 border bg-card px-3 text-[13px]" data-testid="attachment-row">
                                    {attachmentName(a)}
                                    {!readOnly && a.kind !== "File" && (
                                        <button
                                            type="button"
                                            className="text-xs text-muted-foreground underline"
                                            onClick={() => set({ attachments: value.attachments.map((x, j) => (j === i ? { ...x, format: x.format === "Pdf" ? "Docx" : "Pdf" } : x)) })}
                                        >
                                            {a.format === "Pdf" ? "в docx" : "в pdf"}
                                        </button>
                                    )}
                                    {!readOnly && (
                                        <button type="button" aria-label={`Убрать ${attachmentName(a)}`} onClick={() => set({ attachments: value.attachments.filter((_, j) => j !== i) })}>
                                            <X className="size-3.5" aria-hidden />
                                        </button>
                                    )}
                                </span>
                            ))}
                            {!readOnly && (
                                <>
                                    <SelectField
                                        aria-label="Документ договора"
                                        dense
                                        className="w-56 border-dashed"
                                        value=""
                                        onChange={(selection) => {
                                            const v = selection;
                                            if (!v) return;
                                            if (v.startsWith("file:")) set({ attachments: [...value.attachments, { kind: "File", format: "Pdf", fileId: Number(v.slice(5)) }] });
                                            else set({ attachments: [...value.attachments, { kind: v as AttachmentKind, format: "Pdf", fileId: null }] });
                                        }}
                                    >
                                        <option value="">+ Документ из шаблонов</option>
                                        <optgroup label="Документ договора">
                                            {(Object.keys(attachmentLabels) as AttachmentKind[])
                                                .filter((k) => k !== "File" && !value.attachments.some((a) => a.kind === k))
                                                .map((k) => (
                                                    <option key={k} value={k}>
                                                        {attachmentLabels[k]}
                                                    </option>
                                                ))}
                                        </optgroup>
                                        {(files.data?.length ?? 0) > 0 && (
                                            <optgroup label="Загруженный файл">
                                                {files.data!.map((f) => (
                                                    <option key={f.id} value={`file:${f.id}`}>
                                                        {f.name}
                                                    </option>
                                                ))}
                                            </optgroup>
                                        )}
                                    </SelectField>
                                    <Button type="button" variant="dashed" size="sm" pending={upload.isPending} onClick={() => fileInput.current?.click()}>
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
                                </>
                            )}
                            {value.attachments.length === 0 && readOnly && <span className="text-[13px] text-muted-foreground">Без вложений.</span>}
                        </div>
                        {[errors.attachments, ...value.attachments.map((_, i) => errors[`attachments[${i}]`])]
                            .filter(Boolean)
                            .map((e, i) => (
                                <p key={i} role="alert" className="text-xs text-destructive">
                                    {e!.join(" ")}
                                </p>
                            ))}
                        <ErrorBanner error={upload.error} />
                    </Group>

                    <div className="flex flex-col gap-2 bg-zinc-100 px-3.5 py-3 text-[13px] leading-[1.45] text-zinc-700">
                        <span data-testid="readout">{readout({ ...value, formula: formulaMode ? value.formula : null }, definition, template?.name, productNames)}</span>
                        <button type="button" className="self-start text-xs underline" onClick={() => setChecking(!checking)}>
                            {checking ? "Скрыть проверку" : "Проверить на договоре"}
                        </button>
                    </div>
                    {checking && <PreviewPanel value={{ ...value, formula: formulaMode ? value.formula : null }} errors={errors} disabled={readOnly} />}
                </div>
            </FormPage>
            <Modal
                open={deleting}
                onClose={() => setDeleting(false)}
                size="confirm"
                title={`Удалить подписку «${initial.name}»?`}
                description="Новые письма по ней не появятся, письма в очереди будут пропущены. Журнал отправленных писем останется."
                footer={
                    <>
                        <Button variant="outline" onClick={() => setDeleting(false)}>
                            Отмена
                        </Button>
                        <Button
                            variant="destructive"
                            pending={remove.isPending}
                            onClick={() => remove.mutate({ id: id! }, { onSuccess: () => (allowNavigation(), toast.success("Подписка удалена"), setDeleting(false), onClose()) })}
                        >
                            Удалить
                        </Button>
                    </>
                }
            >
                <ErrorBanner error={remove.error} />
            </Modal>
        </>
    );
}
