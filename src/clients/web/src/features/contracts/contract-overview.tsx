import { Table, TableBody, TableCell, TableRow } from "@/components/ui/table";
import * as React from "react";
import { Link } from "@tanstack/react-router";
import { Download, Package } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError, download } from "@/api/client";
import { useContractDocumentList } from "@/api/generated/contracts/contracts";
import type { ContractDto as Contract } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { EMPTY, formatDate, formatMoment, formatMoney } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useAccount, type AccountView } from "@/features/billing/api";
import { useContractPayment } from "@/features/payments/api";
import { HowToPay } from "@/features/payments/how-to-pay";

/** A day as a number, for positions on the contract's path and «in N days». */
const day = (iso: string) => Date.UTC(Number(iso.slice(0, 4)), Number(iso.slice(5, 7)) - 1, Number(iso.slice(8, 10))) / 86_400_000;

function pluralDays(n: number): string {
    const mod10 = n % 10;
    const mod100 = n % 100;
    return `${n} ${mod10 === 1 && mod100 !== 11 ? "день" : mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14) ? "дня" : "дней"}`;
}

interface Row {
    key: string;
    date: string;
    what: string;
    note: string;
    amount: number;
    status: string;
    tone: string;
}

const tones = {
    paid: "bg-green-50 text-green-800 border border-green-200",
    due: "bg-blue-50 text-blue-800 border border-blue-200",
    overdue: "bg-red-50 text-red-800 border border-red-200",
    planned: "bg-zinc-100 text-zinc-600",
};

/**
 * The contract at a glance (вне ТЗ, design «Договор · 1. Обзор»): the numbers that matter today, the way from signing
 * to buyout, the nearest payments, the documents and what happened last. Staff see the account; a partner sees the
 * schedule only.
 */
export function OverviewTab({ contract, withAccount, today }: { contract: Contract; withAccount: boolean; today: string }) {
    const account = useAccount(contract.id, null, null, withAccount);
    if (withAccount && account.isLoading) return <Skeleton className="h-96" />;
    const view = withAccount ? (account.data ?? null) : null;
    return <Overview contract={contract} account={view} today={today} />;
}

