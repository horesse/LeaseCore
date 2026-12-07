import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { AlertCircle, Download, Lock } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download } from "@/api/client";
import { useContractGet } from "@/api/generated/contracts/contracts";
import type { ContractDto as Contract, ContractAction as ContractDtoAction, ContractChange, EvaluatedFormula, ItemSnapshot, PartyCard, RevisionKind } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { groupItemsByType, ItemTypePicker } from "@/components/common/item-type-picker";
import { Breadcrumbs } from "@/components/common/page";
import { PageBody, PageHeader, SectionPanel, UnderlineTabs } from "@/components/common/page-header";
import { EMPTY, formatDate, formatMoment, formatMoney, formatNumber, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Permissions, useSession } from "@/lib/session";
import { ScheduleLines } from "@/features/applications/schedule-preview";
import { allocationLabels, scheduleTypeLabels } from "@/features/products/api";
import { ComplianceBadge } from "@/features/parties/compliance";
import { ContractDocuments } from "@/features/documents/contract-documents";
import { ContractLetters } from "@/features/informing/contract-letters";
import { ContractPayments } from "@/features/billing/contract-payments";
import { useAccount, type AccountView } from "@/features/billing/api";
import { AuditTable } from "@/features/audit/audit-table";
import { useContractAudit } from "@/features/audit/api";
import { ContractStatusBadge } from "./contracts-page";
import { contractStatusLabels, formatCharacteristic, labelOf, useContractAction, useContractChanges, useContracts, type ContractAction } from "./api";
import { OverviewTab } from "./contract-overview";
import { LeaseCashFlowDialog } from "./lease-cash-flow";
import { RevisionTimeline } from "./revision-timeline";
import { agreementKinds, useContractAsOf, useDraftMutations } from "./revisions-api";

export type ContractTab = "overview" | "terms" | "items" | "schedule" | "payments" | "revisions" | "documents" | "letters" | "history";

const tabs: { key: ContractTab; label: string }[] = [
    { key: "overview", label: "Обзор" },
    { key: "terms", label: "Условия" },
    { key: "items", label: "Предметы" },
    { key: "schedule", label: "График" },
    { key: "payments", label: "Платежи" },
    { key: "revisions", label: "Редакции" },
    { key: "documents", label: "Документы" },
    { key: "letters", label: "Письма" },
    { key: "history", label: "История" },
];

/** CTR-1, CTR-7: the contract card (design «Шапка договора»); payments come with their day. */
export function ContractPage({ contractId }: { contractId: number }) {
    const contract = useContractGet(contractId);
    if (contract.error) {
        return (
            <>
                <Breadcrumbs items={[{ label: "Договоры", to: "/contracts" }, { label: "Договор" }]} />
                <div className="p-6">
                    <ErrorBanner error={contract.error} />
                </div>
            </>
        );
    }
    if (!contract.data) {
        return (
            <div className="flex flex-col gap-3 p-6">
                <Skeleton className="h-8 w-96" />
                <Skeleton className="h-96" />
            </div>
        );
    }
    return <ContractView contract={contract.data} />;
}

