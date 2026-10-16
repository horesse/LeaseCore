import * as React from "react";
import { useParams } from "@tanstack/react-router";
import { toast } from "sonner";
import { usePlanList, usePlanUpdate } from "@/api/generated/plans/plans";
import type { Availability, PlanDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { parseNumber } from "@/lib/format";
import { availabilityNames, quotaKindHints, quotaKindNames, quotaUnits } from "@/lib/labels";
import { fromInput, toInput } from "@/features/billing/quotas";
import { Pill } from "@/features/clusters/cluster-parts";
import { useSession } from "@/lib/session";
import { ArchivePlanDialog, DeletePlanDialog } from "./plan-dialogs";

interface OfferDraft {
    feature: string;
    name: string;
    availability: Availability;
    price: string;
}

interface QuotaDraft {
    resource: string;
    name: string;
    limit: string;
    kind: string;
    price: string;
}

const quotaKinds = ["hard", "soft", "overage", "rate"];

const amount = (value: number | null | undefined) => (value == null ? "" : String(value).replace(".", ","));

/** B2: the plan's name, price, offer of every paid function, limits and grace period. Saving recalculates its companies. */
export function PlanPage() {
    const { code } = useParams({ from: "/plans/$code" });
    const plans = usePlanList();
    const plan = plans.data?.find((p) => p.code === code);

    return (
        <div className="flex flex-col pb-8">
            <Breadcrumbs items={[{ label: "Тарифы", to: "/plans" }, { label: plan?.name ?? code }]} />
            {plans.isLoading ? (
                <div className="p-6">
                    <Skeleton className="h-64 rounded-xl" />
                </div>
            ) : plan ? (
                <PlanEditor key={JSON.stringify(plan)} plan={plan} />
            ) : (
                <div className="p-6">
                    <ErrorBanner error={plans.error ?? `Тарифа ${code} нет.`} />
                </div>
            )}
        </div>
    );
}

function PlanEditor({ plan }: { plan: PlanDto }) {
    const { managePlans } = useSession();
    const invalidate = useInvalidate();
    // The toast goes here, not into mutate(): the refetch below remounts the editor (its key is the plan), and TanStack
    // Query drops the callbacks of a mutate() whose component is gone.
    const update = usePlanUpdate({
        mutation: {
            onSuccess: (_, { data }) => {
                toast.success(`Тариф «${data.name}» сохранён`);
                return invalidate("/api/plans", "/api/features", "/api/tenants", "/api/overview", "/api/journal");
            },
        },
    });
    const [name, setName] = React.useState(plan.name);
    const [price, setPrice] = React.useState(amount(plan.monthlyPrice));
    const [priceFrom, setPriceFrom] = React.useState(plan.priceFrom);
    const [offers, setOffers] = React.useState<OfferDraft[]>(
        plan.features.map((f) => ({ feature: f.feature, name: f.name, availability: f.availability, price: amount(f.addOnPrice) })),
    );
    const [quotas, setQuotas] = React.useState<QuotaDraft[]>(
        plan.quotas.map((q) => ({ resource: q.resource, name: q.name, limit: toInput(q.resource, q.limit), kind: q.kind, price: amount(q.overagePrice) })),
    );
    const [grace, setGrace] = React.useState(String(plan.graceDays));
    const [dialog, setDialog] = React.useState<"archive" | "delete" | null>(null);
    const close = (open: boolean) => !open && setDialog(null);
    const errors = update.error?.fieldErrors ?? {};
    const monthly = parseNumber(price);
    const graceDays = /^\d{1,2}$/.test(grace.trim()) && Number(grace) <= 90 ? Number(grace) : null;
    const badLimit = (q: QuotaDraft) => q.limit.trim() !== "" && (parseNumber(q.limit) ?? -1) < 0;
    const badOverage = (q: QuotaDraft) => q.limit.trim() !== "" && q.kind === "overage" && (parseNumber(q.price) ?? -1) <= 0;
    const badQuota = quotas.some((q) => badLimit(q) || badOverage(q));
    const badPrice = offers.some((o) => o.availability === "AddOn" && (parseNumber(o.price) ?? -1) <= 0);
    const setQuota = (resource: string, change: Partial<QuotaDraft>) => setQuotas((list) => list.map((q) => (q.resource === resource ? { ...q, ...change } : q)));
    const readOnly = !managePlans;

    const setOffer = (feature: string, change: Partial<OfferDraft>) => setOffers((list) => list.map((o) => (o.feature === feature ? { ...o, ...change } : o)));

    return (
        <>
            <form
                className="flex flex-col"
                onSubmit={(e) => {
                    e.preventDefault();
                    if (monthly === null || graceDays === null) return;
                    update.mutate(
                        {
                            code: plan.code,
                            data: {
                                name: name.trim(),
                                monthlyPrice: monthly,
                                priceFrom,
                                features: offers.map((o) => ({
                                    feature: o.feature,
                                    availability: o.availability,
                                    addOnPrice: o.availability === "AddOn" ? parseNumber(o.price) : null,
                                })),
                                quotas: quotas.map((q) => {
                                    const limit = q.limit.trim() === "" ? null : fromInput(q.resource, parseNumber(q.limit) ?? 0);
                                    return { resource: q.resource, limit, kind: q.kind, overagePrice: limit !== null && q.kind === "overage" ? parseNumber(q.price) : null };
                                }),
                                graceDays,
                            },
                        },
                    );
                }}
            >
                <PageTitle
                    title={
                        <span className="flex items-center gap-3">
                            Тариф «{plan.name}»{plan.archived && <Pill tone="zinc">снят с продажи</Pill>}
                        </span>
                    }
                >
                    <span className="text-[13px] text-muted-foreground">{plan.tenants} арендат.</span>
                    {managePlans && !plan.trial && (
                        <>
                            <Button type="button" variant="outline" onClick={() => setDialog("archive")}>
                                {plan.archived ? "Вернуть в продажу" : "Снять с продажи"}
                            </Button>
                            <Button type="button" variant="outline" className="text-destructive" onClick={() => setDialog("delete")}>
                                Удалить
                            </Button>
                        </>
                    )}
                </PageTitle>
                <div className="flex flex-col gap-6 px-6">
                    <section className="grid max-w-[880px] grid-cols-3 gap-4">
                        <Field label="Название" htmlFor="plan-name" error={errors.name}>
                            <Input id="plan-name" value={name} onChange={(e) => setName(e.target.value)} required maxLength={100} disabled={readOnly} />
                        </Field>
                        <Field label="Код" htmlFor="plan-code" hint="Не меняется">
                            <Input id="plan-code" value={plan.code} disabled className="font-mono" />
                        </Field>
                        <Field label="Цена в месяц, BYN без НДС" htmlFor="plan-price" error={monthly === null ? "Число, например 2490 или 2490,50" : errors.monthlyPrice}>
                            <Input id="plan-price" inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} disabled={readOnly || plan.trial} />
                        </Field>
                        <Label className="col-span-3 flex items-center gap-2 font-normal">
                            <Checkbox checked={priceFrom} onCheckedChange={(v) => setPriceFrom(v === true)} disabled={readOnly || plan.trial} />
                            Цена «от»: итог договаривается с арендатором
                        </Label>
                    </section>
                    <section className="flex flex-col gap-3">
                        <div className="flex flex-col gap-1">
                            <h2 className="text-sm font-semibold">Функции</h2>
                            <p className="text-[13px] text-muted-foreground">Ядро (сделки, договоры, платежи, лица, продукты, НСИ) есть в любом тарифе и здесь не настраивается.</p>
                        </div>
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead>Функция</TableHead>
                                    <TableHead className="w-56">В тарифе</TableHead>
                                    <TableHead className="w-48">Докупка, BYN/мес</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {offers.map((o) => (
                                    <TableRow key={o.feature} className="h-12" data-feature={o.feature}>
                                        <TableCell>
                                            <span className="flex flex-col">
                                                <span className="font-medium">{o.name}</span>
                                                <span className="font-mono text-xs text-muted-foreground">{o.feature}</span>
                                            </span>
                                        </TableCell>
                                        <TableCell>
                                            <NativeSelect
                                                dense
                                                aria-label={`${o.name}: в тарифе`}
                                                value={o.availability}
                                                disabled={readOnly}
                                                onChange={(e) => setOffer(o.feature, { availability: e.target.value as Availability })}
                                            >
                                                {(["Included", "AddOn", "None"] as Availability[]).map((a) => (
                                                    <option key={a} value={a}>
                                                        {availabilityNames[a]}
                                                    </option>
                                                ))}
                                            </NativeSelect>
                                        </TableCell>
                                        <TableCell>
                                            {o.availability === "AddOn" && (
                                                <Input
                                                    aria-label={`${o.name}: цена докупки`}
                                                    inputMode="decimal"
                                                    className="h-8"
                                                    value={o.price}
                                                    disabled={readOnly}
                                                    onChange={(e) => setOffer(o.feature, { price: e.target.value })}
                                                    aria-invalid={(parseNumber(o.price) ?? -1) <= 0}
                                                />
                                            )}
                                        </TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                    </section>
                    <section className="flex flex-col gap-3">
                        <div className="flex flex-col gap-1">
                            <h2 className="text-sm font-semibold">Квоты</h2>
                            <p className="text-[13px] text-muted-foreground">
                                Пустой лимит значит «без ограничения». Хранилище и база в гигабайтах. Перерасход идёт строкой в счёт следующего месяца.
                            </p>
                        </div>
                        <Table>
                            <TableHeader>
                                <TableRow>
                                    <TableHead>Ресурс</TableHead>
                                    <TableHead className="w-40">Лимит</TableHead>
                                    <TableHead className="w-56">Сверх лимита</TableHead>
                                    <TableHead className="w-48">Цена перерасхода, BYN</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {quotas.map((q) => (
                                    <TableRow key={q.resource} className="h-12" data-quota={q.resource}>
                                        <TableCell>
                                            <span className="flex flex-col">
                                                <span className="font-medium">{q.name}</span>
                                                {q.limit.trim() !== "" && <span className="text-xs text-muted-foreground">{quotaKindHints[q.kind]}</span>}
                                            </span>
                                        </TableCell>
                                        <TableCell>
                                            <Input
                                                aria-label={`${q.name}: лимит`}
                                                inputMode="decimal"
                                                className="h-8"
                                                value={q.limit}
                                                placeholder="без лимита"
                                                disabled={readOnly}
                                                aria-invalid={badLimit(q)}
                                                onChange={(e) => setQuota(q.resource, { limit: e.target.value })}
                                            />
                                        </TableCell>
                                        <TableCell>
                                            <NativeSelect
                                                dense
                                                aria-label={`${q.name}: сверх лимита`}
                                                value={q.kind}
                                                disabled={readOnly || q.limit.trim() === ""}
                                                onChange={(e) => setQuota(q.resource, { kind: e.target.value })}
                                            >
                                                {quotaKinds.map((k) => (
                                                    <option key={k} value={k}>
                                                        {quotaKindNames[k]}
                                                    </option>
                                                ))}
                                            </NativeSelect>
                                        </TableCell>
                                        <TableCell>
                                            {q.kind === "overage" && q.limit.trim() !== "" && (
                                                <span className="flex items-center gap-2">
                                                    <Input
                                                        aria-label={`${q.name}: цена перерасхода`}
                                                        inputMode="decimal"
                                                        className="h-8"
                                                        value={q.price}
                                                        disabled={readOnly}
                                                        aria-invalid={badOverage(q)}
                                                        onChange={(e) => setQuota(q.resource, { price: e.target.value })}
                                                    />
                                                    <span className="shrink-0 text-xs text-muted-foreground">за {quotaUnits[q.resource] ?? "ед."}</span>
                                                </span>
                                            )}
                                        </TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                        <Field
                            label="Льготный период, дней"
                            htmlFor="plan-grace"
                            className="max-w-[280px]"
                            hint="После срока оплаты счёта компания работает столько дней, затем приостанавливается."
                            error={graceDays === null ? "От 0 до 90 дней." : errors.graceDays}
                        >
                            <Input id="plan-grace" inputMode="numeric" value={grace} onChange={(e) => setGrace(e.target.value)} disabled={readOnly || plan.trial} />
                        </Field>
                    </section>
                    <ErrorBanner error={update.error} />
                    {readOnly ? (
                        <p className="text-[13px] text-muted-foreground">Менять тарифы могут владелец платформы и финансы.</p>
                    ) : (
                        <div className="flex items-center gap-3">
                            <Button type="submit" pending={update.isPending} disabled={monthly === null || graceDays === null || badPrice || badQuota}>
                                Сохранить тариф
                            </Button>
                            <span className="text-[13px] text-muted-foreground">Функции и лимиты {plan.tenants} арендат. пересчитаются сразу.</span>
                        </div>
                    )}
                </div>
            </form>
            {dialog === "archive" && <ArchivePlanDialog plan={plan} open onOpenChange={close} />}
            {dialog === "delete" && <DeletePlanDialog plan={plan} open onOpenChange={close} />}
        </>
    );
}