function Overview({ contract, account, today }: { contract: Contract; account: AccountView | null; today: string }) {
    const { currency } = contract;
    const lines = contract.schedule.lines;
    const charges = (account?.charges ?? []).filter((c) => c.kind !== "Penalty").sort((a, b) => (a.dueDate < b.dueDate ? -1 : a.dueDate > b.dueDate ? 1 : a.id - b.id));

    const rows: Row[] = account
        ? charges.map((c) => ({
              key: `c${c.id}`,
              date: c.dueDate,
              what: c.kind === "Advance" ? "Аванс" : c.kind === "Buyout" ? "Выкуп" : c.kind === "Commission" ? "Комиссия" : `Платёж ${c.number}`,
              note: c.outstanding > 0 && c.paid > 0 ? `${formatMoney(c.paid)} уже оплачено` : "",
              amount: c.amount,
              ...(c.state === "Paid"
                  ? { status: "Оплачен", tone: tones.paid }
                  : c.state === "Overdue"
                    ? { status: "Просрочен", tone: tones.overdue }
                    : c.state === "Due"
                      ? { status: "Ожидается", tone: tones.due }
                      : { status: "По графику", tone: tones.planned }),
          }))
        : lines.map((l) => ({
              key: `l${l.number}`,
              date: l.date,
              what: l.kind === "Advance" ? "Аванс" : l.kind === "Buyout" ? "Выкуп" : `Платёж ${l.number}`,
              note: l.date !== l.plannedDate ? "перенесён с выходного" : "",
              amount: l.total,
              ...(l.date < today ? { status: "Срок прошёл", tone: tones.planned } : { status: "По графику", tone: tones.planned }),
          }));
    const nextIndex = rows.findIndex((r) => r.date >= today && r.status !== "Оплачен");
    const upcoming = nextIndex < 0 ? rows.slice(-4) : rows.slice(Math.max(0, nextIndex - 1), Math.max(0, nextIndex - 1) + 4);
    const next = nextIndex < 0 ? null : rows[nextIndex];
    const nextCharge = account && next ? charges.find((c) => `c${c.id}` === next.key) : undefined;

    const remaining = account ? charges.reduce((sum, c) => sum + c.outstanding, 0) : lines.filter((l) => l.date >= today).reduce((sum, l) => sum + l.total, 0);
    const remainingCount = account ? charges.filter((c) => c.outstanding > 0).length : lines.filter((l) => l.date >= today).length;
    const planned = lines.reduce((sum, l) => sum + l.total, 0);
    const paid = account ? Math.max(0, account.balance.paid - account.balance.advance) : lines.filter((l) => l.date < today).reduce((sum, l) => sum + l.total, 0);
    const paidCount = account ? charges.filter((c) => c.outstanding === 0).length : lines.filter((l) => l.date < today).length;
    const lastDate = lines.length ? lines[lines.length - 1].date : contract.signedOn;

    const kpis: { label: string; value: string; hint: string; testId: string; hintTone?: string }[] = [
        {
            label: "Следующий платёж",
            value: next ? formatMoney(nextCharge ? nextCharge.outstanding : next.amount) : EMPTY,
            hint: next
                ? `${formatDate(next.date)}${day(next.date) > day(today) ? ` · через ${pluralDays(day(next.date) - day(today))}` : " · сегодня"}`
                : "платежей по графику больше нет",
            testId: "overview-next",
        },
        { label: "Осталось по графику", value: formatMoney(remaining), hint: `${remainingCount} ${remainingCount === 1 ? "платёж" : "платежей"} до ${formatDate(lastDate)}`, testId: "overview-remaining" },
    ];
    if (account) {
        const { balance } = account;
        kpis.push(
            {
                label: "Просрочено",
                value: formatMoney(balance.overdue),
                hint: balance.overdue > 0 ? `с ${formatDate(balance.overdueSince)}` : "нет просрочки",
                testId: "overview-overdue",
                hintTone: balance.overdue > 0 ? "text-red-700" : "text-green-700",
            },
            {
                label: "Аванс на лицевом счёте",
                value: formatMoney(balance.advance),
                hint: balance.advance > 0 && next ? `зачтётся ${formatDate(next.date)}` : "переплаты нет",
                testId: "overview-advance",
            },
        );
    }

    return (
        <div className="flex flex-col gap-5">
            <div className={cn("grid  border", kpis.length === 4 ? "grid-cols-4" : "grid-cols-2")}>
                {kpis.map((k, i) => (
                    <div key={k.label} className={cn("flex flex-col gap-1 px-[18px] py-3.5", i > 0 && "border-l")} data-testid={k.testId}>
                        <span className="text-xs text-muted-foreground">{k.label}</span>
                        <span className="tabular text-[22px] font-semibold tracking-tight">{k.value}</span>
                        <span className={cn("tabular text-xs text-muted-foreground", k.hintTone)}>{k.hint}</span>
                    </div>
                ))}
            </div>

            <ContractPath contract={contract} today={today} end={lastDate} share={planned > 0 ? paid / planned : 0}>
                оплачено {paidCount} из {rows.length} платежей · {formatMoney(paid)} из {formatMoney(planned)} {currency}
            </ContractPath>

            <div className="flex items-start gap-5">
                <div className="flex min-w-0 grow flex-col gap-5">
                    <section aria-label="Ближайшие платежи" className="flex flex-col gap-2.5">
                        <div className="flex items-baseline justify-between">
                            <h2 className="text-[15px] font-semibold">Ближайшие платежи</h2>
                            <Link to="." search={{ tab: "schedule" } as never} className="text-[13px] text-muted-foreground hover:underline">
                                Весь график
                            </Link>
                        </div>
                        <div className="overflow-hidden border">
                            <Table className="w-full border-collapse text-[13px]">
                                <TableBody>
                                    {upcoming.map((r) => (
                                        <TableRow key={r.key} className="h-[46px] border-b border-zinc-100 last:border-0" data-testid="overview-payment">
                                            <TableCell className="tabular w-[110px] px-4 font-medium">{formatDate(r.date)}</TableCell>
                                            <TableCell className="px-2">{r.what}</TableCell>
                                            <TableCell className="px-2 text-xs text-muted-foreground">{r.note}</TableCell>
                                            <TableCell className="tabular px-2 text-right">{formatMoney(r.amount)}</TableCell>
                                            <TableCell className="w-[130px] pr-4 pl-2">
                                                <span className={cn("inline-flex h-[22px] items-center px-2 text-xs font-medium whitespace-nowrap", r.tone)}>{r.status}</span>
                                            </TableCell>
                                        </TableRow>
                                    ))}
                                </TableBody>
                            </Table>
                        </div>
                    </section>

                    <section aria-label="Предмет лизинга" className="flex flex-col gap-2.5">
                        <div className="flex items-baseline justify-between">
                            <h2 className="text-[15px] font-semibold">Предмет лизинга</h2>
                            <Link to="." search={{ tab: "terms" } as never} className="text-[13px] text-muted-foreground hover:underline">
                                Все условия
                            </Link>
                        </div>
                        <div className="grid grid-cols-2 gap-3">
                            {contract.snapshot.items.map((item) => (
                                <div key={item.index} className="flex items-center gap-3 border px-4 py-3.5">
                                    <span className="flex size-10 shrink-0 items-center justify-center bg-zinc-100 text-zinc-600">
                                        <Package className="size-5" strokeWidth={1.8} aria-hidden />
                                    </span>
                                    <div className="flex min-w-0 grow flex-col gap-0.5">
                                        <span className="font-medium">
                                            {item.assetTypeName} {contract.snapshot.items.length > 1 ? item.index + 1 : ""}
                                        </span>
                                        <span className="truncate text-xs text-muted-foreground">
                                            {item.characteristics
                                                .filter((c) => c.display ?? c.value)
                                                .slice(0, 3)
                                                .map((c) => `${c.name}: ${c.display ?? String(c.value)}${c.unit ? ` ${c.unit}` : ""}`)
                                                .join(" · ") || EMPTY}
                                        </span>
                                    </div>
                                    <span className="tabular font-medium">{formatMoney(item.cost)}</span>
                                </div>
                            ))}
                        </div>
                    </section>
                </div>

                <aside className="flex w-[340px] shrink-0 flex-col gap-3.5">
                    <ContractHowToPay contractId={contract.id} />
                    <Documents contract={contract} />
                    <Events contract={contract} account={account} />
                </aside>
            </div>
        </div>
    );
}