function ContractView({ contract }: { contract: Contract }) {
    const search = useSearch({ from: "/contracts/$contractId" }) as { tab?: ContractTab };
    const navigate = useNavigate();
    const { isStaff, isPartner } = useSession();
    const [cashFlow, setCashFlow] = React.useState(false);
    const account = useAccount(contract.id, null, null, isStaff && !isPartner);
    const ledger = isStaff && !isPartner ? account.data ?? null : null;
    const visibleTabs = tabs.filter(
        (t) => ((t.key !== "payments" && t.key !== "letters") || (isStaff && !isPartner)),
    );
    const tab = visibleTabs.some((t) => t.key === search.tab) ? search.tab! : "overview";
    const { snapshot } = contract;
    const siblings = useContracts({ application: contract.applicationId }, isStaff && !isPartner);

    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Договоры", to: "/contracts" }, { label: contract.number }]}
                title={<>Договор <span className="mono" data-testid="contract-number">{contract.number}</span></>}
                actions={<><Actions contract={contract} /><AgreementButton contract={contract} /></>}>
                <div className="flex flex-wrap items-center gap-x-3 gap-y-1.5 pt-1">
                    <ContractStatusBadge status={contract.status} />
                    <ComplianceBadge status={contract.compliance} />
                    <Link to="/parties/$partyId" params={{ partyId: String(contract.clientId) }} className="font-medium text-foreground hover:underline">
                        {contract.clientName}
                    </Link>
                    <span>
                        {contract.productName}, версия {contract.productVersionNumber}
                    </span>
                    <span>
                        {snapshot.terms.bynSettlement ? `BYN · оговорка к ${contract.currency}` : contract.currency} · {contract.termMonths} мес.
                    </span>
                    <span>подписан {formatDate(contract.signedOn)}</span>
                    <span>
                        из заявления{" "}
                        <Link to="/applications/$applicationId" params={{ applicationId: String(contract.applicationId) }} className="font-mono text-foreground underline">
                            {contract.applicationNumber}
                        </Link>
                    </span>
                </div>
            </PageHeader>
            {(siblings.data?.total ?? 0) > 1 && <div className="flex flex-wrap items-center justify-between gap-2 border bg-blue-50 px-3 py-2 text-[13px]">
                <span>Договор входит в пакет из <strong>{siblings.data!.total}</strong> по заявлению {contract.applicationNumber}</span>
                <Link to="/applications/$applicationId" params={{ applicationId: String(contract.applicationId) }} hash="section-contracts"
                    className="font-medium text-primary underline">К договорам заявления</Link>
            </div>}
            <ContractFigures contract={contract} account={ledger} />
            <UnderlineTabs label="Разделы договора" items={visibleTabs.map((entry) => entry.key === "items" ? { ...entry, count: snapshot.items.length } : entry)} current={tab}
                onSelect={(next) => void navigate({ to: ".", search: { tab: next === "overview" ? undefined : next } as never, replace: true })} />
            <div className="min-w-0">
                {tab === "overview" && <OverviewTab contract={contract} account={ledger} today={today()} />}
                {tab === "terms" && <TermsTab contract={contract} />}
                {tab === "items" && <ContractItems contract={contract} />}
                {tab === "schedule" && (
                    <SectionPanel title="График платежей" action={isStaff && !isPartner && <Button variant="outline" size="sm"
                        onClick={() => setCashFlow(true)}>МСФО 16 · будущие платежи</Button>}>
                        <p className="text-[13px] text-muted-foreground">
                            График редакции {contract.revision.number}, {scheduleTypeLabels[snapshot.terms.scheduleType].toLowerCase()} · день платежа {snapshot.terms.paymentDay} · НДС {formatNumber(snapshot.terms.vatPercent)} % · от{" "}
                            {formatDate(snapshot.terms.scheduleStart)}. Платёж, выпавший на выходной, перенесён на следующий рабочий день.
                        </p>
                        <ScheduleLines schedule={contract.schedule} items={snapshot.items.length}
                            seasonalCoefficients={snapshot.terms.scheduleType === "Seasonal" ? snapshot.terms.seasonalCoefficients : null}
                            charges={ledger?.charges} />
                    </SectionPanel>
                )}
                {tab === "payments" && <ContractPayments contractId={contract.id} />}
                {tab === "revisions" && <RevisionsTab contract={contract} />}
                {tab === "documents" && <ContractDocuments contractId={contract.id} />}
                {tab === "letters" && <ContractLetters contractId={contract.id} />}
                {tab === "history" && <HistoryTab contract={contract} />}
            </div>
            {cashFlow && <LeaseCashFlowDialog contract={contract} onClose={() => setCashFlow(false)} />}
        </PageBody>
    );
}

function ContractFigures({ contract, account }: { contract: Contract; account: AccountView | null }) {
    const planned = contract.schedule.lines.filter((line) => line.date >= today());
    const unpaid = account?.charges.filter((charge) => charge.kind !== "Penalty" && charge.outstanding > 0) ?? [];
    const next = unpaid.find((charge) => charge.dueDate >= (account?.balance.date ?? today()));
    const plannedNext = planned[0];
    const nextAmount = account ? next?.outstanding : plannedNext?.total;
    const nextDate = account ? next?.dueDate : plannedNext?.date;
    const tiles = [
        { label: account ? "Следующий платёж" : "Следующий по графику", amount: nextAmount, note: formatDate(nextDate), id: "overview-next" },
        { label: account ? "Осталось по графику" : "Предстоит по графику",
            amount: account ? unpaid.reduce((sum, charge) => sum + charge.outstanding, 0) : planned.reduce((sum, line) => sum + line.total, 0),
            note: `${account ? unpaid.length : planned.length} по графику`, id: "overview-remaining" },
        ...(account ? [
            { label: "Просрочено", amount: account.balance.overdue, note: account.balance.overdueSince ? `с ${formatDate(account.balance.overdueSince)}` : undefined, id: "overview-overdue" },
            { label: "Аванс на лицевом счёте", amount: account.balance.advance, note: undefined, id: "overview-advance" },
        ] : []),
    ];
    return <dl className={cn("grid grid-cols-2 gap-px border bg-border", account && "xl:grid-cols-4")}>
        {tiles.map(({ label, amount, note, id }) => <div key={id} className="min-w-0 bg-card px-4 py-3" data-testid={id}>
            <dt className="text-xs text-muted-foreground">{label}</dt>
            <dd className={cn("mono text-lg font-medium", id === "overview-overdue" && !!amount && "text-red-700")}>
                {amount == null ? EMPTY : `${formatMoney(amount)} ${contract.currency}`}
            </dd>
            {note && <dd className="text-xs text-muted-foreground">{note}</dd>}
        </div>)}
    </dl>;
}

// E4: the terms as the revision copied them; the toggle shows next to each value what its source says today.

