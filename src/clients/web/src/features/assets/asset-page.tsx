import { useId, useState } from "react";
import { Link } from "@tanstack/react-router";
import { getAssetDownloadPhotoUrl, useAssetGet, useAssetRecord, useAssetUpdatePolicy, useAssetVoidPolicy } from "@/api/generated/leasing-assets/leasing-assets";
import { download } from "@/api/client";
import type { AssetHistoryRow, AssetOperation, AssetOperationRequest, AssetOperationsConfiguration, InsurancePayer, LeasedAssetRow, PolicyField } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { NumberInput } from "@/components/common/number-input";
import { PageBody, PageHeader, SectionPanel, UnderlineTabs } from "@/components/common/page-header";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { useToast } from "@/components/ui/notification";
import { formatDate, formatMoment, formatMoney, today } from "@/lib/format";
import { formatCharacteristic } from "@/features/contracts/api";
import { useEntries } from "@/features/reference/api";
import { AssetStatusBadge, insurancePayers } from "./assets-page";
import { InspectionDialog, inspectionPhotoNames, inspectionReasons } from "./inspection-dialog";

type TextField = "reference" | "party" | "location" | "condition";
type OperationLabels = { label: string; fields?: Partial<Record<TextField, string>>; until?: string; amount?: string; note?: string };
const operations: Record<AssetOperation, OperationLabels> = {
    Inspection: { label: "Записать осмотр", fields: { condition: "Состояние и комплектность", location: "Место осмотра" } },
    Policy: { label: "Добавить полис", fields: { reference: "Номер полиса" }, until: "Действует до", amount: "Страховая премия" },
    Claim: { label: "Записать страховой случай", note: "Описание страхового случая" },
    SupplierInvoice: { label: "Записать счёт поставщика", fields: { party: "Поставщик", reference: "Номер счёта" }, until: "Срок поставки", amount: "Сумма счёта" },
    SupplierPaid: { label: "Отметить оплату поставщику", fields: { reference: "Номер платёжного документа" }, amount: "Сумма оплаты" },
    SupplyOrder: { label: "Новая поставка", fields: { party: "Поставщик", reference: "Номер договора поставки" }, until: "Срок поставки", amount: "Сумма поставки" },
    Delivered: { label: "Отметить поставку", fields: { location: "Место поставки" } },
    Handover: { label: "Записать передачу клиенту", fields: { reference: "Номер акта передачи" } },
    Registration: { label: "Записать регистрацию", fields: { reference: "Регистрационный номер" }, until: "Техосмотр действует до" },
    Deregistration: { label: "Отметить снятие с учёта", fields: { reference: "Номер документа" } },
    RecoveryStarted: { label: "Начать учёт изъятия", note: "Основание и ответственный" },
    RecoveryVisit: { label: "Записать результат выезда", note: "Результат выезда" },
    RecoveryExpense: { label: "Добавить расход на изъятие", fields: { reference: "Номер документа" }, amount: "Сумма расхода", note: "На что потрачено" },
    Recovered: { label: "Записать возврат на склад", fields: { reference: "Номер акта", location: "Склад" } },
    Storage: { label: "Изменить место хранения", fields: { location: "Склад или стоянка" }, amount: "Расходы на хранение" },
    Valuation: { label: "Записать оценку", fields: { party: "Оценщик" }, amount: "Оценочная стоимость" },
    Sale: { label: "Записать продажу", fields: { party: "Покупатель", reference: "Номер договора продажи" }, amount: "Цена продажи" },
};

const tabs = [
    { key: "overview", label: "Обзор" },
    { key: "characteristics", label: "Характеристики" },
    { key: "inspections", label: "Осмотры" },
    { key: "insurance", label: "Страхование" },
    { key: "supplies", label: "Поставка" },
    { key: "registration", label: "Регистрация" },
    { key: "recovery", label: "Изъятие и реализация" },
    { key: "documents", label: "Документы" },
    { key: "history", label: "История" },
] as const;
type Tab = (typeof tabs)[number]["key"];