/** From signing to the last payment: the paid share, the supplementary agreements and today on one line. */
function ContractPath({ contract, today, end, share, children }: { contract: Contract; today: string; end: string; share: number; children: React.ReactNode }) {
    const start = day(contract.signedOn);
    const length = Math.max(1, day(end) - start);
    const at = (iso: string) => Math.min(100, Math.max(0, ((day(iso) - start) / length) * 100));
    const marks = [
        { key: "start", pos: 0, label: "Подписан", date: contract.signedOn, kind: "edge" },
        ...contract.revisions
            .filter((r) => r.number > 1)
            .map((r) => ({ key: `r${r.id}`, pos: at(r.effectiveFrom), label: `Редакция ${r.number}`, date: r.effectiveFrom, kind: "revision" })),
        ...(today > contract.signedOn && today < end ? [{ key: "today", pos: at(today), label: "Сегодня", date: today, kind: "today" }] : []),
        { key: "end", pos: 100, label: "Последний платёж", date: end, kind: "edge" },
    ];
    // Marks closer than this to one already labelled keep only their tick, the rest goes into a tooltip.
    const rank = (kind: string) => (kind === "edge" ? 0 : kind === "today" ? 1 : 2);
    const labelled: number[] = [];
    const quiet = new Set<string>();
    for (const m of [...marks].sort((a, b) => rank(a.kind) - rank(b.kind))) {
        if (labelled.some((p) => Math.abs(p - m.pos) < 12)) quiet.add(m.key);
        else labelled.push(m.pos);
    }
    return (
        <section aria-label="Путь договора" className="flex flex-col gap-3.5 border px-5 py-[18px]">
            <div className="flex items-baseline gap-3">
                <h2 className="text-[15px] font-semibold">Путь договора</h2>
                <span className="text-[13px] text-muted-foreground" data-testid="contract-path">
                    {children}
                </span>
            </div>
            <div className="relative h-16">
                <div className="absolute inset-x-0 top-[26px] h-2.5 bg-zinc-100" />
                <div className="absolute left-0 top-[26px] h-2.5 bg-blue-500" style={{ width: `${Math.min(100, share * 100)}%` }} />
                {marks.map((m) => (
                    <div
                        key={m.key}
                        className={cn(
                            "absolute top-0 flex flex-col gap-[3px]",
                            m.pos === 0 ? "items-start" : m.pos === 100 ? "-translate-x-full items-end" : "-translate-x-1/2 items-center",
                        )}
                        style={{ left: `${m.pos}%` }}
                        title={`${m.label} · ${formatDate(m.date)}`}
                    >
                        <span
                            className={cn(
                                "text-xs whitespace-nowrap",
                                quiet.has(m.key) && "invisible",
                                m.kind === "today" ? "font-semibold text-blue-800" : m.kind === "revision" ? "font-medium text-amber-700" : "font-medium text-zinc-700",
                            )}
                        >
                            {m.label}
                        </span>
                        <span className={cn("h-[18px] ", m.kind === "today" ? "w-[3px] bg-blue-800" : m.kind === "revision" ? "w-0.5 bg-amber-500" : "w-0.5 bg-zinc-400")} />
                        <span className={cn("tabular text-[11px] whitespace-nowrap text-muted-foreground", quiet.has(m.key) && "invisible")}>{formatDate(m.date)}</span>
                    </div>
                ))}
            </div>
        </section>
    );
}