function TermsTab({ contract }: { contract: Contract }) {
    const toast = useToast();
    const [showChanges, setShowChanges] = React.useState(false);
    const changes = useContractChanges(contract.id, showChanges);
    const { snapshot } = contract;
    const change = (path: string): ContractChange | undefined => (showChanges ? changes.data?.find((c) => c.path === path) : undefined);

    return (
        <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center gap-3 border bg-card px-4 py-3 text-[13px] text-zinc-700">
                <Lock className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                <span className="min-w-0 flex-1" data-testid="snapshot-note">
                    Данные зафиксированы в редакции {contract.revision.number} при подписании {formatDate(contract.revision.signedOn)}. Изменения в карточках лиц, справочниках и продукте на
                    договор и его печатные формы не влияют.
                </span>
                <label className="flex shrink-0 items-center gap-2 font-medium text-foreground">
                    <Switch checked={showChanges} onCheckedChange={setShowChanges} aria-label="Показывать, что изменилось с тех пор" />
                    Показывать, что изменилось с тех пор
                </label>
            </div>
            {showChanges && <ErrorBanner error={changes.error} />}
            {showChanges && changes.data?.length === 0 && <p className="text-[13px] text-muted-foreground">С подписания в источниках ничего не изменилось.</p>}

            <div className="grid grid-cols-2 items-start gap-4">
                <div className="flex min-w-0 flex-col gap-4">
                    <SectionPanel title="Стороны">
                            <Facts>
                                <PartyFact label="Лизингополучатель" card={snapshot.client} change={change("client")} />
                                {snapshot.suppliers.map((s) => (
                                    <PartyFact key={s.party.id} label="Поставщик" card={s} change={change(`party:${s.party.id}`)} />
                                ))}
                                {snapshot.participants.map((p) => (
                                    <PartyFact key={`${p.role}-${p.card.party.id}`} label={p.roleName} card={p.card} change={change(`party:${p.card.party.id}`)} />
                                ))}
                            </Facts>
                    </SectionPanel>
                    <SectionPanel title="График и выкуп">
                            <Facts>
                                <Fact label="Тип графика">
                                    {scheduleTypeLabels[snapshot.terms.scheduleType]} · день платежа {snapshot.terms.paymentDay}
                                </Fact>
                                <Fact label="Начало графика">{formatDate(snapshot.terms.scheduleStart)}</Fact>
                                <Fact label="НДС">{formatNumber(snapshot.terms.vatPercent)} %</Fact>
                                <Fact label="Выкупная стоимость">{formatNumber(snapshot.terms.buyoutPercent)} %</Fact>
                            </Facts>
                    </SectionPanel>
                </div>
                <div className="flex min-w-0 flex-col gap-4">
                    <SectionPanel title="Финансовые условия">
                            <Facts>
                                <Fact label="Валюта и срок">
                                    {snapshot.terms.currency} · {snapshot.terms.termMonths} мес.
                                </Fact>
                                <Fact label="Аванс">
                                    {formatNumber(snapshot.terms.advancePercent)} % · финансирование {formatMoney(snapshot.financed)} {snapshot.terms.currency}
                                </Fact>
                                <Fact label="Ставка, % годовых">
                                    <Formulas items={snapshot.items} pick={(i) => i.rate} />
                                </Fact>
                                <Fact label="Мин. аванс, % на дату подписания">
                                    <Formulas items={snapshot.items} pick={(i) => i.minAdvance} />
                                </Fact>
                                <Fact label="Комиссия">
                                    <Formulas items={snapshot.items} pick={(i) => i.commission} />
                                </Fact>
                                {snapshot.terms.agentFee != null && (
                                    <Fact label="Вознаграждение агента">
                                        {formatNumber(snapshot.terms.agentFeePercent ?? 0)} % · {formatMoney(snapshot.terms.agentFee)} {snapshot.terms.currency}
                                    </Fact>
                                )}
                            </Facts>
                    </SectionPanel>
                    <SectionPanel title="Разнесение и продукт">
                            <Facts>
                                <Fact label="Очерёдность">{labelOf(allocationLabels, snapshot.terms.allocationStrategy)}</Fact>
                                <Fact label="Курс">
                                    НБ РБ {snapshot.terms.exchangeRateMarkupPercent >= 0 ? "+" : ""}
                                    {formatNumber(snapshot.terms.exchangeRateMarkupPercent)} %
                                </Fact>
                                <Fact label="Пеня">{formatNumber(snapshot.terms.penaltyRatePerDay)} % в день</Fact>
                                <Fact label="Продукт">
                                    {snapshot.product.name}, версия {snapshot.product.versionNumber}
                                    <Now change={change("product")} prefix="Сейчас действует" />
                                </Fact>
                            </Facts>
                    </SectionPanel>
                </div>

                <div className="col-span-2"><ContractItems contract={contract} change={change} /></div>

                {snapshot.leaseback && <SectionPanel title="Возвратный лизинг" className="col-span-2">
                    <p className="text-sm">Продавец имущества · {contract.clientName}</p>
                    <ul>{snapshot.leaseback.valuations?.map((valuation) => <li key={valuation.itemIndex} className="border-t py-2 text-sm">
                        Предмет № {valuation.itemIndex + 1} · {valuation.inventoryNumber} · оценка {formatMoney(valuation.marketValue ?? 0)} {contract.currency}
                        {" · "}{valuation.valuer} · {formatDate(valuation.valuedOn)}
                    </li>)}</ul>
                </SectionPanel>}
                {!!snapshot.collateral?.length && <SectionPanel title="Залоги" className="col-span-2">
                    <ul>{snapshot.collateral.map((pledge, index) => <li key={index} className="border-b py-2 text-sm">
                        {pledge.name} · {pledge.identifier ?? "—"} · {formatMoney(pledge.value ?? 0)} {pledge.currency}
                    </li>)}</ul>
                </SectionPanel>}

                {snapshot.files.length > 0 && (
                    <SectionPanel title="Документы заявления" action={<span className="text-xs text-muted-foreground">При подписании</span>} className="col-span-2">
                        <ul className="grid grid-cols-3 gap-2.5 text-[13px]">
                            {snapshot.files.map((f) => {
                                const kind = f.name.split(".").pop()?.toUpperCase() ?? "";
                                return (
                                    <li key={f.fileId}>
                                        <button
                                            type="button"
                                            className="flex w-full items-center gap-2.5 border px-3 py-2.5 text-left hover:bg-zinc-50"
                                            aria-label={`Скачать ${f.name}`}
                                            onClick={() =>
                                                void download(`/api/applications/${contract.applicationId}/files/${f.fileId}`, f.name).catch((e: unknown) =>
                                                    toast.error(e instanceof ApiError ? e.summary : "Не удалось скачать файл"),
                                                )
                                            }
                                        >
                                            <span
                                                aria-hidden
                                                className={cn(
                                                    "flex size-8 shrink-0 items-center justify-center text-[10px] font-semibold",
                                                    kind === "PDF" ? "bg-red-100 text-red-800" : kind === "XLSX" ? "bg-green-100 text-green-800" : kind === "DOCX" ? "bg-blue-100 text-blue-800" : "bg-zinc-100 text-zinc-700",
                                                )}
                                            >
                                                {kind}
                                            </span>
                                            <span className="min-w-0 grow truncate font-medium">{f.name}</span>
                                            <Download className="size-4 shrink-0 text-zinc-500" aria-hidden />
                                        </button>
                                    </li>
                                );
                            })}
                        </ul>
                    </SectionPanel>
                )}
            </div>
        </div>
    );
}