const tabOperations: Partial<Record<Tab, AssetOperation[]>> = {
    inspections: ["Inspection"],
    insurance: ["Policy", "Claim"],
    supplies: ["SupplyOrder", "SupplierInvoice", "SupplierPaid", "Delivered", "Handover"],
    registration: ["Registration", "Deregistration"],
    recovery: ["RecoveryStarted", "RecoveryVisit", "Recovered", "RecoveryExpense", "Storage", "Valuation", "Sale"],
};

export function AssetPage({ contractId, index }: { contractId: number; index: number }) {
    const [tab, setTab] = useState<Tab>("overview");
    const [operation, setOperation] = useState<AssetOperation | null>(null);
    const [editingPolicy, setEditingPolicy] = useState<AssetHistoryRow | null>(null);
    const [voidingPolicy, setVoidingPolicy] = useState<AssetHistoryRow | null>(null);
    const toast = useToast();
    const query = useAssetGet(contractId, index);
    const view = query.data;
    const title = view?.asset.assetType ?? "Предмет лизинга";
    const filter = tabOperations[tab];
    const replaced = new Set(view?.history.flatMap((entry) => entry.replacesPolicyEntry === null ? [] : [entry.replacesPolicyEntry]));
    const history = view?.history.filter((entry) => (!filter || filter.includes(entry.details.operation))
        && (tab !== "insurance" || entry.details.operation !== "Policy" || !entry.voidReason && !replaced.has(entry.entry)));
    const visibleTabs = tabs.filter(({ key }) => {
        if (key === "registration") return view?.asset.registrationApplies || view?.history.some((entry) => tabOperations.registration!.includes(entry.details.operation));
        if (key === "insurance") return view?.asset.insuranceApplies || view?.history.some((entry) => tabOperations.insurance!.includes(entry.details.operation));
        if (key === "inspections") return view?.configuration.inspection !== "None" || view.history.some((entry) => entry.details.operation === "Inspection");
        return true;
    });
    const expenses = new Map<string, number>();
    for (const { details } of history ?? []) {
        if ((details.operation === "RecoveryExpense" || details.operation === "Storage") && details.amount != null) {
            const currency = details.currency ?? "";
            expenses.set(currency, (expenses.get(currency) ?? 0) + details.amount);
        }
    }
    const actions = view?.actions.filter((action) => !filter || filter.includes(action)) ?? [];
    const primary = tab === "overview" ? actions.filter((action) => action === "Inspection" || action === "Policy") : filter ? actions : [];
    return <PageBody>
        <PageHeader crumbs={[{ label: "Объекты лизинга", to: "/leasing-assets" }, { label: title }]} title={title}
            actions={primary.map((action) => <Button key={action} onClick={() => setOperation(action)}>{operations[action].label}</Button>)}>
            {view && <div className="flex items-center gap-3">
                <AssetStatusBadge status={view.asset.status} />
                {view.asset.insuranceRequired && view.asset.status === "OnLease" && (!view.asset.insuredThrough || view.asset.insuredThrough < today())
                    && <Badge className="bg-red-50 text-red-800">{view.asset.insuredThrough ? "Полис истёк" : "Нет страховки"}</Badge>}
                {view.asset.identifier && <span className="mono">{view.asset.identifier}</span>}
                <Link className="text-primary hover:underline" to="/contracts/$contractId" params={{ contractId: String(contractId) }}>{view.asset.contractNumber}</Link>
                <span>{view.asset.clientName}</span>
            </div>}
        </PageHeader>
        <ErrorBanner error={query.error} />
        {query.isLoading && <Skeleton className="h-52" />}
        {view && <>
            <UnderlineTabs items={visibleTabs} current={tab} onSelect={setTab} label="Разделы предмета" />
            {tab === "overview" &&
                <div className="grid gap-3 lg:grid-cols-4">
                    <Fact label="Стоимость покупки" value={`${formatMoney(view.asset.cost)} ${view.asset.purchaseCurrency}`} />
                    <Fact label="Остаток по графику" value={`${formatMoney(view.asset.remainingPrincipal)} ${view.asset.currency}`} />
                    <Fact label="Поставщик" value={view.asset.supplier} />
                    <Fact label="Местонахождение" value={view.asset.location} />
                </div>
            }
            {(tab === "overview" || tab === "characteristics") &&
                <SectionPanel title="Характеристики">
                    {view.characteristics.length === 0 && <EmptyState title="Характеристики не указаны" />}
                    <dl className="grid grid-cols-2 gap-3">
                        {view.characteristics.map((characteristic) => <div key={characteristic.code} className="border-b pb-2">
                            <dt className="text-muted-foreground">{characteristic.name}</dt>
                            <dd>{characteristic.display ?? formatCharacteristic(characteristic.value, characteristic.type,
                                characteristic.code === view.configuration.identifierCharacteristic)} {characteristic.unit}</dd>
                        </div>)}
                    </dl>
                </SectionPanel>
            }
            {tab === "documents" && <SectionPanel title="Документы по предмету">
                <Link className="text-primary hover:underline" to="/contracts/$contractId" params={{ contractId: String(contractId) }}
                    search={{ tab: "documents" }}>Документы договора {view.asset.contractNumber}</Link>
                <ul className="flex flex-col gap-2">
                    {view.history.filter((entry) => entry.details.reference || entry.photos.length > 0).map((entry, position) => <li key={position} className="border-t pt-2">
                        {formatDate(entry.details.on)} · {operations[entry.details.operation].label} {entry.details.reference}
                        <div className="flex flex-wrap gap-1">{entry.photos.map((photo) => <Button key={photo.id} variant="outline" size="sm"
                            onClick={() => void download(getAssetDownloadPhotoUrl(contractId, index, photo.id)).catch(() => toast.error("Не удалось открыть фото"))}>
                            {inspectionPhotoNames[photo.view]}
                        </Button>)}</div>
                    </li>)}
                </ul>
            </SectionPanel>}
            {tab !== "characteristics" && tab !== "documents" &&
            <SectionPanel title={tab === "overview" ? "Последние события" : tabs.find((entry) => entry.key === tab)?.label}>
                {tab === "recovery" && expenses.size > 0 && <p className="text-sm">Расходы на изъятие и хранение{" "}
                    <strong className="tabular">{[...expenses].map(([currency, amount]) => `${formatMoney(amount)} ${currency}`).join(" · ")}</strong>
                </p>}
                {history?.length === 0 && <EmptyState title="Записей пока нет" />}
                {!!history?.length && <Table>
                    <TableHeader><TableRow>{["Дата", "Операция", "Сведения", "Записал"].map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                    <TableBody>{(tab === "overview" ? history.slice(0, 5) : history).map((entry) => {
                        const { details, recordedAt, recordedBy, checklist, photos } = entry;
                        const policy = details.operation === "Policy";
                        return <TableRow key={entry.entry} className="align-top">
                        <TableCell className="tabular whitespace-nowrap">{formatDate(details.on)}</TableCell>
                        <TableCell>{policy
                            ? entry.voidReason ? "Полис аннулирован" : entry.replacesPolicyEntry !== null ? "Полис исправлен" : "Полис"
                            : operations[details.operation].label}
                            {policy && replaced.has(entry.entry) && <div className="text-xs text-muted-foreground">Предыдущая запись</div>}
                        </TableCell>
                        <TableCell>
                            {[details.reference, details.party, details.location, details.condition,
                                details.mileage != null ? `${details.mileage} км` : null,
                                details.amount != null ? `${formatMoney(details.amount)} ${details.currency ?? ""}` : null,
                                details.until ? `до ${formatDate(details.until)}` : null].filter(Boolean).join(" · ") || "—"}
                            {details.note && <div className="whitespace-pre-wrap">{details.note}</div>}
                            {entry.voidReason && <div className="whitespace-pre-wrap">{entry.voidReason}</div>}
                            {policy && view.configuration.policyFields.map((field) => {
                                const value = details.policyValues?.[field.code];
                                return value == null ? null : <div key={field.code}>{field.name} · {typeof value === "boolean"
                                    ? value ? "Да" : "Нет" : field.kind === "Date" && typeof value === "string" ? formatDate(value) : String(value)}</div>;
                            })}
                            {checklist && <div className="flex flex-col gap-1">
                                <span>{inspectionReasons[checklist.reason]}</span>
                                {checklist.exteriorIntact === false && <span>Есть внешние повреждения</span>}
                                {checklist.interiorIntact === false && <span>Повреждения салона</span>}
                                {checklist.serialMatches === false && <span>Номера не совпадают</span>}
                                {checklist.usedAsIntended === false && <span>Вопрос по использованию</span>}
                            </div>}
                            {photos.length > 0 && <div className="mt-1 flex flex-wrap gap-1">{photos.map((photo) => <Button key={photo.id} variant="outline" size="sm"
                                onClick={() => void download(getAssetDownloadPhotoUrl(contractId, index, photo.id)).catch(() => toast.error("Не удалось открыть фото"))}>
                                {inspectionPhotoNames[photo.view]}
                            </Button>)}</div>}
                        </TableCell>
                        <TableCell>{recordedBy ?? "—"}<div className="text-xs text-muted-foreground">{formatMoment(recordedAt)}</div>
                            {entry.canChangePolicy && tab === "insurance" && <div className="mt-2 flex flex-wrap gap-2">
                                <Button size="sm" variant="outline" aria-label={`Исправить полис ${details.reference ?? ""}`} onClick={() => setEditingPolicy(entry)}>Исправить</Button>
                                <Button size="sm" variant="ghost" aria-label={`Аннулировать полис ${details.reference ?? ""}`} onClick={() => setVoidingPolicy(entry)}>Аннулировать</Button>
                            </div>}
                        </TableCell>
                    </TableRow>; })}</TableBody>
                </Table>}
            </SectionPanel>
            }
            {operation === "Inspection" && <InspectionDialog asset={view.asset} mode={view.configuration.inspection} onClose={() => setOperation(null)} />}
            {operation && operation !== "Inspection" && <OperationDialog operation={operation} asset={view.asset} configuration={view.configuration} onClose={() => setOperation(null)} />}
            {editingPolicy && <OperationDialog operation="Policy" asset={view.asset} configuration={view.configuration} policy={editingPolicy} onClose={() => setEditingPolicy(null)} />}
            {voidingPolicy && <VoidPolicyDialog asset={view.asset} policy={voidingPolicy} onClose={() => setVoidingPolicy(null)} />}
        </>}
    </PageBody>;
}

function Fact({ label, value }: { label: string; value: string | null }) {
    return <div className="border bg-card p-3"><div className="text-xs text-muted-foreground">{label}</div><div className="mt-1 font-medium">{value ?? "—"}</div></div>;
}

function OperationDialog({ operation, asset, configuration, policy, onClose }: {
    operation: AssetOperation;
    asset: LeasedAssetRow;
    configuration: AssetOperationsConfiguration;
    policy?: AssetHistoryRow;
    onClose: () => void;
}) {
    const id = useId();
    const lockedCurrency = operation === "SupplierPaid" ? asset.supplyCurrency : operation === "Sale" ? asset.valuationCurrency : null;
    const [data, setData] = useState<AssetOperationRequest>(policy?.details ?? {
        operation, on: today(), party: operation === "SupplierInvoice" || operation === "SupplyOrder" ? asset.supplier : null,
        currency: lockedCurrency ?? (operation === "SupplierInvoice" || operation === "SupplyOrder" ? asset.supplyCurrency ?? asset.purchaseCurrency : null),
        reference: null, location: null, condition: null, note: null, amount: null, until: null, mileage: null, insurancePayer: null,
    });
    const set = <K extends keyof AssetOperationRequest>(key: K, value: AssetOperationRequest[K]) => setData((prev) => ({ ...prev, [key]: value }));
    const invalidate = useInvalidate();
    const mutation = { onSuccess: () => { void invalidate("/api/leasing-assets"); onClose(); } };
    const record = useAssetRecord({ mutation });
    const update = useAssetUpdatePolicy({ mutation });
    const pending = record.isPending || update.isPending;
    const form = operations[operation];
    const amountRequired = ["SupplierInvoice", "SupplierPaid", "SupplyOrder", "Valuation", "Sale", "RecoveryExpense"].includes(operation);
    const moneyRequired = amountRequired || data.amount != null;
    const ready = !!data.on && (!moneyRequired || !!data.currency && (data.amount ?? 0) > 0) &&
        (operation !== "Policy" || !!data.insurerCode && !!data.policyTypeCode && !!data.insurancePayer && !!data.until) &&
        (operation !== "Registration" || !!data.registrationAuthorityCode);
    const submit = () => {
        if (!ready) return;
        const command = { contractId: asset.contractId, index: asset.index, data };
        if (policy) update.mutate({ ...command, entry: policy.entry });
        else record.mutate(command);
    };
    return <Modal open onClose={() => !pending && onClose()} title={policy ? "Исправить полис" : form.label} onSubmit={submit}
        footer={<><Button variant="outline" type="button" disabled={pending} onClick={onClose}>Отмена</Button>
            <Button type="submit" disabled={!ready} pending={pending}>Сохранить</Button></>}>
        <ErrorBanner error={record.error ?? update.error} />
        <div className="grid grid-cols-2 gap-3">
            <Field label={operation === "Policy" ? "Действует с" : "Дата операции"} htmlFor={`${id}-on`}><DateInput id={`${id}-on`} required value={data.on}
                onValueChange={(date) => set("on", date ?? "")} /></Field>
            {(Object.entries(form.fields ?? {}) as [TextField, string][]).map(([field, label]) => <Field key={field} label={label} htmlFor={`${id}-${field}`}>
                <Input id={`${id}-${field}`} value={data[field] ?? ""} required onChange={(e) => set(field, e.target.value)} />
            </Field>)}
            {operation === "Registration" && <DictionaryField id={`${id}-authority`} code="registration-authorities" label="Орган регистрации"
                date={data.on} value={data.registrationAuthorityCode} onChange={(value) => set("registrationAuthorityCode", value)} />}
            {operation === "Policy" && <>
                <DictionaryField id={`${id}-insurer`} code="insurers" label="Страховщик" date={data.on} value={data.insurerCode}
                    savedName={policy?.details.party} onChange={(value) => set("insurerCode", value)} />
                <DictionaryField id={`${id}-type`} code="insurance-types" label="Вид страхования" date={data.on} value={data.policyTypeCode}
                    savedName={policy?.details.condition} onChange={(value) => set("policyTypeCode", value)} />
            </>}
            {form.until && (operation !== "Registration" || configuration.technicalInspection) && <Field label={form.until} htmlFor={`${id}-until`}><DateInput id={`${id}-until`} required={operation === "Policy"} value={data.until}
                onValueChange={(date) => set("until", date)} /></Field>}
            {operation === "Policy" && <Field label="Кто оплачивает полис" htmlFor={`${id}-payer`}><SelectField id={`${id}-payer`}
                value={data.insurancePayer ?? ""} onChange={(value) => set("insurancePayer", value ? value as InsurancePayer : null)}>
                <option value="">Выберите плательщика</option>
                {Object.entries(insurancePayers).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </SelectField></Field>}
            {form.amount && <>
                {lockedCurrency ? <Field label="Валюта суммы" htmlFor={`${id}-currency`}><Input id={`${id}-currency`} value={lockedCurrency} readOnly /></Field>
                    : <DictionaryField id={`${id}-currency`} code="currencies" label="Валюта суммы" date={data.on}
                        value={data.currency} onChange={(value) => set("currency", value)} />}
                <Field label={form.amount} htmlFor={`${id}-amount`}><NumberInput id={`${id}-amount`} required={amountRequired}
                    value={data.amount} onValueChange={(value) => set("amount", value)} /></Field>
            </>}
            {operation === "Policy" && configuration.policyFields.map((field) => <PolicyValueField key={field.code} field={field}
                id={`${id}-${field.code}`} value={data.policyValues?.[field.code]}
                onChange={(value) => set("policyValues", { ...data.policyValues, [field.code]: value })} />)}
            <Field label={form.note ?? "Комментарий"} className="col-span-2" htmlFor={`${id}-note`}><Textarea id={`${id}-note`} required={!!form.note}
                maxLength={1500} value={data.note ?? ""} onChange={(e) => set("note", e.target.value)} /></Field>
        </div>
    </Modal>;
}

function DictionaryField({ id, code, label, date, value, savedName, onChange }: {
    id: string; code: string; label: string; date: string; value?: string | null; savedName?: string | null; onChange: (value: string | null) => void;
}) {
    const entries = useEntries(date ? code : undefined, date);
    const options = entries.data ?? [];
    return <Field label={label} htmlFor={id} hint={code === "insurers" && entries.isSuccess && options.length === 0
        ? "Добавьте страховщика в НСИ → Справочники." : !value && savedName ? `В прежней записи: ${savedName}` : undefined}>
        <SelectField id={id} value={value ?? ""} disabled={!date} onChange={(selection) => onChange(selection || null)}>
            <option value="">Выберите</option>
            {value && !options.some((entry) => entry.code === value) && <option value={value}>{savedName || value}</option>}
            {options.map((entry) => <option key={entry.code} value={entry.code}>{code === "currencies" ? entry.code : entry.name}</option>)}
        </SelectField>
    </Field>;
}

function PolicyValueField({ id, field, value, onChange }: {
    id: string; field: PolicyField; value: unknown; onChange: (value: string | number | boolean | null) => void;
}) {
    return <Field label={field.required ? `${field.name} *` : field.name} htmlFor={id}>
        {field.kind === "Boolean" ? <SelectField id={id} value={typeof value === "boolean" ? String(value) : ""}
            onChange={(selection) => onChange(selection === "" ? null : selection === "true")}>
            <option value="">Выберите</option><option value="true">Да</option><option value="false">Нет</option>
        </SelectField> : field.kind === "Date" ? <DateInput id={id} required={field.required} value={typeof value === "string" ? value : null} onValueChange={onChange} />
            : field.kind === "Number" ? <NumberInput id={id} required={field.required} value={typeof value === "number" ? value : null} onValueChange={onChange} />
                : <Input id={id} required={field.required} maxLength={500} value={typeof value === "string" ? value : ""}
                    onChange={(event) => onChange(event.target.value || null)} />}
    </Field>;
}

function VoidPolicyDialog({ asset, policy, onClose }: { asset: LeasedAssetRow; policy: AssetHistoryRow; onClose: () => void }) {
    const id = useId();
    const [reason, setReason] = useState("");
    const invalidate = useInvalidate();
    const cancel = useAssetVoidPolicy({ mutation: { onSuccess: () => { void invalidate("/api/leasing-assets"); onClose(); } } });
    return <Modal open title="Аннулировать полис" description={policy.details.reference ?? undefined} onClose={() => !cancel.isPending && onClose()}
        onSubmit={() => { if (reason.trim()) cancel.mutate({ contractId: asset.contractId, index: asset.index, entry: policy.entry, data: { reason } }); }}
        footer={<><Button type="button" variant="outline" disabled={cancel.isPending} onClick={onClose}>Отмена</Button>
            <Button type="submit" variant="destructive" disabled={!reason.trim()} pending={cancel.isPending}>Аннулировать полис</Button></>}>
        <ErrorBanner error={cancel.error} />
        <Field label="Причина аннулирования" htmlFor={id}><Textarea id={id} required maxLength={1500} value={reason} onChange={(event) => setReason(event.target.value)} /></Field>
    </Modal>;
}
