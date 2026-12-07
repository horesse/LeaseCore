import { useState, type ComponentProps } from "react";
import { Link } from "@tanstack/react-router";
import { getAssetExportUrl, useAssetList } from "@/api/generated/leasing-assets/leasing-assets";
import type { AssetListParams, AssetSection, AssetStatus, CoverageFilter, InsurancePayer } from "@/api/generated/model";
import { download } from "@/api/client";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageBody, PageHeader, SectionPanel, UnderlineTabs } from "@/components/common/page-header";
import { ExportButton } from "@/components/common/export-button";
import { Pagination } from "@/components/common/pagination";
import { SearchInput } from "@/components/common/search-input";
import { Badge } from "@/components/ui/badge";
import { Checkbox } from "@/components/ui/checkbox";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney, today } from "@/lib/format";
import { useDebounced } from "@/lib/use-debounced";

const assetStatuses: Record<AssetStatus, { label: string; variant?: ComponentProps<typeof Badge>["variant"]; className?: string }> = {
    AwaitingDelivery: { label: "Ждёт поставки", variant: "warning" },
    ReadyForHandover: { label: "Готов к передаче", variant: "default" },
    OnLease: { label: "В лизинге", variant: "success" },
    Recovery: { label: "Изъятие", variant: "error" },
    Stored: { label: "На складе", className: "border-violet-200 bg-violet-50 text-violet-700" },
    Sold: { label: "Продан", className: "border-teal-200 bg-teal-50 text-teal-700" },
    BoughtOut: { label: "Выкуплен", className: "border-indigo-200 bg-indigo-50 text-indigo-700" },
    Closed: { label: "Договор закрыт", variant: "secondary" },
};

export function AssetStatusBadge({ status }: { status: AssetStatus }) {
    const { label, variant, className } = assetStatuses[status];
    return <Badge variant={variant} className={className}>{label}</Badge>;
}

export const insurancePayers: Record<InsurancePayer, string> = { Lessee: "Лизингополучатель", Lessor: "Лизингодатель" };

const tabs: { key: AssetSection; label: string }[] = [
    { key: "Register", label: "Предметы" },
    { key: "Supplies", label: "Поставки" },
    { key: "Insurance", label: "Страхование" },
    { key: "Registration", label: "Регистрация" },
    { key: "Recovery", label: "Изъятие, склад и продажа" },
];

