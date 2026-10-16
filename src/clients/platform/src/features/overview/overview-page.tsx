import { Link } from "@tanstack/react-router";
import { ArrowRight, CircleAlert } from "lucide-react";
import { useOverviewGet } from "@/api/generated/overview/overview";
import { useTenantList } from "@/api/generated/tenants/tenants";
import type { TenantRowDto } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { StatusBadge, TenantMark } from "@/components/common/status-badge";
import { Skeleton } from "@/components/ui/skeleton";
import { formatMoment, formatMoney } from "@/lib/format";
import { actorName, journalAction } from "@/lib/labels";

function Kpi({ label, value, hint, accent }: { label: string; value: React.ReactNode; hint?: React.ReactNode; accent?: boolean }) {
    return (
        <div className="flex flex-col gap-1 rounded-xl border bg-card px-5 py-4">
            <span className="text-[13px] text-muted-foreground">{label}</span>
            <span className={accent ? "text-[26px] font-semibold tracking-tight text-attention" : "text-[26px] font-semibold tracking-tight"}>{value}</span>
            {hint && <span className="text-xs text-muted-foreground">{hint}</span>}
        </div>
    );
}

function Card({ title, action, children }: { title: string; action?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section className="flex flex-col rounded-xl border bg-card">
            <header className="flex h-12 items-center justify-between border-b px-5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {action}
            </header>
            <div className="flex flex-col">{children}</div>
        </section>
    );
}

/** Why the company is in «Требует внимания». */
function attentionText(row: TenantRowDto) {
    if (row.provisioningError) return `Подготовка остановилась: ${row.provisioningError}`;
    if (row.status === "Provisioning") return "Готовится";
    return row.reason ?? (row.status === "Grace" ? "Срок оплаты прошёл" : "Только чтение");
}

