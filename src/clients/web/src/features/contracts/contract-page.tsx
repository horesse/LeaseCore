import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { AlertCircle, Download, FileText, Lock } from "lucide-react";
import { toast } from "sonner";
import { ApiError, download } from "@/api/client";
import { useContractGet } from "@/api/generated/contracts/contracts";
import type { ContractDto as Contract, ContractAction as ContractDtoAction, ContractChange, EvaluatedFormula, ItemSnapshot, PartyCard, RevisionKind } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Label } from "@/components/ui/label";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { EMPTY, formatDate, formatMoment, formatMoney, formatNumber, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { Features, useSession } from "@/lib/session";
import { ScheduleLines } from "@/features/applications/schedule-preview";
import { allocationLabels, scheduleTypeLabels } from "@/features/products/api";
import { ComplianceBadge } from "@/features/parties/compliance";
import { ContractDocuments } from "@/features/documents/contract-documents";
import { ContractLetters } from "@/features/informing/contract-letters";
import { ContractPayments } from "@/features/billing/contract-payments";
import { AuditTable } from "@/features/audit/audit-table";
import { useContractAudit } from "@/features/audit/api";
import { ContractStatusBadge } from "./contracts-page";
import { contractStatusLabels, labelOf, useContractAction, useContractChanges, type ContractAction } from "./api";
import { OverviewTab } from "./contract-overview";
import { RevisionTimeline } from "./revision-timeline";
import { agreementKinds, useContractAsOf, useDraftMutations } from "./revisions-api";

export type ContractTab = "overview" | "terms" | "schedule" | "payments" | "revisions" | "documents" | "letters" | "history";

const tabs: { key: ContractTab; label: string }[] = [
    { key: "overview", label: "Обзор" },
    { key: "terms", label: "Условия" },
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
    const { isStaff, isPartner, hasFeature } = useSession();
    const visibleTabs = tabs.filter(
        (t) => ((t.key !== "payments" && t.key !== "letters") || (isStaff && !isPartner)) && (t.key !== "letters" || hasFeature(Features.Informing)),
    );
    const tab = visibleTabs.some((t) => t.key === search.tab) ? search.tab! : "overview";
    const { snapshot } = contract;

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Договоры", to: "/contracts" }, { label: contract.number }]} />
            <div className="flex items-start gap-4 px-8 pt-5">
                <span aria-hidden className="flex size-12 shrink-0 items-center justify-center rounded-[10px] bg-indigo-50 text-indigo-800">
                    <FileText className="size-[22px]" strokeWidth={1.8} />
                </span>
                <div className="flex grow flex-col gap-1.5">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">
                            Договор <span className="font-mono text-xl" data-testid="contract-number">{contract.number}</span>
                        </h1>
                        <ContractStatusBadge status={contract.status} />
                        <ComplianceBadge status={contract.compliance} />
                    </div>
                    <div className="flex flex-wrap gap-x-4 gap-y-1 text-[13px] text-muted-foreground">
                        <Link to="/parties/$partyId" params={{ partyId: String(contract.clientId) }} className="font-medium text-foreground hover:underline">
                            {contract.clientName}
                        </Link>
                        <span>
                            {contract.productName}, версия {contract.productVersionNumber}
                        </span>
                        <span>
                            {contract.currency} · {contract.termMonths} мес.
                        </span>
                        <span>подписан {formatDate(contract.signedOn)}</span>
                        <span>
                            из заявления{" "}
                            <Link to="/applications/$applicationId" params={{ applicationId: String(contract.applicationId) }} className="font-mono text-foreground underline">
                                {contract.applicationNumber}
                            </Link>
                        </span>
                    </div>
                </div>
                <div className="flex shrink-0 items-center gap-2">
                    <Actions contract={contract} />
                    <AgreementButton contract={contract} />
                </div>
            </div>
            <nav className="mt-4 flex gap-1 border-b px-8" aria-label="Разделы договора">
                {visibleTabs.map((t) => (
                    <button
                        key={t.key}
                        type="button"
                        aria-current={t.key === tab ? "page" : undefined}
                        onClick={() => void navigate({ to: ".", search: { tab: t.key === "overview" ? undefined : t.key } as never, replace: true })}
                        className={cn(
                            "-mb-px h-9 border-b-2 px-3 text-sm",
                            t.key === tab ? "border-foreground font-medium text-foreground" : "border-transparent text-muted-foreground hover:text-foreground",
                        )}
                    >
                        {t.label}
                    </button>
                ))}
            </nav>
            <div className="px-8 py-5">
                {tab === "overview" && <OverviewTab contract={contract} withAccount={isStaff && !isPartner} today={today()} />}
                {tab === "terms" && <TermsTab contract={contract} />}
                {tab === "schedule" && (
                    <section aria-label="График платежей" className="flex flex-col gap-4">
                        <p className="text-[13px] text-muted-foreground">
                            График редакции {contract.revision.number}, {scheduleTypeLabels[snapshot.terms.scheduleType].toLowerCase()} · НДС {formatNumber(snapshot.terms.vatPercent)} % · от{" "}
                            {formatDate(snapshot.terms.scheduleStart)}. Платёж, выпавший на выходной, перенесён на следующий рабочий день.
                        </p>
                        <ScheduleLines schedule={contract.schedule} items={snapshot.items.length} seasonalCoefficients={snapshot.terms.scheduleType === "Seasonal" ? snapshot.terms.seasonalCoefficients : null} />
                    </section>
                )}
                {tab === "payments" && <ContractPayments contractId={contract.id} />}
                {tab === "revisions" && <RevisionsTab contract={contract} />}
                {tab === "documents" && <ContractDocuments contractId={contract.id} />}
                {tab === "letters" && <ContractLetters contractId={contract.id} />}
                {tab === "history" && <HistoryTab contract={contract} />}
            </div>
        </div>
    );
}

