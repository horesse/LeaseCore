import { useId, useState } from "react";
import { Link } from "@tanstack/react-router";
import { getAssetDownloadPhotoUrl, useAssetGet, useAssetRecord } from "@/api/generated/leasing-assets/leasing-assets";
import { download } from "@/api/client";
import type { AssetOperation, AssetOperationRequest, InsurancePayer, LeasedAssetRow } from "@/api/generated/model";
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
import { assetStatusLabel, insurancePayers } from "./assets-page";
import { InspectionDialog, inspectionPhotoNames, inspectionReasons } from "./inspection-dialog";

type TextField = "reference" | "party" | "location" | "condition";
type OperationLabels = { label: string; fields?: Partial<Record<TextField, string>>; until?: string; amount?: string; note?: string };
const operations: Record<AssetOperation, OperationLabels> = {
    Inspection: { label: "Записать осмотр", fields: { condition: "Состояние и комплектность", location: "Место осмотра" } },
    Policy: { label: "Добавить полис", fields: { reference: "Номер полиса", party: "Страховщик", condition: "Вид страхования" }, until: "Действует до", amount: "Страховая премия" },
    Claim: { label: "Записать страховой случай", note: "Описание страхового случая" },
    SupplierInvoice: { label: "Записать счёт поставщика", fields: { party: "Поставщик", reference: "Номер счёта" }, until: "Срок поставки", amount: "Сумма счёта" },
    SupplierPaid: { label: "Отметить оплату поставщику", fields: { reference: "Номер платёжного документа" }, amount: "Сумма оплаты" },
    SupplyOrder: { label: "Новая поставка", fields: { party: "Поставщик", reference: "Номер договора поставки" }, until: "Срок поставки", amount: "Сумма поставки" },
    Delivered: { label: "Отметить поставку", fields: { location: "Место поставки" } },
    Handover: { label: "Записать передачу клиенту", fields: { reference: "Номер акта передачи" } },
    Registration: { label: "Записать регистрацию", fields: { party: "Орган регистрации", reference: "Регистрационный номер" }, until: "Техосмотр действует до" },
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
    const toast = useToast();
    const query = useAssetGet(contractId, index);
    const view = query.data;
    const title = view?.asset.assetType ?? "Предмет лизинга";
    const filter = tabOperations[tab];
    const history = view?.history.filter((entry) => !filter || filter.includes(entry.details.operation));
    const expenses = new Map<string, number>();
    for (const { details } of history ?? []) {
        if ((details.operation === "RecoveryExpense" || details.operation === "Storage") && details.amount != null) {
            const currency = details.currency ?? view?.asset.currency ?? "";
            expenses.set(currency, (expenses.get(currency) ?? 0) + details.amount);
        }
    }
    const actions = view?.actions.filter((action) => !filter || filter.includes(action)) ?? [];
    const primary = tab === "overview" ? actions.filter((action) => action === "Inspection" || action === "Policy") : filter ? actions : [];
    return <PageBody>
        <PageHeader crumbs={[{ label: "Объекты лизинга", to: "/leasing-assets" }, { label: title }]} title={title}
            actions={primary.map((action) => <Button key={action} onClick={() => setOperation(action)}>{operations[action].label}</Button>)}>
            {view && <div className="flex items-center gap-3">
                <Badge>{assetStatusLabel[view.asset.status]}</Badge>
                {view.asset.status === "OnLease" && (!view.asset.insuredThrough || view.asset.insuredThrough < today())
                    && <Badge className="bg-red-50 text-red-800">{view.asset.insuredThrough ? "Полис истёк" : "Нет страховки"}</Badge>}
                {view.asset.identifier && <span className="mono">{view.asset.identifier}</span>}
                <Link className="text-primary hover:underline" to="/contracts/$contractId" params={{ contractId: String(contractId) }}>{view.asset.contractNumber}</Link>
                <span>{view.asset.clientName}</span>
            </div>}
        </PageHeader>
        <ErrorBanner error={query.error} />
        {query.isLoading && <Skeleton className="h-52" />}
        {view && <>
            <UnderlineTabs items={[...tabs]} current={tab} onSelect={setTab} label="Разделы предмета" />
            {tab === "overview" &&
                <div className="grid gap-3 lg:grid-cols-4">
                    <Fact label="Стоимость покупки" value={`${formatMoney(view.asset.cost)} ${view.asset.currency}`} />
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
                            <dd>{characteristic.display ?? formatCharacteristic(characteristic.value, characteristic.type)} {characteristic.unit}</dd>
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
                    <TableBody>{(tab === "overview" ? history.slice(0, 5) : history).map(({ details, recordedAt, recordedBy, checklist, photos }, i) => <TableRow key={i} className="align-top">
                        <TableCell className="tabular whitespace-nowrap">{formatDate(details.on)}</TableCell>
                        <TableCell>{operations[details.operation].label}</TableCell>
                        <TableCell>
                            {[details.reference, details.party, details.location, details.condition,
                                details.mileage != null ? `${details.mileage} км` : null,
                                details.amount != null ? `${formatMoney(details.amount)} ${details.currency ?? view.asset.currency}` : null,
                                details.until ? `до ${formatDate(details.until)}` : null].filter(Boolean).join(" · ") || "—"}
                            {details.note && <div className="whitespace-pre-wrap">{details.note}</div>}
                            {checklist && <div className="flex flex-col gap-1">
                                <span>{inspectionReasons[checklist.reason]}</span>
                                {checklist.exteriorIntact === false && <span>Повреждения кузова или стёкол</span>}
                                {checklist.interiorIntact === false && <span>Повреждения салона</span>}
                                {checklist.serialMatches === false && <span>Номера не совпадают</span>}
                                {checklist.usedAsIntended === false && <span>Вопрос по использованию</span>}
                            </div>}
                            {photos.length > 0 && <div className="mt-1 flex flex-wrap gap-1">{photos.map((photo) => <Button key={photo.id} variant="outline" size="sm"
                                onClick={() => void download(getAssetDownloadPhotoUrl(contractId, index, photo.id)).catch(() => toast.error("Не удалось открыть фото"))}>
                                {inspectionPhotoNames[photo.view]}
                            </Button>)}</div>}
                        </TableCell>
                        <TableCell>{recordedBy ?? "—"}<div className="text-xs text-muted-foreground">{formatMoment(recordedAt)}</div></TableCell>
                    </TableRow>)}</TableBody>
                </Table>}
            </SectionPanel>
            }
            {operation === "Inspection" && <InspectionDialog asset={view.asset} onClose={() => setOperation(null)} />}
            {operation && operation !== "Inspection" && <OperationDialog operation={operation} asset={view.asset} onClose={() => setOperation(null)} />}
        </>}
    </PageBody>;
}

