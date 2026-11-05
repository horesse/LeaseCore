import * as React from "react";
import { Link, useParams, useSearch } from "@tanstack/react-router";
import { ExternalLink, MoreHorizontal } from "lucide-react";
import { useTenantGet } from "@/api/generated/tenants/tenants";
import type { QuotaExtraDto, QuotaUseDto, TenantCardDto, TenantStatus } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Breadcrumbs } from "@/components/common/page";
import { StatusBadge, TenantMark } from "@/components/common/status-badge";
import { Button } from "@/components/ui/button";
import {
    DropdownMenu,
    DropdownMenuContent,
    DropdownMenuItem,
    DropdownMenuSeparator,
    DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatDate, formatMinsk, formatMoment, formatMoney } from "@/lib/format";
import { clusterTierNames, featureSources, statusActions, statusNames } from "@/lib/labels";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { JournalTable } from "@/features/journal/journal-table";
import {
    ChangePlanDialog,
    ChangeStatusDialog,
    FeatureDialog,
    RenameDialog,
    featureChange,
    featureChangeLabels,
    type FeatureChange,
} from "./dialogs";
import { ProvisioningSteps } from "./provisioning-steps";
import { MoveDialog, MoveProgress, PurgeMoveSourceDialog } from "./move";
import { DeleteTenantDialog, DeletionProgress } from "./deletion";
import { TenantBackups } from "./restore";
import { QuotaActions, QuotaGrid, QuotaPressure } from "@/features/billing/quotas";
import { QuotaExtraDialog, RemoveQuotaExtraDialog } from "@/features/billing/dialogs";
import { SubscriptionTab } from "@/features/billing/subscription-tab";

export const tenantTabs = [
    { id: "overview", label: "Обзор" },
    { id: "features", label: "Функции" },
    { id: "subscription", label: "Подписка" },
    { id: "provisioning", label: "Подготовка" },
    { id: "journal", label: "Журнал" },
] as const;

export type TenantTab = (typeof tenantTabs)[number]["id"];

type Dialog =
    | { kind: "status"; status: TenantStatus }
    | { kind: "plan" }
    | { kind: "rename" }
    | { kind: "feature"; change: FeatureChange }
    | { kind: "move" }
    | { kind: "delete" }
    | { kind: "purge-source" }
    | { kind: "quota"; quota: QuotaUseDto; extra?: QuotaExtraDto }
    | { kind: "quota-remove"; extra: QuotaExtraDto };

/** The deletion of the company's data runs: the card follows its steps. */
const deleting = (t: TenantCardDto | undefined) => !!t?.deletion && t.deletion.step !== "Done" && !t.deletion.error;

/** Days left of the trial: from today's date in the browser to the last day, as the platform counts 14. */
function daysLeft(date: string | null | undefined) {
    if (!date) return null;
    const [y, m, d] = date.split("-").map(Number);
    const now = new Date();
    return Math.max(0, Math.round((Date.UTC(y, m - 1, d) - Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())) / 86_400_000));
}

function Fact({ label, children }: { label: string; children: React.ReactNode }) {
    return (
        <div className="flex min-w-0 flex-col gap-0.5">
            <span className="text-xs text-muted-foreground">{label}</span>
            <span className="truncate text-[13.5px] font-medium">{children}</span>
        </div>
    );
}

function Section({ title, action, children }: { title: string; action?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section className="flex flex-col rounded-xl border bg-card">
            <header className="flex h-12 items-center justify-between border-b px-5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {action}
            </header>
            {children}
        </section>
    );
}