export function AssetsPage() {
    const [page, setPage] = useState(1);
    const [query, setQuery] = useState("");
    const [tab, setTab] = useState<AssetSection>("Register");
    const [status, setStatus] = useState<AssetStatus>();
    const [coverage, setCoverage] = useState<CoverageFilter>();
    const [assetType, setAssetType] = useState("");
    const [unit, setUnit] = useState("");
    const [supplier, setSupplier] = useState("");
    const [openSupplies, setOpenSupplies] = useState(false);
    const [insurer, setInsurer] = useState("");
    const [policyPayer, setPolicyPayer] = useState<InsurancePayer>();
    const q = useDebounced(query.trim(), 250);
    const supplierQuery = useDebounced(supplier.trim(), 250);
    const insurerQuery = useDebounced(insurer.trim(), 250);
    const filters: AssetListParams = { q: q || undefined, section: tab, status, coverage, assetType: assetType || undefined, unit: unit || undefined,
        supplier: tab === "Supplies" ? supplierQuery || undefined : undefined, openSupplies: tab === "Supplies" ? openSupplies : undefined,
        insurer: tab === "Insurance" ? insurerQuery || undefined : undefined, policyPayer: tab === "Insurance" ? policyPayer : undefined };
    const assets = useAssetList({ ...filters, page });
    const rows = assets.data?.items ?? [];
    const columns = {
        Register: ["Остаток по графику", "Местонахождение", "Страховка", "Осмотр"],
        Supplies: ["Поставка и поставщик", "Срок поставки", "Сумма", "Оплачено", "Поставлено"],
        Insurance: ["Страховщик и вид", "Полис действует до", "Кто платит", "Местонахождение"],
        Registration: ["Регистрационный номер", "Техосмотр до", "Местонахождение"],
        Recovery: ["Местонахождение", "Осмотр"],
    }[tab];
    return <PageBody>
        <PageHeader crumbs={[{ label: "Объекты лизинга" }]} title="Объекты лизинга"
            actions={<ExportButton onExport={() => download(getAssetExportUrl(filters))} />} />
        <UnderlineTabs items={tabs} current={tab} onSelect={(next) => { setTab(next); setStatus(undefined); setCoverage(undefined); setPage(1); }} label="Разделы объектов лизинга" />
        {tab === "Register" && assets.data && <dl className="grid gap-3 lg:grid-cols-4">
            {[["Предметов в лизинге", assets.data.onLease],
                ["Остаток по графикам", assets.data.residuals.map((total) => `${formatMoney(total.amount)} ${total.currency}`).join(" · ") || "—"],
                ["Без обязательного полиса", assets.data.withoutPolicy], ["Просрочен осмотр", assets.data.inspectionOverdue]]
                .map(([label, value]) => <div key={label} className="border bg-card p-3"><dt className="text-xs text-muted-foreground">{label}</dt>
                    <dd className="mono mt-1 text-lg font-medium">{value}</dd></div>)}
        </dl>}
        <SectionPanel title={tabs.find((item) => item.key === tab)?.label}
            action={<SearchInput aria-label="Предмет, договор или клиент" value={query} placeholder="Предмет, идентификатор, договор или клиент"
                onChange={(event) => { setQuery(event.target.value); setPage(1); }} />}>
            <div className="flex flex-wrap items-center gap-2">
                <SelectField aria-label="Статус предмета" className="!w-42" value={status ?? ""} onChange={(value) => { setStatus((value || undefined) as AssetStatus | undefined); setPage(1); }}>
                    <option value="">Все статусы</option>
                    {Object.entries(assetStatuses).map(([key, { label }]) => <option key={key} value={key}>{label}</option>)}
                </SelectField>
                <SelectField aria-label="Вид имущества" className="!w-44" value={assetType} onChange={(value) => { setAssetType(value); setPage(1); }}>
                    <option value="">Все виды имущества</option>
                    {assets.data?.assetTypes.map((type) => <option key={type}>{type}</option>)}
                </SelectField>
                <SelectField aria-label="Подразделение" className="!w-44" value={unit} onChange={(value) => { setUnit(value); setPage(1); }}>
                    <option value="">Все подразделения</option>
                    {assets.data?.units.map((path) => <option key={path}>{path}</option>)}
                </SelectField>
                {(tab === "Register" || tab === "Insurance") && <SelectField aria-label="Страхование" className="!w-44" value={coverage ?? ""}
                    onChange={(value) => { setCoverage((value || undefined) as CoverageFilter | undefined); setPage(1); }}>
                    <option value="">Любая страховка</option>
                    <option value="Active">Действует</option>
                    <option value="Expired">Истекла</option>
                    <option value="Missing">Нет полиса</option>
                </SelectField>}
                {tab === "Supplies" && <>
                    <SearchInput aria-label="Поставщик" placeholder="Поставщик" value={supplier} onChange={(event) => { setSupplier(event.target.value); setPage(1); }} />
                    <label className="flex items-center gap-2"><Checkbox checked={openSupplies} onCheckedChange={(checked) => { setOpenSupplies(checked); setPage(1); }} />Только открытые</label>
                </>}
                {tab === "Insurance" && <>
                    <SearchInput aria-label="Страховщик" placeholder="Страховщик" value={insurer} onChange={(event) => { setInsurer(event.target.value); setPage(1); }} />
                    <SelectField aria-label="Кто платит за страховку" className="!w-42" value={policyPayer ?? ""}
                        onChange={(value) => { setPolicyPayer((value || undefined) as InsurancePayer | undefined); setPage(1); }}>
                        <option value="">Любой плательщик</option>
                        {Object.entries(insurancePayers).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
                    </SelectField>
                </>}
            </div>
            <ErrorBanner error={assets.error} />
            {assets.isLoading && <Skeleton className="h-48" />}
            {assets.data && rows.length === 0 && <EmptyState title="Предметы не найдены" />}
            {rows.length > 0 && <div className="overflow-auto"><Table aria-label="Предметы лизинга">
                <TableHeader><TableRow>{["Предмет", "Договор и клиент", "Статус", ...columns].map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                <TableBody>{rows.map((row) => <TableRow key={`${row.contractId}/${row.index}`} className="align-top">
                    <TableCell><Link className="font-medium text-primary hover:underline" to="/leasing-assets/$contractId/$index"
                        params={{ contractId: String(row.contractId), index: String(row.index) }}>{row.assetType}</Link>
                        <div className="text-xs text-muted-foreground">{row.identifier ?? `Предмет № ${row.index + 1}`}</div>
                    </TableCell>
                    <TableCell><Link className="mono text-primary hover:underline" to="/contracts/$contractId"
                        params={{ contractId: String(row.contractId) }}>{row.contractNumber}</Link><div>{row.clientName}</div></TableCell>
                    <TableCell><AssetStatusBadge status={row.status} /></TableCell>
                    {tab === "Register" && <TableCell className="tabular whitespace-nowrap">{formatMoney(row.remainingPrincipal)} {row.currency}</TableCell>}
                    {tab === "Supplies" && <>
                        <TableCell>{row.supplyReference ?? "—"}<div>{row.supplier ?? "—"}</div></TableCell>
                        <TableCell className={row.deliveryDue && row.deliveryDue < today() && !row.deliveredOn ? "text-red-700" : undefined}>{formatDate(row.deliveryDue)}</TableCell>
                        <TableCell className="tabular">{row.supplyAmount == null ? "—" : `${formatMoney(row.supplyAmount)} ${row.supplyCurrency ?? ""}`}</TableCell>
                        <TableCell className="tabular">{row.supplyPaid > 0 ? `${formatMoney(row.supplyPaid)} ${row.supplyCurrency ?? ""}` : "—"}</TableCell>
                        <TableCell>{formatDate(row.deliveredOn)}</TableCell>
                    </>}
                    {tab === "Insurance" && <TableCell>{row.insurer ?? "—"}{row.policyType && <div>{row.policyType}</div>}</TableCell>}
                    {tab === "Registration" && <>
                        <TableCell>{row.registrationNumber ?? "—"}</TableCell>
                        <TableCell>{formatDate(row.technicalInspectionUntil)}</TableCell>
                    </>}
                    {tab === "Register" && <TableCell>{row.location ?? "—"}</TableCell>}
                    {(tab === "Insurance" || tab === "Register") && <TableCell>
                        {row.insuredThrough ? formatDate(row.insuredThrough) : row.insuranceApplies ? "Нет полиса" : "—"}
                        {row.insuredThrough && row.insuredThrough < today() && <Badge className="ml-2 bg-red-50 text-red-800">Истёк</Badge>}
                    </TableCell>}
                    {tab === "Insurance" && <TableCell>{row.policyPayer ? insurancePayers[row.policyPayer] : "—"}</TableCell>}
                    {tab !== "Supplies" && tab !== "Register" && <TableCell>{row.location ?? "—"}</TableCell>}
                    {(tab === "Register" || tab === "Recovery") && <TableCell>{formatDate(row.lastInspectionOn)}
                        {row.status === "OnLease" && row.nextInspectionOn && <div className={row.nextInspectionOn < today() ? "text-red-700" : "text-muted-foreground"}>
                            Следующий до {formatDate(row.nextInspectionOn)}
                        </div>}
                    </TableCell>}
                </TableRow>)}</TableBody>
            </Table></div>}
            {assets.data && <Pagination page={assets.data.page} total={assets.data.total} size={assets.data.pageSize} onPage={setPage} />}
        </SectionPanel>
    </PageBody>;
}