function Fact({ label, value }: { label: string; value: string | null }) {
    return <div className="border bg-card p-3"><div className="text-xs text-muted-foreground">{label}</div><div className="mt-1 font-medium">{value ?? "—"}</div></div>;
}

function OperationDialog({ operation, asset, onClose }: { operation: AssetOperation; asset: LeasedAssetRow; onClose: () => void }) {
    const id = useId();
    const [data, setData] = useState<AssetOperationRequest>({
        operation, on: today(), party: operation === "SupplierInvoice" || operation === "SupplyOrder" ? asset.supplier : null,
        currency: operation === "SupplierPaid" ? asset.supplyCurrency : asset.currency,
        reference: null, location: null, condition: null, note: null, amount: null, until: null, mileage: null, insurancePayer: null,
    });
    const set = <K extends keyof AssetOperationRequest>(key: K, value: AssetOperationRequest[K]) => setData((prev) => ({ ...prev, [key]: value }));
    const invalidate = useInvalidate();
    const record = useAssetRecord({ mutation: { onSuccess: () => { void invalidate("/api/leasing-assets"); onClose(); } } });
    const form = operations[operation];
    const amountRequired = ["SupplierInvoice", "SupplierPaid", "SupplyOrder", "Valuation", "Sale", "RecoveryExpense"].includes(operation);
    const submit = () => {
        if (data.on) record.mutate({ contractId: asset.contractId, index: asset.index, data });
    };
    return <Modal open onClose={() => !record.isPending && onClose()} title={form.label} onSubmit={submit}
        footer={<><Button variant="outline" type="button" disabled={record.isPending} onClick={onClose}>Отмена</Button>
            <Button type="submit" disabled={!data.on} pending={record.isPending}>Сохранить</Button></>}>
        <ErrorBanner error={record.error} />
        <div className="grid grid-cols-2 gap-3">
            <Field label={operation === "Policy" ? "Действует с" : "Дата операции"} htmlFor={`${id}-on`}><DateInput id={`${id}-on`} required value={data.on}
                onValueChange={(date) => set("on", date ?? "")} /></Field>
            {(Object.entries(form.fields ?? {}) as [TextField, string][]).map(([field, label]) => <Field key={field} label={label} htmlFor={`${id}-${field}`}>
                {operation === "Registration" && field === "party"
                    ? <SelectField id={`${id}-${field}`} value={data.party ?? ""} onChange={(value) => set("party", value)}>
                        <option value="">Выберите орган</option><option>ГАИ</option><option>Гостехнадзор</option>
                    </SelectField>
                    : <Input id={`${id}-${field}`} value={data[field] ?? ""} required onChange={(e) => set(field, e.target.value)} />}
            </Field>)}
            {form.until && <Field label={form.until} htmlFor={`${id}-until`}><DateInput id={`${id}-until`} required={operation === "Policy"} value={data.until}
                onValueChange={(date) => set("until", date)} /></Field>}
            {operation === "Policy" && <Field label="Кто оплачивает полис" htmlFor={`${id}-payer`}><SelectField id={`${id}-payer`}
                value={data.insurancePayer ?? ""} onChange={(value) => set("insurancePayer", value ? value as InsurancePayer : null)}>
                <option value="">Выберите плательщика</option>
                {Object.entries(insurancePayers).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </SelectField></Field>}
            {operation === "Inspection" && <Field label="Пробег, км" htmlFor={`${id}-mileage`}><NumberInput id={`${id}-mileage`} value={data.mileage} onValueChange={(value) => set("mileage", value)} /></Field>}
            {form.amount && <>
                <Field label={form.amount} htmlFor={`${id}-amount`}><NumberInput id={`${id}-amount`} required={amountRequired}
                    value={data.amount} onValueChange={(value) => set("amount", value)} /></Field>
                <Field label="Валюта" htmlFor={`${id}-currency`}><Input id={`${id}-currency`} required={amountRequired} maxLength={3}
                    value={data.currency ?? ""} onChange={(e) => set("currency", e.target.value.toUpperCase())} /></Field>
            </>}
            <Field label={form.note ?? "Комментарий"} className="col-span-2" htmlFor={`${id}-note`}><Textarea id={`${id}-note`} required={!!form.note}
                maxLength={1500} value={data.note ?? ""} onChange={(e) => set("note", e.target.value)} /></Field>
        </div>
    </Modal>;
}