/** T1: how the platform is doing: the companies by status, the revenue by plan, what needs a look and what happened. */
export function OverviewPage() {
    const overview = useOverviewGet();
    const tenants = useTenantList();
    const data = overview.data;

    const revenue = new Map<string, number>();
    for (const t of tenants.data ?? []) revenue.set(t.plan, (revenue.get(t.plan) ?? 0) + t.monthlyAmount);
    const top = Math.max(1, ...revenue.values());

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Обзор платформы" />
            <div className="flex flex-col gap-5 px-6">
                <ErrorBanner error={overview.error} />
                {!data ? (
                    <div className="grid grid-cols-5 gap-4">
                        {[0, 1, 2, 3, 4].map((i) => (
                            <Skeleton key={i} className="h-[104px] rounded-xl" />
                        ))}
                    </div>
                ) : (
                    <>
                        <div className="grid grid-cols-5 gap-4">
                            <Kpi label="Активные арендаторы" value={data.byStatus.Active ?? 0} hint={`всего ${data.tenants}`} />
                            <Kpi label="Выручка в месяц, BYN" value={formatMoney(data.monthlyRevenue)} hint="по тарифам и докупкам, без НДС" />
                            <Kpi label="Пробный период" value={data.byStatus.Trial ?? 0} hint={`готовятся ${data.byStatus.Provisioning ?? 0}`} />
                            <Kpi
                                label="Требуют внимания"
                                value={data.attention.length}
                                hint={`льготный период ${data.byStatus.Grace ?? 0}, приостановлены ${data.byStatus.Suspended ?? 0}`}
                                accent={data.attention.length > 0}
                            />
                            <Kpi
                                label="К оплате, BYN"
                                value={
                                    <Link to="/invoices" search={{ overdue: data.overdueInvoices > 0 ? true : undefined }} className="hover:underline">
                                        {formatMoney(data.unpaid)}
                                    </Link>
                                }
                                hint={data.overdueInvoices > 0 ? `просрочено ${formatMoney(data.overdue)} в ${data.overdueInvoices} сч.` : "просроченных счетов нет"}
                                accent={data.overdueInvoices > 0}
                            />
                        </div>
                        <div className="grid grid-cols-[3fr_2fr] items-start gap-4">
                            <Card
                                title="Требует внимания"
                                action={
                                    <Link to="/tenants" className="text-[13px] text-muted-foreground hover:text-foreground">
                                        Все арендаторы
                                    </Link>
                                }
                            >
                                {data.attention.length === 0 ? (
                                    <p className="px-5 py-6 text-[13px] text-muted-foreground">Все арендаторы работают, подготовок и долгов нет.</p>
                                ) : (
                                    data.attention.map((t) => (
                                        <Link
                                            key={t.id}
                                            to="/tenants/$id"
                                            params={{ id: t.id }}
                                            className="flex items-center gap-3 border-b px-5 py-3 last:border-0 hover:bg-accent/60"
                                        >
                                            <TenantMark name={t.name} />
                                            <span className="flex min-w-0 grow flex-col">
                                                <span className="truncate text-[13.5px] font-medium">{t.name}</span>
                                                <span className={t.provisioningError ? "truncate text-xs text-destructive" : "truncate text-xs text-muted-foreground"}>
                                                    {t.provisioningError && <CircleAlert className="mr-1 inline size-3.5 align-[-2px]" aria-hidden />}
                                                    {attentionText(t)}
                                                </span>
                                            </span>
                                            <StatusBadge status={t.status} />
                                            <ArrowRight className="size-4 text-muted-foreground" aria-hidden />
                                        </Link>
                                    ))
                                )}
                            </Card>
                            <Card
                                title="Выручка по тарифам"
                                action={
                                    <Link to="/plans" className="text-[13px] text-muted-foreground hover:text-foreground">
                                        Тарифы
                                    </Link>
                                }
                            >
                                <div className="flex flex-col gap-3.5 px-5 py-4">
                                    {data.byPlan.map((p) => {
                                        const amount = revenue.get(p.plan) ?? 0;
                                        return (
                                            <div key={p.plan} className="flex flex-col gap-1.5">
                                                <div className="flex items-baseline justify-between text-[13px]">
                                                    <span>
                                                        {p.name} <span className="text-muted-foreground">· {p.tenants}</span>
                                                    </span>
                                                    <span className="font-mono text-xs">{formatMoney(amount)}</span>
                                                </div>
                                                <div className="h-1.5 rounded-full bg-muted">
                                                    <div className="h-1.5 rounded-full bg-orange-600" style={{ width: `${(amount / top) * 100}%` }} />
                                                </div>
                                            </div>
                                        );
                                    })}
                                </div>
                            </Card>
                        </div>
                        <Card
                            title="Последние события"
                            action={
                                <Link to="/journal" className="text-[13px] text-muted-foreground hover:text-foreground">
                                    Журнал
                                </Link>
                            }
                        >
                            {data.recent.length === 0 ? (
                                <p className="px-5 py-6 text-[13px] text-muted-foreground">Событий пока нет.</p>
                            ) : (
                                data.recent.map((e) => (
                                    <div key={e.id} className="flex items-baseline gap-4 border-b px-5 py-2.5 text-[13px] last:border-0">
                                        <span className="w-32 shrink-0 font-mono text-xs text-muted-foreground">{formatMoment(e.at)}</span>
                                        <span className="w-36 shrink-0 truncate">{actorName(e.actor)}</span>
                                        <span className="w-40 shrink-0 font-medium">{journalAction(e.action)}</span>
                                        <span className="min-w-0 grow truncate text-muted-foreground" title={e.details}>
                                            {e.tenantId && (
                                                <Link to="/tenants/$id" params={{ id: e.tenantId }} className="mr-1.5 font-mono text-xs text-foreground hover:underline">
                                                    {e.tenantId}
                                                </Link>
                                            )}
                                            {e.details}
                                        </span>
                                    </div>
                                ))
                            )}
                        </Card>
                    </>
                )}
            </div>
        </div>
    );
}
