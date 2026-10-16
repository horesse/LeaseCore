import * as React from "react";
import { toast } from "sonner";
import { usePlanList } from "@/api/generated/plans/plans";
import { useSubscriptionPreviewPlanChange } from "@/api/generated/subscriptions/subscriptions";
import {
    useTenantAddFeature,
    useTenantChangePlan,
    useTenantChangeStatus,
    useTenantRemoveFeature,
    useTenantRename,
} from "@/api/generated/tenants/tenants";
import type { Availability, ExtraKind, TenantCardDto, TenantFeatureDto, TenantStatus } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Textarea } from "@/components/ui/textarea";
import { formatDate, formatMoney } from "@/lib/format";
import { availabilityNames, statusActions, statusEffects, statusNames, statusNeedsReason } from "@/lib/labels";
import { cn } from "@/lib/utils";
import { formatQuota } from "@/features/billing/quotas";

/** What every change of a company refreshes: its card, the list, the overview and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/tenants", "/api/overview", "/api/journal", "/api/plans", "/api/features");
}

/** A window is mounted only while open (the card renders it then), so its fields start fresh every time. */
interface DialogProps {
    tenant: TenantCardDto;
    open: boolean;
    onOpenChange: (open: boolean) => void;
}

/** W4 and the like: moves the company to a status; a suspension or a closing asks for the reason its staff will read. */
export function ChangeStatusDialog({ tenant, status, open, onOpenChange }: DialogProps & { status: TenantStatus }) {
    const refresh = useRefresh();
    const change = useTenantChangeStatus({ mutation: { onSuccess: refresh } });
    const [reason, setReason] = React.useState("");
    const needsReason = statusNeedsReason(status);
    const destructive = status === "Suspended" || status === "Disabled" || status === "Deleted";
    const action = statusActions[status] ?? statusNames[status];

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>
                        {action} {tenant.name}?
                    </DialogTitle>
                    <DialogDescription>{statusEffects[status]}</DialogDescription>
                </DialogHeader>
                <form
                    id="status-form"
                    className="flex flex-col gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        change.mutate(
                            { id: tenant.id, data: { status, reason: reason.trim() || null } },
                            {
                                onSuccess: () => {
                                    toast.success(`${tenant.name}: ${statusNames[status].toLowerCase()}`);
                                    onOpenChange(false);
                                },
                            },
                        );
                    }}
                >
                    {needsReason && (
                        <div className="flex flex-wrap gap-2" role="group" aria-label="Частые причины">
                            {["Неоплата", "Запрос арендатора", "Нарушение условий"].map((r) => (
                                <button
                                    key={r}
                                    type="button"
                                    onClick={() => setReason(r)}
                                    className={cn("h-7 rounded-full border px-3 text-xs hover:bg-accent", reason === r && "border-foreground")}
                                >
                                    {r}
                                </button>
                            ))}
                        </div>
                    )}
                    <Field
                        label={needsReason ? "Причина" : "Комментарий"}
                        htmlFor="status-reason"
                        hint={needsReason ? "Её увидят сотрудники компании на экране входа." : "Попадёт в журнал."}
                        error={change.error?.fieldErrors.reason}
                    >
                        <Textarea id="status-reason" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} required={needsReason} maxLength={500} />
                    </Field>
                    <ErrorBanner error={change.error && !change.error.fieldErrors.reason ? change.error : null} />
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="status-form" variant={destructive ? "destructive" : "default"} pending={change.isPending}>
                        {action}
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

function OfferCell({ availability, price }: { availability: Availability; price?: number | null }) {
    if (availability === "Included") return <span className="text-green-700">✓</span>;
    if (availability === "AddOn") return <span className="text-muted-foreground">докупка{price != null && ` · ${formatMoney(price)}`}</span>;
    return <span className="text-muted-foreground">—</span>;
}

function QuotaCell({ resource, limit }: { resource: string; limit: number | null | undefined }) {
    return <span className="font-mono text-xs">{limit == null ? "без лимита" : formatQuota(resource, limit)}</span>;
}

