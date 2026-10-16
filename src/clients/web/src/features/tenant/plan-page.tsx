import { useTenantGetSubscription } from "@/api/generated/account/account";
import type { TenantSubscription } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageTitle } from "@/components/common/page";
import { Skeleton } from "@/components/ui/skeleton";
import { EMPTY, formatDate, formatMoment, formatMoney, formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";

type Quota = TenantSubscription["quotas"][number];

const gigabyte = 1024 ** 3;

/** A quota's value in its unit: gigabytes for files and the database, a count for the rest. */
export function formatQuota(resource: string, value: number | null | undefined): string {
    if (value == null) return EMPTY;
    if (resource !== "storage" && resource !== "database") return formatNumber(value);
    const gb = value / gigabyte;
    return `${formatNumber(gb >= 10 ? Math.round(gb) : Math.round(gb * 10) / 10)} ГБ`;
}

const kindHints: Record<string, string> = {
    hard: "при лимите новое не создаётся",
    soft: "ещё 10% сверх лимита, затем стоп",
    overage: "сверх лимита работает, оплачивается в следующем счёте",
    rate: "в сутки, сверх лимита запросы ждут",
};

/** The quotas that are near their limit and will stop the work: not an overage one, which only costs more. */
export const tightQuotas = (quotas: Quota[], from: number) => quotas.filter((q) => q.kind !== "overage" && (q.percent ?? 0) >= from);

function QuotaCard({ quota }: { quota: Quota }) {
    const p = quota.percent ?? 0;
    const tone = p > 100 && quota.kind === "overage" ? "bg-violet-600" : p >= 100 ? "bg-red-600" : p >= 80 ? "bg-amber-500" : "bg-emerald-600";
    return (
        <div className="flex flex-col gap-2 rounded-xl border bg-card px-4 py-3.5" data-quota={quota.resource}>
            <span className="text-[13px] text-muted-foreground">{quota.name}</span>
            <span className="flex items-baseline gap-1.5">
                <span className={cn("text-xl font-semibold tracking-tight", p >= 100 && quota.kind !== "overage" && "text-red-700 dark:text-red-400")}>
                    {formatQuota(quota.resource, quota.used)}
                </span>
                <span className="text-[13px] text-muted-foreground">из {formatQuota(quota.resource, quota.limit)}</span>
            </span>
            <div
                className="h-1.5 overflow-hidden rounded-full bg-muted"
                role="meter"
                aria-label={quota.name}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={Math.min(100, p)}
            >
                <div className={cn("h-full rounded-full", tone)} style={{ width: `${Math.min(100, p)}%` }} />
            </div>
            <span className="text-xs text-muted-foreground">
                {quota.percent != null ? `${quota.percent}% · ` : ""}
                {kindHints[quota.kind] ?? quota.kind}
            </span>
        </div>
    );
}

/** «Тариф и лимиты» for the company's administrator: the plan, what the company uses of it and the unpaid invoice. */
export function TenantPlanPage() {
    const subscription = useTenantGetSubscription();
    const s = subscription.data;

    return (
        <div className="flex flex-col pb-8">
            <PageTitle title="Тариф и лимиты" />
            <div className="flex max-w-[1100px] flex-col gap-5 px-6">
                <ErrorBanner error={subscription.error} />
                {!s ? (
                    !subscription.error && <Skeleton className="h-64 rounded-xl" />
                ) : (
                    <>
                        {s.unpaidInvoice && (
                            <div
                                role="alert"
                                className="rounded-xl border border-red-200 bg-red-50 px-5 py-3.5 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950 dark:text-red-200"
                            >
                                <span className="font-medium">Не оплачен счёт {s.unpaidInvoice.number}</span> на {formatMoney(s.unpaidInvoice.total)} BYN, срок
                                оплаты был {formatDate(s.unpaidInvoice.dueOn)}. После оплаты компания продолжит работу сама, обычно в течение дня после
                                поступления денег.
                            </div>
                        )}
                        <dl className="grid grid-cols-3 gap-6 rounded-xl border bg-card px-5 py-4 text-[13px]">
                            <div className="flex flex-col gap-0.5">
                                <dt className="text-xs text-muted-foreground">Тариф</dt>
                                <dd className="text-[15px] font-semibold">{s.plan ?? EMPTY}</dd>
                            </div>
                            <div className="flex flex-col gap-0.5">
                                <dt className="text-xs text-muted-foreground">Потребление измерено</dt>
                                <dd className="text-[15px] font-medium">{formatMoment(s.measuredAt)}</dd>
                            </div>
                            <div className="flex flex-col gap-0.5">
                                <dt className="text-xs text-muted-foreground">Сменить тариф или докупить лимит</dt>
                                <dd>
                                    <a href="mailto:support@leasecore.by?subject=Смена%20тарифа" className="font-medium underline">
                                        support@leasecore.by
                                    </a>
                                </dd>
                            </div>
                        </dl>
                        {s.quotas.length === 0 ? (
                            <p className="text-[13px] text-muted-foreground">Тариф ничего не ограничивает.</p>
                        ) : (
                            <div className="grid grid-cols-4 gap-3">
                                {s.quotas.map((q) => (
                                    <QuotaCard key={q.resource} quota={q} />
                                ))}
                            </div>
                        )}
                        <p className="text-xs text-muted-foreground">
                            Пользователи это работающие сотрудники, договоры считаются подписанные и действующие, письма и печать с 1-го числа месяца.
                            Потребление здесь считается сейчас, платформа получает его раз в час.
                        </p>
                    </>
                )}
            </div>
        </div>
    );
}