function FileBadge({ kind }: { kind: string }) {
    const tone = kind === "PDF" ? "bg-red-100 text-red-800" : kind === "XLSX" ? "bg-green-100 text-green-800" : kind === "DOCX" ? "bg-blue-100 text-blue-800" : "bg-zinc-100 text-zinc-700";
    return <span className={cn("flex size-8 shrink-0 items-center justify-center text-[10px] font-semibold", tone)}>{kind}</span>;
}

/** PRD-8: the methods of the contract's unit with what its product changes. */
function ContractHowToPay({ contractId }: { contractId: number }) {
    const payment = useContractPayment(contractId);
    return payment.data ? <HowToPay payment={payment.data} /> : null;
}

/** The documents printed for the contract and those the application brought, each one click from download. */
function Documents({ contract }: { contract: Contract }) {
    const toast = useToast();
    const failed = (error: unknown) => toast.error(error instanceof ApiError ? error.summary : "Не удалось скачать файл.");
    const documents = useContractDocumentList(contract.id);
    const printed = [...(documents.data?.printed ?? [])].sort((a, b) => (a.printedAt < b.printedAt ? 1 : -1)).slice(0, 3);
    const files = contract.snapshot.files;
    return (
        <section aria-label="Документы" className="flex flex-col gap-2.5 border p-4 text-[13px]">
            <div className="flex items-baseline justify-between">
                <h2 className="text-sm font-semibold">Документы</h2>
                <Link to="." search={{ tab: "documents" } as never} className="text-muted-foreground hover:underline">
                    Все
                </Link>
            </div>
            {printed.length === 0 && files.length === 0 && <span className="text-muted-foreground">Документов пока нет.</span>}
            {printed.map((d) => (
                <div key={`p${d.id}`} className="flex items-center gap-2.5">
                    <FileBadge kind="DOCX" />
                    <div className="flex min-w-0 grow flex-col">
                        <span className="truncate font-medium">{d.name}</span>
                        <span className="text-xs text-muted-foreground">сформирован {formatMoment(d.printedAt)}</span>
                    </div>
                    <Button variant="ghost" size="icon" className="size-8 text-zinc-600" aria-label={`Скачать ${d.name}`} onClick={() => void download(`/api/contracts/${contract.id}/documents/${d.id}/file`, d.fileName).catch(failed)}>
                        <Download />
                    </Button>
                </div>
            ))}
            {files.map((f) => (
                <div key={`f${f.fileId}`} className="flex items-center gap-2.5">
                    <FileBadge kind={f.name.split(".").pop()?.toUpperCase() ?? ""} />
                    <div className="flex min-w-0 grow flex-col">
                        <span className="truncate font-medium">{f.name}</span>
                        <span className="text-xs text-muted-foreground">из заявления</span>
                    </div>
                    <Button
                        variant="ghost"
                        size="icon"
                        className="size-8 text-zinc-600"
                        aria-label={`Скачать ${f.name}`}
                        onClick={() => void download(`/api/applications/${contract.applicationId}/files/${f.fileId}`, f.name).catch(failed)}
                    >
                        <Download />
                    </Button>
                </div>
            ))}
        </section>
    );
}