/** W1: another plan for the company; what changes in its functions and limits, and the surcharge, before the change. */
export function ChangePlanDialog({ tenant, open, onOpenChange }: DialogProps) {
    const refresh = useRefresh();
    const plans = usePlanList();
    const change = useTenantChangePlan({ mutation: { onSuccess: refresh } });
    // A plan taken out of sale is not offered; the company's own stays on its card even when archived.
    const choices = (plans.data ?? []).filter((p) => !p.trial && !p.archived && p.code !== tenant.plan.code);
    const [code, setCode] = React.useState("");
    const target = choices.find((p) => p.code === code) ?? choices[0];
    const bought = tenant.features.filter((f) => f.source === "addon");
    const preview = useSubscriptionPreviewPlanChange(tenant.id, { plan: target?.code ?? "" }, { query: { enabled: !!target } });
    const surcharge = preview.data?.plan === target?.code ? preview.data : undefined;

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[600px]">
                <DialogHeader>
                    <DialogTitle>Сменить тариф {tenant.name}</DialogTitle>
                    <DialogDescription>Новые функции действуют сразу. Докупленное, что новый тариф включает или не продаёт, снимается.</DialogDescription>
                </DialogHeader>
                <Field label="Новый тариф" htmlFor="plan-target">
                    <NativeSelect id="plan-target" value={target?.code ?? ""} onChange={(e) => setCode(e.target.value)}>
                        {choices.map((p) => (
                            <option key={p.code} value={p.code}>
                                {p.name} · {p.priceFrom ? "от " : ""}
                                {formatMoney(p.monthlyPrice)} BYN/мес
                            </option>
                        ))}
                    </NativeSelect>
                </Field>
                {target && (
                    <div className="overflow-hidden rounded-lg border text-[13px]">
                        <div className="grid grid-cols-[1fr_140px_140px] bg-muted px-3 py-2 font-medium text-muted-foreground">
                            <span>Что меняется</span>
                            <span>{tenant.plan.name}</span>
                            <span>{target.name}</span>
                        </div>
                        <div className="grid grid-cols-[1fr_140px_140px] border-t px-3 py-2">
                            <span>Цена, BYN/мес</span>
                            <span className="font-mono text-xs">{formatMoney(tenant.plan.monthlyPrice)}</span>
                            <span className="font-mono text-xs">{formatMoney(target.monthlyPrice)}</span>
                        </div>
                        {tenant.plan.features.map((f) => {
                            const next = target.features.find((t) => t.feature === f.feature);
                            if (!next || (next.availability === f.availability && next.addOnPrice === f.addOnPrice)) return null;
                            return (
                                <div key={f.feature} className="grid grid-cols-[1fr_140px_140px] border-t px-3 py-2">
                                    <span>{f.name}</span>
                                    <OfferCell availability={f.availability} price={f.addOnPrice} />
                                    <OfferCell availability={next.availability} price={next.addOnPrice} />
                                </div>
                            );
                        })}
                        {tenant.plan.quotas.map((q) => {
                            const next = target.quotas.find((t) => t.resource === q.resource);
                            if (!next || (next.limit === q.limit && next.kind === q.kind)) return null;
                            return (
                                <div key={q.resource} className="grid grid-cols-[1fr_140px_140px] border-t px-3 py-2" data-quota={q.resource}>
                                    <span>{q.name}</span>
                                    <QuotaCell resource={q.resource} limit={q.limit} />
                                    <QuotaCell resource={next.resource} limit={next.limit} />
                                </div>
                            );
                        })}
                    </div>
                )}
                {surcharge && (
                    <p className="rounded-lg bg-muted px-3 py-2.5 text-[13px]" data-testid="plan-surcharge">
                        {!surcharge.billed
                            ? "Этот месяц ещё не выставлен: новая цена войдёт в ближайший счёт целиком."
                            : surcharge.surcharge > 0
                              ? `Доплата за ${formatDate(surcharge.from)}–${formatDate(surcharge.to)}: ${formatMoney(surcharge.surcharge)} BYN без НДС, строкой в следующем счёте.`
                              : "Тариф дешевле: доплаты нет, новая цена со следующего счёта. Уже выставленный счёт не меняется."}
                    </p>
                )}
                {target && bought.some((f) => target.features.find((t) => t.feature === f.feature)?.availability !== "AddOn") && (
                    <p className="text-[13px] text-muted-foreground">
                        Снимутся докупки:{" "}
                        {bought
                            .filter((f) => target.features.find((t) => t.feature === f.feature)?.availability !== "AddOn")
                            .map((f) => f.name)
                            .join(", ")}
                        .
                    </p>
                )}
                <ErrorBanner error={change.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        disabled={!target}
                        pending={change.isPending}
                        onClick={() =>
                            target &&
                            change.mutate(
                                { id: tenant.id, data: { plan: target.code } },
                                {
                                    onSuccess: () => {
                                        toast.success(`${tenant.name}: тариф «${target.name}»`);
                                        onOpenChange(false);
                                    },
                                },
                            )
                        }
                    >
                        Сменить тариф
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The change a row of «Функции» offers: buy, grant or revoke by exception, or back to the plan. */
export type FeatureChange = { kind: ExtraKind; feature: TenantFeatureDto } | { kind: "Remove"; feature: TenantFeatureDto };

export function featureChange(f: TenantFeatureDto): FeatureChange | null {
    if (f.source === "addon" || f.source === "grant" || f.source === "revoke") return { kind: "Remove", feature: f };
    if (f.enabled) return { kind: "Revoke", feature: f };
    if (f.inPlan === "AddOn") return { kind: "AddOn", feature: f };
    return { kind: "Grant", feature: f };
}

export const featureChangeLabels: Record<FeatureChange["kind"], string> = {
    AddOn: "Подключить",
    Grant: "Выдать исключением",
    Revoke: "Отключить",
    Remove: "Вернуть по тарифу",
};

const featureChangeDone: Record<FeatureChange["kind"], string> = {
    AddOn: "докуплена",
    Grant: "выдана исключением",
    Revoke: "отключена",
    Remove: "снова по тарифу",
};

/** W8: buys a function on top of the plan, gives or takes one away by exception (with a reason), or undoes that. */
export function FeatureDialog({ tenant, change, open, onOpenChange }: DialogProps & { change: FeatureChange | null }) {
    const refresh = useRefresh();
    const add = useTenantAddFeature({ mutation: { onSuccess: refresh } });
    const remove = useTenantRemoveFeature({ mutation: { onSuccess: refresh } });
    const [reason, setReason] = React.useState("");

    if (!change) return null;
    const { feature, kind } = change;
    const price = tenant.plan.features.find((f) => f.feature === feature.feature)?.addOnPrice;
    const needsReason = kind === "Grant" || kind === "Revoke";
    const done = () => {
        toast.success(`${feature.name}: ${featureChangeDone[kind]}`);
        onOpenChange(false);
    };
    const error = add.error ?? remove.error;

    const description = {
        AddOn: `Докупка к тарифу «${tenant.plan.name}»: ${formatMoney(price ?? 0)} BYN в месяц, пока функцию не отключат.`,
        Grant: `Тариф «${tenant.plan.name}» её не продаёт (${availabilityNames[feature.inPlan].toLowerCase()}). Исключение бесплатно и видно в журнале.`,
        Revoke: "Функция входит в тариф, но у этой компании её не будет. Данные функции станут доступны только для чтения, ничего не удаляется.",
        Remove:
            feature.source === "addon"
                ? "Докупка снимается, функция будет такой, как в тарифе. Данные функции останутся доступны для чтения."
                : "Исключение снимается, функция будет такой, как в тарифе.",
    }[kind];

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>
                        {featureChangeLabels[kind]}: {feature.name}
                    </DialogTitle>
                    <DialogDescription>{description}</DialogDescription>
                </DialogHeader>
                {needsReason && (
                    <Field label="Причина" htmlFor="feature-reason" hint="Попадёт в журнал платформы." error={add.error?.fieldErrors.reason}>
                        <Input id="feature-reason" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
                    </Field>
                )}
                <ErrorBanner error={error && !add.error?.fieldErrors.reason ? error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        variant={kind === "Revoke" ? "destructive" : "default"}
                        disabled={needsReason && reason.trim().length === 0}
                        pending={add.isPending || remove.isPending}
                        onClick={() =>
                            kind === "Remove"
                                ? remove.mutate({ id: tenant.id, feature: feature.feature }, { onSuccess: done })
                                : add.mutate({ id: tenant.id, data: { feature: feature.feature, kind, reason: reason.trim() || null } }, { onSuccess: done })
                        }
                    >
                        {featureChangeLabels[kind]}
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** The name staff see in the app; the code (the address) never changes. */
export function RenameDialog({ tenant, open, onOpenChange }: DialogProps) {
    const refresh = useRefresh();
    const rename = useTenantRename({ mutation: { onSuccess: refresh } });
    const [name, setName] = React.useState(tenant.name);

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Переименовать арендатора</DialogTitle>
                    <DialogDescription>Код {tenant.id} и адрес не меняются.</DialogDescription>
                </DialogHeader>
                <form
                    id="rename-form"
                    onSubmit={(e) => {
                        e.preventDefault();
                        rename.mutate({ id: tenant.id, data: { name: name.trim() } }, { onSuccess: () => (toast.success("Название сохранено"), onOpenChange(false)) });
                    }}
                >
                    <Field label="Название" htmlFor="tenant-name" error={rename.error?.fieldErrors.name}>
                        <Input id="tenant-name" value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
                    </Field>
                </form>
                <ErrorBanner error={rename.error && !rename.error.fieldErrors.name ? rename.error : null} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="rename-form" pending={rename.isPending}>
                        Сохранить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