// E4: the terms as the revision copied them; the toggle shows next to each value what its source says today.

function TermsTab({ contract }: { contract: Contract }) {
    const [showChanges, setShowChanges] = React.useState(false);
    const changes = useContractChanges(contract.id, showChanges);
    const { snapshot } = contract;
    const change = (path: string): ContractChange | undefined => (showChanges ? changes.data?.find((c) => c.path === path) : undefined);
    const columns = [...new Map(snapshot.items.flatMap((i) => i.characteristics).map((c) => [c.code, c.name])).entries()];

    return (
        <div className="flex flex-col gap-4">
            <div className="flex items-center gap-3 rounded-lg border bg-zinc-50 px-4 py-3 text-[13px] text-zinc-700">
                <Lock className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                <span className="grow" data-testid="snapshot-note">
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
                <Section n={1} title="Стороны">
                    <Facts>
                        <PartyFact label="Лизингополучатель" card={snapshot.client} change={change("client")} />
                        {snapshot.suppliers.map((s) => (
                            <PartyFact key={s.party.id} label="Поставщик" card={s} change={change(`party:${s.party.id}`)} />
                        ))}
                        {snapshot.participants.map((p) => (
                            <PartyFact key={`${p.role}-${p.card.party.id}`} label={p.roleName} card={p.card} change={change(`party:${p.card.party.id}`)} />
                        ))}
                    </Facts>
                </Section>

                <Section n={2} title="Деньги">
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
                </Section>

                <Section n={3} title="График и выкуп">
                    <Facts>
                        <Fact label="Тип графика">
                            {scheduleTypeLabels[snapshot.terms.scheduleType]} · день платежа {snapshot.terms.paymentDay}
                        </Fact>
                        <Fact label="Начало графика">{formatDate(snapshot.terms.scheduleStart)}</Fact>
                        <Fact label="НДС">{formatNumber(snapshot.terms.vatPercent)} %</Fact>
                        <Fact label="Выкупная стоимость">{formatNumber(snapshot.terms.buyoutPercent)} %</Fact>
                    </Facts>
                </Section>

                <Section n={4} title="Разнесение и продукт">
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
                </Section>

                <Section n={5} title="Предметы лизинга" className="col-span-2">
                    <Table aria-label="Предметы лизинга">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Предмет</TableHead>
                                {columns.map(([code, name]) => (
                                    <TableHead key={code}>{name}</TableHead>
                                ))}
                                <TableHead className="text-right">Стоимость, {snapshot.terms.currency}</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {snapshot.items.map((item) => (
                                <TableRow key={item.index}>
                                    <TableCell className="align-top">
                                        {item.assetTypeName} {snapshot.items.length > 1 ? item.index + 1 : ""}
                                    </TableCell>
                                    {columns.map(([code]) => (
                                        <TableCell key={code} className="align-top">
                                            <CharacteristicCell item={item} code={code} change={change} />
                                        </TableCell>
                                    ))}
                                    <TableCell className="tabular text-right align-top">{formatMoney(item.cost)}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </Section>

                {snapshot.files.length > 0 && (
                    <Section n={6} title="Документы заявления" note="как были при подписании" className="col-span-2">
                        <ul className="grid grid-cols-3 gap-2.5 text-[13px]">
                            {snapshot.files.map((f) => {
                                const kind = f.name.split(".").pop()?.toUpperCase() ?? "";
                                return (
                                    <li key={f.fileId}>
                                        <button
                                            type="button"
                                            className="flex w-full items-center gap-2.5 rounded-lg border px-3 py-2.5 text-left hover:bg-zinc-50"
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
                                                    "flex size-8 shrink-0 items-center justify-center rounded-md text-[10px] font-semibold",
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
                    </Section>
                )}
            </div>
        </div>
    );
}

function Section({ n, title, note, className, children }: { n?: number; title: string; note?: string; className?: string; children: React.ReactNode }) {
    return (
        <section aria-label={title} className={cn("flex min-w-0 flex-col gap-3 rounded-xl border p-5", className)}>
            <div className="flex items-center gap-2.5">
                {n !== undefined && (
                    <span aria-hidden className="flex size-7 items-center justify-center rounded-[7px] bg-zinc-100 text-[13px] font-semibold text-zinc-700">
                        {n}
                    </span>
                )}
                <h2 className="text-[15px] font-semibold">{title}</h2>
                {note && <span className="text-[13px] text-muted-foreground">{note}</span>}
            </div>
            {children}
        </section>
    );
}

function Facts({ children }: { children: React.ReactNode }) {
    return <dl className="grid grid-cols-[170px_minmax(0,1fr)] gap-x-4 gap-y-2.5 text-[13px]">{children}</dl>;
}

function Fact({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <>
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="flex flex-col gap-1">{children}</dd>
        </>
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

function CharacteristicCell({ item, code, change }: { item: ItemSnapshot; code: string; change: (path: string) => ContractChange | undefined }) {
    const value = item.characteristics.find((c) => c.code === code);
    if (!value || value.value === null || value.value === undefined) return <span className="text-muted-foreground">{EMPTY}</span>;
    const codes = value.dictionaryCode ? (Array.isArray(value.value) ? value.value.map(String) : [String(value.value)]) : [];
    const changed = codes.map((c) => change(`dictionary:${value.dictionaryCode}:${c}`)).filter((c): c is ContractChange => !!c);
    return (
        <span className="flex flex-col gap-1">
            <span>{value.display ?? show(value.value, value.type)}{value.unit ? ` ${value.unit}` : ""}</span>
            {changed.map((c) => (
                <Now key={c.path} change={c} prefix="В справочнике сейчас" quote />
            ))}
        </span>
    );
}

function show(value: unknown, type: string): string {
    if (typeof value === "boolean") return value ? "Да" : "Нет";
    if (typeof value === "number") return formatNumber(value);
    if (type === "Date" && typeof value === "string") return formatDate(value);
    if (Array.isArray(value)) return value.join(", ");
    return String(value);
}

/** E4: what the source says today, under the value the revision keeps. */
function Now({ change, prefix, quote }: { change?: ContractChange; prefix: string; quote?: boolean }) {
    if (!change) return null;
    return (
        <span className="w-fit rounded-md bg-amber-50 px-2 py-0.5 text-xs text-amber-900" data-testid="snapshot-change">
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
                                <code className="rounded bg-zinc-100 px-1.5 py-0.5 font-mono text-[12px]">{formula.expression}</code>
                                <span className="text-muted-foreground">=</span>
                            </>
                        )}
                        <b className="font-semibold">{formula.value === null ? EMPTY : formatNumber(formula.value)}</b>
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
                <div className="flex items-center gap-3 rounded-lg border border-yellow-200 bg-yellow-50 px-4 py-3 text-[13px] text-yellow-900" data-testid="draft-note">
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
        <section id="as-of" aria-label="Договор на дату" className="flex flex-col gap-4 rounded-xl border p-5">
            <h2 className="text-[15px] font-semibold">Договор на дату</h2>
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
        </section>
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
            <Dialog open={choosing} onOpenChange={setChoosing}>
                <DialogContent className="max-w-lg">
                    <DialogHeader>
                        <DialogTitle>Новое допсоглашение</DialogTitle>
                        <DialogDescription>Вид определяет, какие поля можно менять. Черновик сохраняется версиями, подписывается отдельно.</DialogDescription>
                    </DialogHeader>
                    <ErrorBanner error={open.error} />
                    <div role="radiogroup" aria-label="Вид допсоглашения" className="flex flex-col gap-1.5">
                        {agreementKinds.map((k) => (
                            <label
                                key={k.kind}
                                className={cn("flex cursor-pointer gap-3 rounded-lg border px-3.5 py-2.5", kind === k.kind ? "border-foreground bg-zinc-50" : "hover:bg-zinc-50")}
                            >
                                <input type="radio" name="agreement-kind" value={k.kind} checked={kind === k.kind} onChange={() => setKind(k.kind)} className="mt-1 accent-zinc-900" />
                                <span className="flex flex-col gap-0.5">
                                    <span className="text-sm font-medium">{k.label}</span>
                                    <span className="text-[13px] text-muted-foreground">{k.description}</span>
                                </span>
                            </label>
                        ))}
                    </div>
                    <DialogFooter>
                        <Button variant="outline" onClick={() => setChoosing(false)}>
                            Отмена
                        </Button>
                        <Button disabled={open.isPending} onClick={() => void start()}>
                            Создать черновик
                        </Button>
                    </DialogFooter>
                </DialogContent>
            </Dialog>
        </>
    );
}

function HistoryTab({ contract }: { contract: Contract }) {
    const { isStaff, isPartner } = useSession();
    const staff = isStaff && !isPartner;
    const audit = useContractAudit(contract.id, staff);
    return (
        <div className="flex flex-col gap-6">
            <section className="flex flex-col gap-2">
                <h2 className="text-sm font-medium">Статусы</h2>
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
            </section>
            {staff && (
                <section className="flex flex-col gap-2">
                    <div className="flex items-baseline justify-between">
                        <h2 className="text-sm font-medium">Журнал изменений</h2>
                        <Link to="/admin/audit" search={{ entity: "contracts.Contract", id: contract.id }} className="text-[13px] text-muted-foreground hover:text-foreground hover:underline">
                            Открыть в журнале
                        </Link>
                    </div>
                    <ErrorBanner error={audit.error} />
                    {audit.isLoading ? <Skeleton className="h-24" /> : audit.data && <AuditTable entries={audit.data} showObject={false} />}
                </section>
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
            <Dialog open={open !== null} onOpenChange={(o) => !o && setOpen(null)}>
                <DialogContent>
                    <DialogHeader>
                        <DialogTitle>{current?.title}</DialogTitle>
                        <DialogDescription>{current?.description}</DialogDescription>
                    </DialogHeader>
                    {mutation.error ? (
                        conflict ? (
                            <div role="alert" className="flex items-start gap-2 rounded-lg border border-amber-200 bg-amber-50 px-3.5 py-2.5 text-[13px] text-amber-900">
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
                    <DialogFooter>
                        <Button variant="outline" onClick={() => setOpen(null)}>
                            Отмена
                        </Button>
                        <Button
                            variant={open === "terminate" ? "destructive" : "default"}
                            disabled={mutation.isPending || !date || (open === "terminate" && !comment.trim())}
                            onClick={() => void confirm()}
                        >
                            {current?.label}
                        </Button>
                    </DialogFooter>
                </DialogContent>
            </Dialog>
        </div>
    );
}