/** The last things that happened to the contract: status changes, agreements, payments. */
function Events({ contract, account }: { contract: Contract; account: AccountView | null }) {
    const events = [
        ...contract.history.map((h) => ({
            at: h.at,
            what: h.status === "Signed" ? "Договор подписан" : `Статус: ${h.status === "Active" ? "действует" : h.status === "Completed" ? "завершён" : h.status === "Terminated" ? "расторгнут" : "выкуплен"}`,
            who: h.byName,
            dot: "bg-zinc-400",
        })),
        ...contract.revisions
            .filter((r) => r.number > 1)
            .map((r) => ({ at: r.signedAt, what: `Подписана редакция ${r.number}: ${r.kindName.toLowerCase()}`, who: r.signedByName, dot: "bg-amber-500" })),
        ...(account?.payments ?? []).map((p) => ({
            at: `${p.valueDate}T12:00:00`,
            what: p.reversedAt ? `Платёж ${formatMoney(p.amount)} ${p.currency} сторнирован` : `Поступил платёж ${formatMoney(p.amount)} ${p.currency}`,
            who: p.payerName,
            dot: p.reversedAt ? "bg-red-500" : "bg-green-600",
        })),
    ]
        .sort((a, b) => (a.at < b.at ? 1 : -1))
        .slice(0, 5);
    return (
        <section aria-label="Последние события" className="flex flex-col gap-2.5 border p-4 text-[13px]">
            <div className="flex items-baseline justify-between">
                <h2 className="text-sm font-semibold">Последние события</h2>
                <Link to="." search={{ tab: "history" } as never} className="text-muted-foreground hover:underline">
                    История
                </Link>
            </div>
            {events.map((e, i) => (
                <div key={i} className="flex gap-2.5">
                    <span aria-hidden className={cn("mt-1.5 size-[7px] shrink-0 ", e.dot)} />
                    <div className="flex flex-col gap-0.5">
                        <span>{e.what}</span>
                        <span className="text-xs text-muted-foreground">
                            {e.at.endsWith("T12:00:00") ? formatDate(e.at) : formatMoment(e.at)}
                            {e.who ? ` · ${e.who}` : ""}
                        </span>
                    </div>
                </div>
            ))}
        </section>
    );
}
