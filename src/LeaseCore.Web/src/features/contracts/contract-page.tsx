import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { AlertCircle, Lock } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { Contract, ContractChange, ContractStatus, EvaluatedFormula, ItemSnapshot, PartyCard } from "@/api/types";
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
import { Roles, useSession } from "@/lib/session";
import { ScheduleLines } from "@/features/applications/schedule-preview";
import { allocationLabels, scheduleTypeLabels } from "@/features/products/api";
import { ComplianceBadge } from "@/features/parties/compliance";
import { ContractDocuments } from "@/features/documents/contract-documents";
import { ContractPayments } from "@/features/billing/contract-payments";
import { ContractStatusBadge } from "./contracts-page";
import { contractStatusLabels, useContract, useContractAction, useContractChanges, type ContractAction } from "./api";

export type ContractTab = "terms" | "schedule" | "payments" | "revisions" | "documents" | "history";

const tabs: { key: ContractTab; label: string }[] = [
    { key: "terms", label: "Условия" },
    { key: "schedule", label: "График" },
    { key: "payments", label: "Платежи" },
    { key: "revisions", label: "Редакции" },
    { key: "documents", label: "Документы" },
    { key: "history", label: "История" },
];

/** CTR-1, CTR-7: the contract card (design «Шапка договора»); payments come with their day. */
export function ContractPage({ contractId }: { contractId: number }) {
    const contract = useContract(contractId);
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
    const visibleTabs = tabs.filter((t) => t.key !== "payments" || (isStaff && !isPartner));
    const tab = visibleTabs.some((t) => t.key === search.tab) ? search.tab! : "terms";
    const { snapshot } = contract;

    return (
        <div className="flex min-h-full flex-col">
            <Breadcrumbs items={[{ label: "Договоры", to: "/contracts" }, { label: contract.number }]} />
            <div className="flex items-start justify-between gap-4 px-8 pt-5">
                <div className="flex flex-col gap-1.5">
                    <div className="flex items-center gap-2.5">
                        <h1 className="text-[22px] font-semibold tracking-tight">
                            Договор <span className="font-mono text-xl" data-testid="contract-number">{contract.number}</span>
                        </h1>
                        <ContractStatusBadge status={contract.status} />
                        <ComplianceBadge status={contract.compliance} />
                    </div>
                    <div className="text-[13px] text-muted-foreground">
                        {contract.clientName} · {contract.productName}, версия {contract.productVersionNumber} · {contract.currency} · подписан {formatDate(contract.signedOn)} · из заявления{" "}
                        <Link to="/applications/$applicationId" params={{ applicationId: String(contract.applicationId) }} className="font-mono underline">
                            {contract.applicationNumber}
                        </Link>
                    </div>
                </div>
                <Actions contract={contract} />
            </div>
            <nav className="mt-4 flex gap-1 border-b px-8" aria-label="Разделы договора">
                {visibleTabs.map((t) => (
                    <button
                        key={t.key}
                        type="button"
                        aria-current={t.key === tab ? "page" : undefined}
                        onClick={() => void navigate({ to: ".", search: { tab: t.key === "terms" ? undefined : t.key } as never, replace: true })}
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
        <div className="flex max-w-[1100px] flex-col gap-4">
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

            <Section title="Стороны">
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

            <Section title="Предметы лизинга">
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

            <Section title="Условия продукта">
                <Facts>
                    <Fact label="Продукт">
                        {snapshot.product.name}, версия {snapshot.product.versionNumber}
                        <Now change={change("product")} prefix="Сейчас действует" />
                    </Fact>
                    <Fact label="Валюта и срок">
                        {snapshot.terms.currency} · {snapshot.terms.termMonths} мес. · {scheduleTypeLabels[snapshot.terms.scheduleType].toLowerCase()} · день платежа {snapshot.terms.paymentDay}
                    </Fact>
                    <Fact label="Аванс">
                        {formatNumber(snapshot.terms.advancePercent)} % · финансирование {formatMoney(snapshot.financed)} {snapshot.terms.currency}
                    </Fact>
                    <Fact label="Ставка, % годовых">
                        <Formulas items={snapshot.items} pick={(i) => i.rate} />
                    </Fact>
                    <Fact label="Мин. аванс, % · формула и результат на дату подписания">
                        <Formulas items={snapshot.items} pick={(i) => i.minAdvance} />
                    </Fact>
                    <Fact label="Комиссия">
                        <Formulas items={snapshot.items} pick={(i) => i.commission} />
                    </Fact>
                    <Fact label="НДС и выкуп">
                        НДС {formatNumber(snapshot.terms.vatPercent)} % · выкупная стоимость {formatNumber(snapshot.terms.buyoutPercent)} %
                    </Fact>
                    <Fact label="Разнесение платежей">
                        {allocationLabels[snapshot.terms.allocationStrategy]} · курс НБ РБ {snapshot.terms.exchangeRateMarkupPercent >= 0 ? "+" : ""}
                        {formatNumber(snapshot.terms.exchangeRateMarkupPercent)} % · пеня {formatNumber(snapshot.terms.penaltyRatePerDay)} % в день
                    </Fact>
                </Facts>
            </Section>

            {snapshot.files.length > 0 && (
                <Section title="Документы заявления">
                    <ul className="flex flex-col gap-1 text-[13px]">
                        {snapshot.files.map((f) => (
                            <li key={f.fileId}>{f.name}</li>
                        ))}
                    </ul>
                </Section>
            )}
        </div>
    );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <section aria-label={title} className="flex flex-col gap-3 rounded-xl border p-5">
            <h2 className="text-[15px] font-semibold">{title}</h2>
            {children}
        </section>
    );
}

function Facts({ children }: { children: React.ReactNode }) {
    return <dl className="grid grid-cols-[260px_1fr] gap-x-6 gap-y-3 text-sm">{children}</dl>;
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

function RevisionsTab({ contract }: { contract: Contract }) {
    return (
        <Table aria-label="Редакции" className="max-w-[900px]">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-24">Редакция</TableHead>
                    <TableHead>Вид</TableHead>
                    <TableHead className="w-32">Подписана</TableHead>
                    <TableHead className="w-32">Действует с</TableHead>
                    <TableHead className="w-44">Записана</TableHead>
                    <TableHead>Кем</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {contract.revisions.map((r) => (
                    <TableRow key={r.id}>
                        <TableCell>
                            {r.number}
                            {r.id === contract.revision.id && <span className="ml-2 text-xs text-muted-foreground">действующая</span>}
                        </TableCell>
                        <TableCell>{r.kind === "Initial" ? "Договор" : r.kind}</TableCell>
                        <TableCell className="tabular">{formatDate(r.signedOn)}</TableCell>
                        <TableCell className="tabular">{formatDate(r.effectiveFrom)}</TableCell>
                        <TableCell className="tabular">{formatMoment(r.signedAt)}</TableCell>
                        <TableCell>{r.signedByName ?? EMPTY}</TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}

function HistoryTab({ contract }: { contract: Contract }) {
    return (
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
    );
}

// CTR-7: each step asks for its business date; termination also for the reason.

const actions: Record<ContractAction, { label: string; title: string; date: string; description: string; from: ContractStatus[] }> = {
    activate: {
        label: "Передать предмет",
        title: "Передать предмет лизинга?",
        date: "Дата передачи",
        description: "Договор перейдёт в статус «Действует» с даты акта приёма-передачи.",
        from: ["Signed"],
    },
    buyout: { label: "Выкуп", title: "Оформить выкуп?", date: "Дата выкупа", description: "Клиент выкупил предмет, договор закрывается.", from: ["Active"] },
    complete: { label: "Завершить", title: "Завершить договор?", date: "Дата завершения", description: "Все платежи по графику внесены, договор закрывается.", from: ["Active"] },
    terminate: {
        label: "Расторгнуть",
        title: "Расторгнуть договор?",
        date: "Дата расторжения",
        description: "Договор закрывается досрочно. Причина попадёт в историю договора.",
        from: ["Signed", "Active"],
    },
};

function Actions({ contract }: { contract: Contract }) {
    const { has } = useSession();
    const mutation = useContractAction(contract.id);
    const [open, setOpen] = React.useState<ContractAction | null>(null);
    const [date, setDate] = React.useState<string | null>(today());
    const [comment, setComment] = React.useState("");
    if (!has(Roles.DealManager)) return null;

    const available = (Object.keys(actions) as ContractAction[]).filter((a) => actions[a].from.includes(contract.status));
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
        <div className="flex shrink-0 items-center gap-2">
            {available.map((a) => (
                <Button key={a} variant={a === "terminate" ? "ghost" : a === available[0] ? "default" : "outline"} onClick={() => start(a)}>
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
