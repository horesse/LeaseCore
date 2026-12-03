import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { PageBody } from "@/components/common/page-header";
import { Badge, Card } from "@/components/common/detail-ui";
import { stageLabels } from "@/features/deals/api";
import { Permissions, useSession } from "@/lib/session";
import { formatMoney, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useHomeSummary } from "@/api/generated/billing/billing";
import { useDealBoard } from "@/api/generated/deals/deals";
import { useExchangeRateList } from "@/api/generated/exchange-rates/exchange-rates";
import { useNotificationList } from "@/api/generated/notifications/notifications";
import type { CurrencyAmount, DealCard, DealStage, HomeOverdue } from "@/api/generated/model";

const open: DealStage[] = ["Draft", "Review", "Approved", "Contracted"];

/** «08.10». */
function dayMonth(iso: string): string {
    return new Date(iso.length === 10 ? `${iso}T00:00:00` : iso).toLocaleDateString("ru-RU", { day: "2-digit", month: "2-digit" });
}

/** «46 210,40 BYN · 3 200,00 EUR». */
function amounts(list: CurrencyAmount[]): string {
    return list.map((a) => `${formatMoney(a.amount)} ${a.currency}`).join(" · ");
}

/** «Доброе утро, Ирина Андреевна»: the given name and the patronymic of «Петрова Ирина Андреевна». */
function greeting(fullName: string | undefined): string {
    const hour = new Date().getHours();
    const hello = hour < 5 ? "Доброй ночи" : hour < 12 ? "Доброе утро" : hour < 18 ? "Добрый день" : "Добрый вечер";
    const parts = (fullName ?? "").trim().split(/\s+/).filter(Boolean);
    return parts.length === 0 ? hello : `${hello}, ${parts.length >= 3 ? parts.slice(1).join(" ") : parts.join(" ")}`;
}

function Stat({ label, value, note, alert }: { label: string; value: React.ReactNode; note: React.ReactNode; alert?: boolean }) {
    return (
        <div className="flex flex-col gap-1.5 rounded-xl border bg-card px-4 py-3.5">
            <span className="text-xs text-muted-foreground">{label}</span>
            <span className={cn("text-2xl font-semibold tracking-tight tabular-nums", alert && "text-orange-700")}>{value}</span>
            <span className="truncate text-xs text-muted-foreground">{note}</span>
        </div>
    );
}

interface Task {
    key: string;
    title: string;
    sub: string;
    stage: string;
    due: string | null;
    tone: "now" | "late" | "calm";
    to: { to: string; params: Record<string, string> };
}

/** What a deal waits for from its manager, by its stage. */
function dealTask(d: DealCard, now: string): Task | null {
    const what: Partial<Record<DealStage, [string, string]>> = {
        Draft: ["Дозаполнить и отправить заявление", "Заявление"],
        Review: [d.compliance === "ManualReview" ? "Решить по проверке клиента" : "Дождаться решения по заявлению", "Проверка"],
        Approved: ["Подготовить договор", "Договор"],
        Contracted: ["Получить первый платёж", "Ждёт аванс"],
    };
    const [title, stage] = what[d.stage] ?? [];
    if (!title || !stage) return null;
    const due = d.stage === "Contracted" ? d.firstPaymentDue : (d.dueAt ?? d.remindAt);
    const day = due ? due.slice(0, 10) : null;
    const sub = [d.clientName, d.contractNumber ?? d.number, d.stalled ? "застряла" : null].filter(Boolean).join(" · ");
    return {
        key: `deal-${d.id}`,
        title,
        sub,
        stage,
        due: day,
        tone: d.stalled ? "late" : day && day <= now ? "now" : "calm",
        to: d.contractId ? { to: "/contracts/$contractId", params: { contractId: String(d.contractId) } } : { to: "/applications/$applicationId", params: { applicationId: String(d.id) } },
    };
}

function overdueTask(o: HomeOverdue): Task {
    return {
        key: `overdue-${o.contractId}`,
        title: "Связаться по просрочке",
        sub: `${o.clientName} · ${formatMoney(o.amount)} ${o.currency} · ${o.days} дн.`,
        stage: "Просрочка",
        due: null,
        tone: "late",
        to: { to: "/contracts/$contractId", params: { contractId: String(o.contractId) } },
    };
}

function Rate({ currency, on }: { currency: string; on: string }) {
    const list = useExchangeRateList({ currency, to: on });
    const r = list.data?.items[0];
    if (list.isLoading) return <Skeleton className="h-14" />;
    return (
        <div className="flex flex-col gap-0.5">
            <span className="text-xs text-muted-foreground">
                {currency}
                {r && r.scale !== 1 && ` · ${r.scale}`}
            </span>
            <span className="text-lg font-semibold tabular-nums">{r ? r.rate.toLocaleString("ru-RU", { minimumFractionDigits: 4 }) : "—"}</span>
            <span className={cn("text-xs tabular-nums", r?.change ? (r.change > 0 ? "text-green-700" : "text-red-700") : "text-muted-foreground")}>
                {!r?.change ? "без изменений" : `${r.change > 0 ? "▲" : "▼"} ${Math.abs(r.change).toLocaleString("ru-RU", { minimumFractionDigits: 4 })}`}
            </span>
        </div>
    );
}