function Rows({ rows }: { rows: [string, React.ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[180px_1fr] gap-x-4 gap-y-2.5 px-5 py-4 text-[13px]">
            {rows.map(([label, value]) => (
                <React.Fragment key={label}>
                    <dt className="text-muted-foreground">{label}</dt>
                    <dd className="min-w-0 break-words">{value ?? EMPTY}</dd>
                </React.Fragment>
            ))}
        </dl>
    );
}

/** T3: the card of a company: its head with the actions the role allows, then the tabs. */
export function TenantPage() {
    const { id } = useParams({ from: "/tenants/$id" });
    const { tab = "overview" } = useSearch({ from: "/tenants/$id" });
    const session = useSession();
    // A company being prepared, moved or restored refreshes itself until the saga ends.
    const tenant = useTenantGet(id, {
        query: {
            refetchInterval: (q) =>
                q.state.data?.status === "Provisioning" || q.state.data?.move?.active || deleting(q.state.data) ? 2000 : q.state.data?.restore?.active ? 5000 : false,
        },
    });
    const [dialog, setDialog] = React.useState<Dialog | null>(null);
    const close = (open: boolean) => !open && setDialog(null);
    const t = tenant.data;

    if (tenant.error) {
        return (
            <div className="flex flex-col">
                <Breadcrumbs items={[{ label: "Арендаторы", to: "/tenants" }, { label: id }]} />
                <div className="p-6">
                    <ErrorBanner error={tenant.error} />
                </div>
            </div>
        );
    }

    if (!t) {
        return (
            <div className="flex flex-col gap-4 p-6">
                <Skeleton className="h-20 rounded-xl" />
                <Skeleton className="h-64 rounded-xl" />
            </div>
        );
    }

    const statusMoves = session.manageTenants ? t.nextStatuses.filter((s) => statusActions[s]) : [];
    const trialDays = t.status === "Trial" ? daysLeft(t.trialEndsOn) : null;
    const canChangePlan = session.subscriptions && t.status !== "Provisioning" && t.status !== "Deleted";
    const canChangeQuotas = session.subscriptions && t.status !== "Deleted";
    const canDelete = t.canDelete && !t.deletion;
    const tabs = tenantTabs.filter((x) => x.id !== "provisioning" || t.provisioning);
    const moving = t.move?.active ? t.move : null;
    const canMove = session.manageClusters && t.status !== "Provisioning" && t.status !== "Deleted" && !moving && !t.restore?.active;
    // A replacement switches the company to the copy behind the same read-only strip as a move.
    const switching = t.restore?.active && t.restore.mode === "Replace" && t.restore.step === "Switch" ? t.restore : null;
    const maintenance = t.maintenance ?? (switching ? `переключение на копию базы на ${formatMinsk(switching.at)}` : null);

    return (
        <div className="flex flex-col pb-8">
            <Breadcrumbs items={[{ label: "Арендаторы", to: "/tenants" }, { label: t.name }]} />
            <div className="flex items-start gap-4 px-6 pt-5 pb-4">
                <TenantMark name={t.name} className="size-11 rounded-lg text-sm" />
                <div className="flex min-w-0 grow flex-col gap-1">
                    <div className="flex items-center gap-3">
                        <h1 className="truncate text-[22px] font-semibold tracking-tight">{t.name}</h1>
                        <StatusBadge
                            status={t.status}
                            extra={trialDays !== null ? `${trialDays} дн.` : t.provisioning?.error && t.status === "Provisioning" ? "ошибка" : null}
                        />
                    </div>
                    <p className="flex items-center gap-2 text-[13px] text-muted-foreground">
                        <span className="font-mono">{t.id}</span>·
                        <a href={`https://${t.host}`} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 hover:text-foreground hover:underline">
                            {t.host}
                            <ExternalLink className="size-3.5" aria-hidden />
                        </a>
                    </p>
                    {t.reason && (t.status === "Suspended" || t.status === "Disabled" || t.status === "Grace") && (
                        <p className="text-[13px]">
                            Причина: <span className="font-medium">{t.reason}</span>
                        </p>
                    )}
                </div>
                <div className="flex items-center gap-2">
                    {canChangePlan && (
                        <Button variant="outline" onClick={() => setDialog({ kind: "plan" })}>
                            Сменить тариф
                        </Button>
                    )}
                    {(session.manageTenants || canMove || canDelete) && (
                        <DropdownMenu>
                            <DropdownMenuTrigger asChild>
                                <Button variant="outline" size="icon" aria-label="Ещё действия">
                                    <MoreHorizontal aria-hidden />
                                </Button>
                            </DropdownMenuTrigger>
                            <DropdownMenuContent align="end" className="w-60">
                                {session.manageTenants && <DropdownMenuItem onSelect={() => setDialog({ kind: "rename" })}>Переименовать</DropdownMenuItem>}
                                {canMove && (
                                    <DropdownMenuItem onSelect={() => setDialog({ kind: "move" })}>Перенести на другой кластер</DropdownMenuItem>
                                )}
                                {statusMoves.length > 0 && (session.manageTenants || canMove) && <DropdownMenuSeparator />}
                                {canDelete && (
                                    <>
                                        <DropdownMenuSeparator />
                                        <DropdownMenuItem onSelect={() => setDialog({ kind: "delete" })} className="text-destructive">
                                            Удалить данные сейчас
                                        </DropdownMenuItem>
                                    </>
                                )}
                                {statusMoves.map((s) => (
                                    <DropdownMenuItem
                                        key={s}
                                        onSelect={() => setDialog({ kind: "status", status: s })}
                                        className={cn((s === "Suspended" || s === "Disabled" || s === "Deleted") && "text-destructive")}
                                    >
                                        {statusActions[s]}
                                    </DropdownMenuItem>
                                ))}
                            </DropdownMenuContent>
                        </DropdownMenu>
                    )}
                </div>
            </div>
            <div className="mx-6 mb-4 grid grid-cols-5 gap-6 rounded-xl border bg-card px-5 py-3.5">
                <Fact label="Тариф">
                    {t.plan.name} · {t.status === "Trial" ? "пробный период" : `${formatMoney(t.monthlyAmount)} BYN/мес`}
                </Fact>
                <Fact label={t.status === "Trial" ? "Пробный до" : t.status === "Disabled" ? "Данные хранятся до" : "В статусе с"}>
                    {t.status === "Trial" ? formatDate(t.trialEndsOn) : t.status === "Disabled" ? formatDate(t.dataKeptUntil) : formatDate(t.statusSince)}
                </Fact>
                <Fact label="Размещение">
                    <Link to="/clusters/$id" params={{ id: t.cluster }} className="hover:underline" title={`${t.cluster} · ${t.database}`}>
                        {t.clusterName}
                    </Link>{" "}
                    <span className="font-normal text-muted-foreground">· {clusterTierNames[t.clusterTier].toLowerCase()}</span>
                </Fact>
                <Fact label="Создан">{formatDate(t.createdAt)}</Fact>
                <Fact label="Администратор">{t.administrator ? `${t.administrator.lastName} ${t.administrator.firstName}` : EMPTY}</Fact>
            </div>
            {t.deletion && (
                <div className="mx-6 mb-4">
                    <DeletionProgress tenantId={t.id} deletion={t.deletion} canRetry={session.manageTenants} />
                </div>
            )}
            {(maintenance || moving) && (
                <div className="mx-6 mb-4 flex flex-col gap-4">
                    {maintenance && (
                        <div
                            role="status"
                            className="rounded-xl border border-amber-200 bg-amber-50 px-5 py-3.5 text-[13px] text-amber-900 dark:border-amber-900 dark:bg-amber-950 dark:text-amber-200"
                        >
                            <span className="font-medium">Арендатор только для чтения:</span> {maintenance}
                        </div>
                    )}
                    {moving && <MoveProgress tenant={t} move={moving} canManage={session.manageClusters} />}
                </div>
            )}
            <nav className="flex gap-1 border-b px-6" aria-label="Разделы арендатора">
                {tabs.map((x) => (
                    <Link
                        key={x.id}
                        to="/tenants/$id"
                        params={{ id }}
                        search={{ tab: x.id === "overview" ? undefined : x.id }}
                        aria-current={tab === x.id ? "page" : undefined}
                        className={cn(
                            "-mb-px flex items-center gap-1.5 border-b-2 border-transparent px-2.5 pt-1 pb-2.5 text-sm text-muted-foreground hover:text-foreground",
                            tab === x.id && "border-foreground font-medium text-foreground",
                        )}
                    >
                        {x.label}
                        {x.id === "provisioning" && t.provisioning?.error && <span className="size-1.5 rounded-full bg-red-600" aria-label="ошибка" />}
                    </Link>
                ))}
            </nav>
            <div className="flex flex-col gap-4 px-6 pt-5">
                {tab === "overview" && (
                    <OverviewTab
                        tenant={t}
                        canManageClusters={session.manageClusters}
                        onPurgeSource={() => setDialog({ kind: "purge-source" })}
                        quotaActions={
                            canChangeQuotas
                                ? (quota, extra) => (
                                      <QuotaActions
                                          extra={extra}
                                          onAdd={() => setDialog({ kind: "quota", quota, extra })}
                                          onRemove={() => extra && setDialog({ kind: "quota-remove", extra })}
                                      />
                                  )
                                : undefined
                        }
                    />
                )}
                {tab === "features" && <FeaturesTab tenant={t} canChange={session.subscriptions && t.status !== "Deleted"} onChange={(change) => setDialog({ kind: "feature", change })} />}
                {tab === "subscription" && <SubscriptionTab tenantId={t.id} quotaExtras={t.quotaExtras} />}
                {tab === "provisioning" && t.provisioning && <ProvisioningSteps tenantId={t.id} provisioning={t.provisioning} canRetry={session.provisioning} />}
                {tab === "journal" && <JournalTable entries={t.journal} showTenant={false} />}
            </div>

            {dialog?.kind === "status" && <ChangeStatusDialog tenant={t} status={dialog.status} open onOpenChange={close} />}
            {dialog?.kind === "plan" && <ChangePlanDialog tenant={t} open onOpenChange={close} />}
            {dialog?.kind === "rename" && <RenameDialog tenant={t} open onOpenChange={close} />}
            {dialog?.kind === "feature" && <FeatureDialog tenant={t} change={dialog.change} open onOpenChange={close} />}
            {dialog?.kind === "move" && <MoveDialog tenant={t} open onOpenChange={close} />}
            {dialog?.kind === "delete" && <DeleteTenantDialog tenant={t} open onOpenChange={close} />}
            {dialog?.kind === "purge-source" && t.move && <PurgeMoveSourceDialog tenant={t} move={t.move} open onOpenChange={close} />}
            {dialog?.kind === "quota" && <QuotaExtraDialog tenantId={t.id} quota={dialog.quota} extra={dialog.extra} open onOpenChange={close} />}
            {dialog?.kind === "quota-remove" && <RemoveQuotaExtraDialog tenantId={t.id} extra={dialog.extra} open onOpenChange={close} />}
        </div>
    );
}

function OverviewTab({
    tenant: t,
    canManageClusters,
    onPurgeSource,
    quotaActions,
}: {
    tenant: TenantCardDto;
    canManageClusters: boolean;
    onPurgeSource: () => void;
    quotaActions?: (quota: QuotaUseDto, extra: QuotaExtraDto | undefined) => React.ReactNode;
}) {
    return (
        <>
            {t.hold && (
                <div role="alert" className="rounded-xl border border-red-200 bg-red-50 px-5 py-3.5 text-[13px] text-red-800 dark:border-red-900 dark:bg-red-950 dark:text-red-200">
                    Не оплачен счёт <span className="font-medium">{t.hold.number}</span> на {formatMoney(t.hold.total)} BYN, срок был {formatDate(t.hold.dueOn)}.{" "}
                    <Link to="/tenants/$id" params={{ id: t.id }} search={{ tab: "subscription" }} className="font-medium underline">
                        К подписке
                    </Link>
                </div>
            )}
            <QuotaPressure quotas={t.quotas} />
            {t.quotas.length > 0 && (
                <Section title="Квоты" action={<span className="text-xs text-muted-foreground">{t.measuredAt ? `замер ${formatMoment(t.measuredAt)}` : "ещё не измерены"}</span>}>
                    <QuotaGrid quotas={t.quotas} extras={t.quotaExtras} actions={quotaActions} />
                </Section>
            )}
            <div className="grid grid-cols-2 items-start gap-4">
                <div className="flex flex-col gap-4">
                    {t.provisioning?.error && (
                        <div role="alert" className="rounded-xl border border-red-200 bg-red-50 px-5 py-3.5 text-[13px] text-red-800">
                            Подготовка остановилась: {t.provisioning.error}.{" "}
                            <Link to="/tenants/$id" params={{ id: t.id }} search={{ tab: "provisioning" }} className="font-medium underline">
                                К шагам подготовки
                            </Link>
                        </div>
                    )}
                    <Section title="Компания">
                        <Rows
                            rows={[
                                ["Название", t.name],
                                ["Код", <span className="font-mono">{t.id}</span>],
                                ["Адрес", t.host],
                                ["Статус", statusNames[t.status]],
                                ["Создан", `${formatMoment(t.createdAt)} · ${t.createdBy}`],
                            ]}
                        />
                    </Section>
                    <Section title="Первый администратор">
                        {t.administrator ? (
                            <Rows
                                rows={[
                                    ["ФИО", [t.administrator.lastName, t.administrator.firstName, t.administrator.middleName].filter(Boolean).join(" ")],
                                    ["Почта", t.administrator.email],
                                    ["Табельный номер", t.administrator.personnelNumber ?? "000001"],
                                ]}
                            />
                        ) : (
                            <p className="px-5 py-4 text-[13px] text-muted-foreground">Компания со стенда: администратор заведён в ней самой.</p>
                        )}
                    </Section>
                </div>
                <div className="flex flex-col gap-4">
                    <Section title="Данные и размещение">
                        <Rows
                            rows={[
                                [
                                    "Кластер",
                                    <span>
                                        <Link to="/clusters/$id" params={{ id: t.cluster }} className="font-medium hover:underline">
                                            {t.clusterName}
                                        </Link>{" "}
                                        <span className="font-mono text-xs text-muted-foreground">{t.cluster}</span> · {clusterTierNames[t.clusterTier].toLowerCase()}
                                    </span>,
                                ],
                                ["База", <span className="font-mono">{t.database}</span>],
                                ["Бакет файлов", <span className="font-mono">{t.bucket}</span>],
                                ...(t.move && !t.move.active
                                    ? ([
                                          [
                                              "Последний перенос",
                                              `${t.move.fromCluster} → ${t.move.toCluster} · ${t.move.step === "Done" ? `готово ${formatMoment(t.move.finishedAt)}` : `отменён ${formatMoment(t.move.finishedAt)}`}${t.move.files > 0 ? ` · файлов перенесено: ${t.move.files}` : ""}`,
                                          ],
                                          ...(t.move.step === "Done"
                                              ? [
                                                    [
                                                        "Старая база",
                                                        t.move.purgedAt ? (
                                                            `удалена ${formatMoment(t.move.purgedAt)}`
                                                        ) : (
                                                            <span className="flex flex-wrap items-center gap-x-2">
                                                                <span>
                                                                    на {t.move.fromCluster}, только чтение
                                                                    {t.move.keepUntil && ` до ${formatDate(t.move.keepUntil)}`}
                                                                </span>
                                                                {canManageClusters && (
                                                                    <button type="button" className="text-destructive hover:underline" onClick={onPurgeSource}>
                                                                        Удалить сейчас
                                                                    </button>
                                                                )}
                                                            </span>
                                                        ),
                                                    ],
                                                ]
                                              : []),
                                      ] as [string, React.ReactNode][])
                                    : []),
                            ]}
                        />
                    </Section>
                    <TenantBackups tenant={t} canManage={canManageClusters} />
                    <Section title="История статусов">
                        {t.history.length === 0 ? (
                            <p className="px-5 py-4 text-[13px] text-muted-foreground">Статус не менялся.</p>
                        ) : (
                            <ol className="flex flex-col">
                                {t.history.map((h, i) => (
                                    <li key={i} className="flex flex-col gap-0.5 border-b px-5 py-2.5 text-[13px] last:border-0">
                                        <span>
                                            {statusNames[h.from]} → <span className="font-medium">{statusNames[h.to]}</span>
                                            {h.reason && <span className="text-muted-foreground"> · {h.reason}</span>}
                                        </span>
                                        <span className="text-xs text-muted-foreground">
                                            {formatMoment(h.at)} · {h.by === "platform" ? "Платформа" : h.by}
                                        </span>
                                    </li>
                                ))}
                            </ol>
                        )}
                    </Section>
                </div>
            </div>
        </>
    );
}

function FeaturesTab({ tenant: t, canChange, onChange }: { tenant: TenantCardDto; canChange: boolean; onChange: (change: FeatureChange) => void }) {
    return (
        <>
            <p className="text-[13px] text-muted-foreground">
                Ядро лизинга работает в любом тарифе. Платные функции идут из тарифа «{t.plan.name}», докупаются или выдаются исключением.
            </p>
            <Table>
                <TableHeader>
                    <TableRow>
                        <TableHead>Функция</TableHead>
                        <TableHead>У компании</TableHead>
                        <TableHead>Почему</TableHead>
                        <TableHead className="text-right">BYN/мес</TableHead>
                        {canChange && <TableHead className="w-48" />}
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {t.features.map((f) => {
                        const change = featureChange(f);
                        return (
                            <TableRow key={f.feature} data-feature={f.feature} className="h-12">
                                <TableCell>
                                    <span className="flex flex-col">
                                        <span className="font-medium">{f.name}</span>
                                        <span className="font-mono text-xs text-muted-foreground">{f.feature}</span>
                                    </span>
                                </TableCell>
                                <TableCell>
                                    {f.enabled ? <span className="font-medium text-green-700">Есть</span> : <span className="text-muted-foreground">Нет</span>}
                                </TableCell>
                                <TableCell className="text-muted-foreground">
                                    {featureSources[f.source] ?? f.source}
                                    {f.source === "none" && f.inPlan === "AddOn" && " · можно докупить"}
                                    {f.reason && ` · ${f.reason}`}
                                </TableCell>
                                <TableCell className="text-right font-mono text-xs">{f.monthlyPrice != null ? formatMoney(f.monthlyPrice) : EMPTY}</TableCell>
                                {canChange && (
                                    <TableCell className="text-right">
                                        {change && (
                                            <Button size="sm" variant={change.kind === "AddOn" ? "default" : "ghost"} onClick={() => onChange(change)}>
                                                {featureChangeLabels[change.kind]}
                                            </Button>
                                        )}
                                    </TableCell>
                                )}
                            </TableRow>
                        );
                    })}
                </TableBody>
            </Table>
        </>
    );
}