function Facts({ children }: { children: React.ReactNode }) {
    return <dl className="divide-y divide-zinc-100 text-[13px]">{children}</dl>;
}

function Fact({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="grid grid-cols-[minmax(110px,32%)_minmax(0,1fr)] gap-3 py-2 first:pt-0 last:pb-0">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="flex min-w-0 flex-col gap-1 wrap-anywhere">{children}</dd>
        </div>
    );
}

function PartyFact({ label, card, change }: { label: string; card: PartyCard; change?: ContractChange }) {
    const party = card.party;
    return (
        <Fact label={label}>
            <span>
                <Link to="/parties/$partyId" params={{ partyId: String(party.id) }} className="font-medium hover:underline">
                    {party.displayName}
                </Link>
                {party.unp && <span className="text-muted-foreground"> · УНП {party.unp}</span>}
                {card.legalFormName && <span className="text-muted-foreground"> · {card.legalFormName}</span>}
            </span>
            <Now change={change} prefix="Сейчас в карточке" />
        </Fact>
    );
}

function ContractItems({ contract, change = () => undefined }: { contract: Contract; change?: (path: string) => ContractChange | undefined }) {
    const { snapshot } = contract;
    const { isStaff, has } = useSession();
    const [query, setQuery] = React.useState("");
    const [active, setActive] = React.useState<string>();
    const groups = groupItemsByType(snapshot.items, (item) => ({ key: String(item.assetTypeId), name: item.assetTypeName }));
    const group = groups.find((entry) => entry.key === active) ?? groups[0];
    const items = group?.items ?? [];
    const columns = [...new Map(items.flatMap((i) => i.characteristics).map((c) => [c.code, c.name])).entries()];
    const search = query.trim().toLocaleLowerCase();
    const shown = items.filter((item) => !search || [item.index + 1,
        ...item.characteristics.flatMap((c) => [c.display, c.value])].some((value) =>
            String(value ?? "").toLocaleLowerCase().includes(search)));
    return (
        <SectionPanel title={`Предметы лизинга · ${snapshot.items.length}`}
            action={snapshot.items.length > 1 && <input className="h-8 rounded border bg-card px-2 text-sm" aria-label="Поиск по предметам договора"
                placeholder={groups.length > 1 ? "Поиск в группе" : "Поиск по предметам"} value={query} onChange={(event) => setQuery(event.target.value)} />}>
            <ItemTypePicker groups={groups} active={group?.key} onSelect={(key) => { setActive(key); setQuery(""); }} />
            <div className="max-h-[520px] overflow-auto">
        <Table aria-label="Предметы лизинга" className="[&_table]:min-w-max">
            <TableHeader>
                <TableRow>
                    <TableHead>Предмет</TableHead>
                    {columns.map(([code, name]) => (
                        <TableHead key={code}>{name}</TableHead>
                    ))}
                    <TableHead className="text-right">Стоимость в графике, {snapshot.terms.currency}</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {shown.map((item) => (
                    <TableRow key={item.index}>
                        <TableCell className="align-top">
                            {isStaff && has(Permissions.ContractRead)
                                ? <Link className="text-primary hover:underline" to="/leasing-assets/$contractId/$index"
                                    params={{ contractId: String(contract.id), index: String(item.index) }}>{item.assetTypeName}</Link>
                                : item.assetTypeName} {snapshot.items.length > 1 ? item.index + 1 : ""}
                        </TableCell>
                        {columns.map(([code]) => (
                            <TableCell key={code} className="align-top">
                                <CharacteristicCell item={item} code={code} change={change} />
                            </TableCell>
                        ))}
                        <TableCell className="tabular text-right align-top">
                            {formatMoney(item.cost)}
                            {(item.purchasePrice != null || !!item.manufacturerSubsidy) && <div className="text-xs text-muted-foreground">
                                Покупка {formatMoney(item.purchasePrice ?? item.cost + (item.manufacturerSubsidy ?? 0))} {item.purchaseCurrency ?? snapshot.terms.currency}
                                {item.purchaseExchangeRate != null && ` · курс ${item.purchaseExchangeRate.toLocaleString("ru-RU", { maximumFractionDigits: 8 })}`}
                            </div>}
                            {item.manufacturerSubsidy ? <div className="text-xs text-muted-foreground">
                                Субсидия {formatMoney(item.manufacturerSubsidy)} {item.purchaseCurrency ?? snapshot.terms.currency} · {item.subsidyBasis}
                            </div> : null}
                        </TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
            </div>
            {shown.length === 0 && <p className="text-sm text-muted-foreground">По вашему запросу предметы не найдены.</p>}
        </SectionPanel>
    );
}

function CharacteristicCell({ item, code, change }: { item: ItemSnapshot; code: string; change: (path: string) => ContractChange | undefined }) {
    const value = item.characteristics.find((c) => c.code === code);
    if (!value || value.value === null || value.value === undefined) return <span className="text-muted-foreground">{EMPTY}</span>;
    const codes = value.dictionaryCode ? (Array.isArray(value.value) ? value.value.map(String) : [String(value.value)]) : [];
    const changed = codes.map((c) => change(`dictionary:${value.dictionaryCode}:${c}`)).filter((c): c is ContractChange => !!c);
    return (
        <span className="flex flex-col gap-1">
            <span>{value.display ?? formatCharacteristic(value.value, value.type, code === item.operations?.identifierCharacteristic)}
                {value.unit ? ` ${value.unit}` : ""}</span>
            {changed.map((c) => (
                <Now key={c.path} change={c} prefix="В справочнике сейчас" quote />
            ))}
        </span>
    );
}

/** E4: what the source says today, under the value the revision keeps. */
function Now({ change, prefix, quote }: { change?: ContractChange; prefix: string; quote?: boolean }) {
    if (!change) return null;
    return (
        <span className="w-fit bg-amber-50 px-2 py-0.5 text-xs text-amber-900" data-testid="snapshot-change">
            {prefix}: {quote ? `«${change.now}»` : change.now}
        </span>
    );
}

/** FRM-8: the expression and its result on the signing date; a fixed value has no expression. */
function Formulas({ items, pick }: { items: ItemSnapshot[]; pick: (item: ItemSnapshot) => EvaluatedFormula }) {
    const distinct = [...new Map(items.map((i) => [`${pick(i).expression}|${pick(i).value}`, i])).values()];
    return (
        <span className="flex flex-col gap-1">
            {distinct.map((item) => {
                const formula = pick(item);
                return (
                    <span key={item.index} className="flex flex-wrap items-center gap-2" data-testid={`formula-${formula.code}`}>
                        {items.length > 1 && distinct.length > 1 && <span className="text-muted-foreground">{item.assetTypeName} {item.index + 1}:</span>}
                        {formula.expression && (
                            <>
                                <code className="max-w-full border bg-zinc-50 px-1.5 py-0.5 text-[12px] mono wrap-anywhere">{formula.expression}</code>
                                <span className="text-muted-foreground">=</span>
                            </>
                        )}
                        <b className="mono font-medium">{formula.value === null ? EMPTY : formatNumber(formula.value)}</b>
                    </span>
                );
            })}
        </span>
    );
}

/** CTR-3–5: the revisions with both dates, and the contract on a date as known now or on another date. */
function RevisionsTab({ contract }: { contract: Contract }) {
    // CTR-9: a click on the timeline opens the panel below on that point.
    const [point, setPoint] = React.useState<{ on: string; known: string; key: number } | null>(null);
    const latest = [...contract.revisions].sort((a, b) => (a.effectiveFrom < b.effectiveFrom ? 1 : a.effectiveFrom > b.effectiveFrom ? -1 : a.signedAt < b.signedAt ? 1 : -1))[0];
    return (
        <div className="flex max-w-[1100px] flex-col gap-5">
            {contract.draft && (
                <div className="flex items-center gap-3 border border-amber-200 bg-amber-50 px-4 py-3 text-[13px] text-amber-900" data-testid="draft-note">
                    <span className="grow">
                        Черновик редакции {contract.draft.number}: {contract.draft.kindName.toLowerCase()}, версия {contract.draft.version}, начат {formatMoment(contract.draft.createdAt)}
                        {contract.draft.createdByName ? `, ${contract.draft.createdByName}` : ""}.
                    </span>
                    <Link to="/contracts/$contractId/draft" params={{ contractId: String(contract.id) }} className="font-medium underline">
                        Открыть черновик
                    </Link>
                </div>
            )}
            <Table aria-label="Редакции">
                <TableHeader>
                    <TableRow>
                        <TableHead className="w-24">Редакция</TableHead>
                        <TableHead>Вид</TableHead>
                        <TableHead className="w-32">Подписана</TableHead>
                        <TableHead className="w-32">Действует с</TableHead>
                        <TableHead className="w-44">Записана</TableHead>
                        <TableHead>Кем</TableHead>
                        <TableHead>Основание</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {contract.revisions.map((r) => (
                        <TableRow key={r.id} data-testid={`revision-${r.number}`}>
                            <TableCell>
                                {r.number}
                                {r.id === contract.revision.id && <span className="ml-2 text-xs text-muted-foreground">действует</span>}
                                {r.id !== contract.revision.id && r.id === latest?.id && <span className="ml-2 text-xs text-muted-foreground">с {formatDate(r.effectiveFrom)}</span>}
                            </TableCell>
                            <TableCell>{r.kindName}</TableCell>
                            <TableCell className="tabular">{formatDate(r.signedOn)}</TableCell>
                            <TableCell className="tabular">
                                {formatDate(r.effectiveFrom)}
                                {r.effectiveFrom < r.signedOn && <span className="ml-1.5 text-xs text-amber-700">задним числом</span>}
                            </TableCell>
                            <TableCell className="tabular">{formatMoment(r.signedAt)}</TableCell>
                            <TableCell>{r.signedByName ?? EMPTY}</TableCell>
                            <TableCell className="max-w-[260px] truncate" title={r.basis ?? undefined}>
                                {r.basis ?? EMPTY}
                            </TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            <RevisionTimeline
                revisions={contract.revisions}
                end={contract.schedule.lines.at(-1)?.date ?? contract.revision.effectiveFrom}
                onPick={(on, known) => {
                    setPoint({ on, known, key: Date.now() });
                    document.getElementById("as-of")?.scrollIntoView({ behavior: "smooth", block: "start" });
                }}
            />
            <AsOfPanel key={point?.key} contract={contract} initial={point} />
        </div>
    );
}

/** CTR-5: «договор на дату D» and «договор на дату D, как мы знали на дату K». */
function AsOfPanel({ contract, initial }: { contract: Contract; initial: { on: string; known: string } | null }) {
    const [on, setOn] = React.useState<string | null>(initial?.on ?? today());
    const [known, setKnown] = React.useState<string | null>(initial?.known ?? null);
    const [asKnown, setAsKnown] = React.useState(initial !== null);
    const result = useContractAsOf(contract.id, on, asKnown ? known : null);
    const [showSchedule, setShowSchedule] = React.useState(false);
    const data = result.data;

    return (
        <SectionPanel id="as-of" title="Договор на дату">
            <div className="flex flex-wrap items-end gap-4">
                <div className="flex w-40 flex-col gap-2">
                    <Label htmlFor="as-of-on">На дату</Label>
                    <DateInput id="as-of-on" value={on} onValueChange={setOn} />
                </div>
                <label className="flex h-9 items-center gap-2 text-sm">
                    <Switch checked={asKnown} onCheckedChange={(v) => { setAsKnown(v); if (v && !known) setKnown(on); }} aria-label="Как мы знали на дату" />
                    как мы знали на дату
                </label>
                {asKnown && (
                    <div className="flex w-40 flex-col gap-2">
                        <Label htmlFor="as-of-known">Знали на</Label>
                        <DateInput id="as-of-known" value={known} onValueChange={setKnown} />
                    </div>
                )}
            </div>
            <ErrorBanner error={result.error} />
            {data && (
                <div className="flex flex-col gap-3 text-sm" data-testid="as-of-result">
                    {data.revision === null || data.snapshot === null || data.schedule === null ? (
                        <p className="text-muted-foreground">
                            На {formatDate(data.on)} договор ещё не действовал{data.knownOn ? ` (по тому, что знали на ${formatDate(data.knownOn)})` : ""}.
                        </p>
                    ) : (
                        <>
                            <p>
                                На {formatDate(data.on)}
                                {data.knownOn ? `, как знали на ${formatDate(data.knownOn)},` : ""} действует{" "}
                                <b className="font-medium" data-testid="as-of-revision">
                                    редакция {data.revision.number}
                                </b>{" "}
                                ({data.revision.kindName.toLowerCase()}, подписана {formatDate(data.revision.signedOn)}, действует с {formatDate(data.revision.effectiveFrom)}, записана{" "}
                                {formatMoment(data.revision.signedAt)}).
                            </p>
                            <Facts>
                                <Fact label="Срок и график">
                                    {data.snapshot.terms.termMonths} мес. · {scheduleTypeLabels[data.snapshot.terms.scheduleType].toLowerCase()} · день платежа {data.snapshot.terms.paymentDay}
                                </Fact>
                                <Fact label="Лизингополучатель">{data.snapshot.client.party.displayName}</Fact>
                                <Fact label="Следующий платёж после даты">
                                    {(() => {
                                        const next = data.schedule.lines.find((l) => l.kind !== "Advance" && l.date > data.on);
                                        return next ? `${formatMoney(next.total)} ${data.schedule.currency} · ${formatDate(next.date)}` : EMPTY;
                                    })()}
                                </Fact>
                            </Facts>
                            <Button variant="outline" size="sm" className="self-start" onClick={() => setShowSchedule((s) => !s)}>
                                {showSchedule ? "Скрыть график" : "Показать график редакции"}
                            </Button>
                            {showSchedule && (
                                <ScheduleLines
                                    schedule={data.schedule}
                                    items={data.snapshot.items.length}
                                    seasonalCoefficients={data.snapshot.terms.scheduleType === "Seasonal" ? data.snapshot.terms.seasonalCoefficients : null}
                                />
                            )}
                        </>
                    )}
                </div>
            )}
        </SectionPanel>
    );
}

/** CTR-3, CTR-6: a new supplementary agreement starts as a draft of the chosen kind; an open draft is opened instead. */
function AgreementButton({ contract }: { contract: Contract }) {
    const navigate = useNavigate();
    const { open } = useDraftMutations(contract.id);
    const [choosing, setChoosing] = React.useState(false);
    const [kind, setKind] = React.useState<RevisionKind>("Restructuring");
    const go = () => void navigate({ to: "/contracts/$contractId/draft", params: { contractId: String(contract.id) } });

    if (contract.draft) {
        return (
            <Button variant="outline" onClick={go} data-testid="open-draft">
                Черновик редакции {contract.draft.number}
            </Button>
        );
    }
    if (!contract.actions.includes("Revise")) return null;

    const start = async () => {
        try {
            await open.mutateAsync({ id: contract.id, data: { kind } });
            setChoosing(false);
            go();
        } catch {
            // shown in the dialog
        }
    };

    return (
        <>
            <Button onClick={() => { open.reset(); setChoosing(true); }}>Новое допсоглашение</Button>
            <EditDrawer
                open={choosing} onOpenChange={setChoosing}
                title="Новое допсоглашение"
                description="Вид определяет, какие поля можно менять. Черновик сохраняется версиями, подписывается отдельно."
                footer={<><Button variant="outline" onClick={() => setChoosing(false)}>
                            Отмена
                        </Button>
                        <Button disabled={open.isPending} onClick={() => void start()}>
                            Создать черновик
                        </Button></>}
            >
                    <ErrorBanner error={open.error} />
                    <div role="radiogroup" aria-label="Вид допсоглашения" className="flex flex-col gap-1.5">
                        {agreementKinds.map((k) => (
                            <label
                                key={k.kind}
                                className={cn("flex cursor-pointer gap-3  border px-3.5 py-2.5", kind === k.kind ? "border-selected bg-zinc-50" : "hover:bg-zinc-50")}
                            >
                                <input type="radio" name="agreement-kind" value={k.kind} checked={kind === k.kind} onChange={() => setKind(k.kind)} className="mt-1" />
                                <span className="flex flex-col gap-0.5">
                                    <span className="text-sm font-medium">{k.label}</span>
                                    <span className="text-[13px] text-muted-foreground">{k.description}</span>
                                </span>
                            </label>
                        ))}
                    </div>
            </EditDrawer>
        </>
    );
}

function HistoryTab({ contract }: { contract: Contract }) {
    const { isStaff, isPartner } = useSession();
    const staff = isStaff && !isPartner;
    const audit = useContractAudit(contract.id, staff);
    return (
        <div className="flex flex-col gap-6">
            <SectionPanel title="Статусы">
                <Table aria-label="История статусов" className="max-w-[900px]">
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-32">Статус</TableHead>
                            <TableHead className="w-28">Дата</TableHead>
                            <TableHead className="w-44">Записано</TableHead>
                            <TableHead className="w-48">Кем</TableHead>
                            <TableHead>Комментарий</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {[...contract.history].reverse().map((h, i) => (
                            <TableRow key={i}>
                                <TableCell>{contractStatusLabels[h.status]}</TableCell>
                                <TableCell className="tabular">{formatDate(h.on)}</TableCell>
                                <TableCell className="tabular">{formatMoment(h.at)}</TableCell>
                                <TableCell>{h.byName ?? EMPTY}</TableCell>
                                <TableCell>{h.comment ?? EMPTY}</TableCell>
                            </TableRow>
                        ))}
                    </TableBody>
                </Table>
            </SectionPanel>
            {staff && (
                <SectionPanel title="Журнал изменений" action={<Link to="/admin/audit" search={{ entity: "contracts.Contract", id: contract.id }}>Открыть в журнале</Link>}>
                    <ErrorBanner error={audit.error} />
                    {audit.isLoading ? <Skeleton className="h-24" /> : audit.data && <AuditTable entries={audit.data} showObject={false} />}
                </SectionPanel>
            )}
        </div>
    );
}

// CTR-7: each step asks for its business date; termination also for the reason.

const actions: Record<ContractAction, { label: string; title: string; date: string; description: string; allowedBy: ContractDtoAction }> = {
    activate: {
        label: "Передать предмет",
        title: "Передать предмет лизинга?",
        date: "Дата передачи",
        description: "Договор перейдёт в статус «Действует» с даты акта приёма-передачи.",
        allowedBy: "Activate",
    },
    buyout: { label: "Выкуп", title: "Оформить выкуп?", date: "Дата выкупа", description: "Клиент выкупил предмет, договор закрывается.", allowedBy: "BuyOut" },
    complete: { label: "Завершить", title: "Завершить договор?", date: "Дата завершения", description: "Все платежи по графику внесены, договор закрывается.", allowedBy: "Complete" },
    terminate: {
        label: "Расторгнуть",
        title: "Расторгнуть договор?",
        date: "Дата расторжения",
        description: "Договор закрывается досрочно. Причина попадёт в историю договора.",
        allowedBy: "Terminate",
    },
};

function Actions({ contract }: { contract: Contract }) {
    const toast = useToast();
    const mutation = useContractAction(contract.id);
    const [open, setOpen] = React.useState<ContractAction | null>(null);
    const [date, setDate] = React.useState<string | null>(today());
    const [comment, setComment] = React.useState("");
    // ORG-20: the steps the server offers this caller on this contract.
    const available = (Object.keys(actions) as ContractAction[]).filter((a) => contract.actions.includes(actions[a].allowedBy));
    if (available.length === 0) return null;
    const current = open ? actions[open] : null;
    const conflict = mutation.error instanceof ApiError && mutation.error.status === 409;

    const start = (action: ContractAction) => {
        mutation.reset();
        setDate(today());
        setComment("");
        setOpen(action);
    };
    const confirm = async () => {
        if (!open || !date) return;
        try {
            await mutation.mutateAsync({ action: open, version: contract.version, date, comment: comment.trim() || undefined });
            toast.success(`Договор ${contract.number}: ${actions[open].label.toLowerCase()}`);
            setOpen(null);
        } catch {
            // shown in the dialog
        }
    };

    return (
        <div className="flex items-center gap-2">
            {available.map((a) => (
                <Button key={a} variant={a === "terminate" ? "ghost" : "outline"} onClick={() => start(a)}>
                    {actions[a].label}
                </Button>
            ))}
            <Modal
                open={open !== null} onOpenChange={(o) => !o && setOpen(null)}
                title={current?.title}
                description={current?.description}
                footer={<><Button variant="outline" onClick={() => setOpen(null)}>
                            Отмена
                        </Button>
                        <Button
                            variant={open === "terminate" ? "destructive" : "default"}
                            disabled={mutation.isPending || !date || (open === "terminate" && !comment.trim())}
                            onClick={() => void confirm()}
                        >
                            {current?.label}
                        </Button></>}
            >
                    {mutation.error ? (
                        conflict ? (
                            <div role="alert" className="flex items-start gap-2 border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900">
                                <AlertCircle className="mt-0.5 size-4 shrink-0" aria-hidden />
                                {(mutation.error as ApiError).summary}
                            </div>
                        ) : (
                            <ErrorBanner error={mutation.error} />
                        )
                    ) : null}
                    <div className="flex flex-col gap-2">
                        <Label htmlFor="action-date">{current?.date}</Label>
                        <DateInput id="action-date" value={date} onValueChange={setDate} />
                    </div>
                    <div className="flex flex-col gap-2">
                        <Label htmlFor="action-comment">{open === "terminate" ? "Причина" : "Комментарий"}</Label>
                        <Textarea id="action-comment" rows={3} value={comment} onChange={(e) => setComment(e.target.value)} />
                    </div>
            </Modal>
        </div>
    );
}