/**
 * Design H1 «Главная»: the employee's day: what waits for them, their deals by stage, the payments of the week, the
 * rates of the National Bank and the latest notifications.
 */
export function HomePage() {
    const { employee, has } = useSession();
    const navigate = useNavigate();
    const canDeals = has(Permissions.ApplicationRead);
    const canPayments = has(Permissions.PaymentRead) || has(Permissions.ContractRead);
    const board = useDealBoard({}, { query: { enabled: canDeals } });
    const money = useHomeSummary({ query: { enabled: canPayments, refetchInterval: 60_000 } });
    const notifications = useNotificationList({ query: { refetchInterval: 30_000 } });
    const now = today();
    const deals = (board.data?.items ?? []).filter((d) => open.includes(d.stage) && !d.outcome);
    const tasks = [...deals.map((d) => dealTask(d, now)).filter((t): t is Task => t !== null), ...(money.data?.overdue ?? []).map(overdueTask)]
        .sort((a, b) => (a.tone === "late" ? -1 : 0) - (b.tone === "late" ? -1 : 0) || (a.due ?? "9999").localeCompare(b.due ?? "9999"))
        .slice(0, 6);
    const dueToday = tasks.filter((t) => t.due && t.due <= now).length;
    const pipeline = Object.entries(
        deals.reduce<Record<string, number>>((s, d) => (d.amount && d.currency ? { ...s, [d.currency]: (s[d.currency] ?? 0) + d.amount } : s), {}),
    ).map(([currency, amount]) => ({ currency, amount }));
    const counts = open.map((s) => ({ stage: s, count: board.data?.columns.find((c) => c.stage === s)?.count ?? 0 }));
    const top = Math.max(1, ...counts.map((c) => c.count));
    const m = money.data;
    const date = new Date().toLocaleDateString("ru-RU", { weekday: "long", day: "numeric", month: "long", year: "numeric" });

    return (
        <PageBody>
            <div className="flex flex-wrap items-end justify-between gap-4">
                <div className="flex flex-col gap-1">
                    <span className="text-[13px] text-muted-foreground first-letter:uppercase">{date}</span>
                    <h1 className="text-[26px] font-semibold tracking-tight">{greeting(employee?.fullName)}</h1>
                </div>
                <div className="flex gap-2">
                    {has(Permissions.PartyWrite) && (
                        <Button variant="outline" asChild>
                            <Link to="/clients/new">Новый клиент</Link>
                        </Button>
                    )}
                    {has(Permissions.ApplicationWrite) && (
                        <Button asChild>
                            <Link to="/applications/new">Новое заявление</Link>
                        </Button>
                    )}
                </div>
            </div>
            <div className="grid grid-cols-2 gap-3 lg:grid-cols-4" aria-label="Показатели">
                <Stat label="Ждут моего действия" value={tasks.length} note={dueToday > 0 ? `${dueToday} со сроком сегодня` : "срочных нет"} alert={tasks.length > 0} />
                <Stat label="Сделки в работе" value={deals.length} note={pipeline.length > 0 ? `на ${amounts(pipeline)}` : deals.length > 0 ? "без суммы" : "нет открытых"} />
                <Stat label="Платежи клиентов сегодня" value={m?.paymentsToday ?? "—"} note={m && m.paidToday.length > 0 ? amounts(m.paidToday) : "пока не было"} />
                <Stat
                    label="Просрочка у клиентов"
                    value={m?.overdueAccounts ?? "—"}
                    note={m && m.overdueAccounts > 0 ? `${amounts(m.overdueAmounts)} · до ${m.maxOverdueDays} дн.` : "нет"}
                    alert={(m?.overdueAccounts ?? 0) > 0}
                />
            </div>
            <div className="grid grid-cols-1 items-start gap-4 xl:grid-cols-[minmax(0,1.45fr)_minmax(0,1fr)]">
                <div className="flex flex-col gap-4">
                    <Card title="Нужно сделать" actions={<span className="text-xs text-muted-foreground">по сроку</span>}>
                        {board.isLoading ? (
                            <Skeleton className="m-4 h-40" />
                        ) : tasks.length === 0 ? (
                            <p className="px-4 py-6 text-[13px] text-muted-foreground">Всё сделано: сделки идут своим ходом, просрочек нет.</p>
                        ) : (
                            <ul aria-label="Нужно сделать" className="divide-y">
                                {tasks.map((t) => (
                                    <li key={t.key}>
                                        <button
                                            type="button"
                                            onClick={() => void navigate(t.to as never)}
                                            className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-zinc-50"
                                        >
                                            <span className={cn("size-2 shrink-0 rounded-full", t.tone === "late" ? "bg-red-700" : t.tone === "now" ? "bg-orange-600" : "bg-zinc-400")} aria-hidden />
                                            <span className="flex min-w-0 flex-1 flex-col">
                                                <span className="text-[13px] font-medium">{t.title}</span>
                                                <span className="truncate text-xs text-muted-foreground">{t.sub}</span>
                                            </span>
                                            <Badge>{t.stage}</Badge>
                                            <span className={cn("w-16 text-right text-[13px] tabular-nums", t.due && t.due <= now ? "text-orange-700" : "text-zinc-700")}>
                                                {t.due ? (t.due === now ? "сегодня" : dayMonth(t.due)) : ""}
                                            </span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </Card>
                    {canDeals && (
                        <Card
                            title="Сделки по этапам"
                            actions={
                                <Link to="/deals" className="text-[13px] underline">
                                    Все сделки
                                </Link>
                            }
                        >
                            <ul aria-label="Сделки по этапам" className="flex flex-col gap-3 px-4 py-4">
                                {counts.map((c) => (
                                    <li key={c.stage} className="grid grid-cols-[140px_minmax(0,1fr)_32px] items-center gap-3 text-[13px]">
                                        <span>{stageLabels[c.stage]}</span>
                                        <span className="h-1.5 overflow-hidden rounded-full bg-zinc-100">
                                            <span
                                                className={cn("block h-full rounded-full", c.stage === "Approved" ? "bg-orange-600" : "bg-zinc-900")}
                                                style={{ width: `${(c.count / top) * 100}%` }}
                                            />
                                        </span>
                                        <span className="text-right tabular-nums">{c.count}</span>
                                    </li>
                                ))}
                            </ul>
                        </Card>
                    )}
                </div>
                <div className="flex flex-col gap-4">
                    {canPayments && (
                        <Card title="Платежи на неделе" actions={<span className="text-xs text-muted-foreground">ждём от клиентов</span>}>
                            {money.isLoading ? (
                                <Skeleton className="m-4 h-32" />
                            ) : (m?.week ?? []).length === 0 ? (
                                <p className="px-4 py-6 text-[13px] text-muted-foreground">На неделе платежей по графику нет.</p>
                            ) : (
                                <ul aria-label="Платежи на неделе" className="divide-y">
                                    {m!.week.map((c, i) => (
                                        <li key={i}>
                                            <Link
                                                to="/contracts/$contractId"
                                                params={{ contractId: String(c.contractId) }}
                                                className="grid grid-cols-[48px_minmax(0,1fr)_auto] items-center gap-3 px-4 py-2.5 text-[13px] hover:bg-zinc-50"
                                            >
                                                <span className="text-muted-foreground tabular-nums">{dayMonth(c.dueDate)}</span>
                                                <span className="truncate">{c.clientName}</span>
                                                <span className="text-right tabular-nums">
                                                    {formatMoney(c.amount)} {c.currency}
                                                </span>
                                            </Link>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </Card>
                    )}
                    <Card
                        title="Курсы НБ РБ на сегодня"
                        actions={
                            <Link to="/reference/rates" className="text-[13px] underline">
                                Все
                            </Link>
                        }
                    >
                        <div className="grid grid-cols-3 gap-3 px-4 py-4">
                            {["USD", "EUR", "RUB"].map((c) => (
                                <Rate key={c} currency={c} on={now} />
                            ))}
                        </div>
                    </Card>
                    <Card title="Уведомления">
                        {(notifications.data?.items ?? []).length === 0 ? (
                            <p className="px-4 py-6 text-[13px] text-muted-foreground">Новых уведомлений нет.</p>
                        ) : (
                            <ul aria-label="Уведомления" className="divide-y">
                                {notifications.data!.items.slice(0, 4).map((n) => (
                                    <li key={n.id}>
                                        <button
                                            type="button"
                                            onClick={() => void navigate({ href: n.link })}
                                            className="flex w-full items-center justify-between gap-3 px-4 py-2.5 text-left text-[13px] hover:bg-zinc-50"
                                        >
                                            <span className={cn("truncate", !n.read && "font-medium")}>{n.title}</span>
                                            <span className="shrink-0 text-xs text-muted-foreground tabular-nums">
                                                {n.createdAt.slice(0, 10) === now
                                                    ? new Date(n.createdAt).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" })
                                                    : dayMonth(n.createdAt)}
                                            </span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                        )}
                    </Card>
                </div>
            </div>
        </PageBody>
    );
}
