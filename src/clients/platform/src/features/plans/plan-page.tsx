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
import { availabilityNames } from "@/lib/labels";
import { useSession } from "@/lib/session";

interface OfferDraft {
    feature: string;
    name: string;
    availability: Availability;
    price: string;
}

const amount = (value: number | null | undefined) => (value == null ? "" : String(value).replace(".", ","));

/** B2: the plan's name, price and offer of every paid function. Saving recalculates the functions of its companies. */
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
    const errors = update.error?.fieldErrors ?? {};
    const monthly = parseNumber(price);
    const badPrice = offers.some((o) => o.availability === "AddOn" && (parseNumber(o.price) ?? -1) <= 0);
    const readOnly = !managePlans;

    const setOffer = (feature: string, change: Partial<OfferDraft>) => setOffers((list) => list.map((o) => (o.feature === feature ? { ...o, ...change } : o)));

    return (
        <form
            className="flex flex-col"
            onSubmit={(e) => {
                e.preventDefault();
                if (monthly === null) return;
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
                        },
                    },
                );
            }}
        >
            <PageTitle title={`Тариф «${plan.name}»`}>
                <span className="text-[13px] text-muted-foreground">{plan.tenants} арендат.</span>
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
                <ErrorBanner error={update.error} />
                {readOnly ? (
                    <p className="text-[13px] text-muted-foreground">Менять тарифы могут владелец платформы и финансы.</p>
                ) : (
                    <div className="flex items-center gap-3">
                        <Button type="submit" pending={update.isPending} disabled={monthly === null || badPrice}>
                            Сохранить тариф
                        </Button>
                        <span className="text-[13px] text-muted-foreground">Функции {plan.tenants} арендат. пересчитаются сразу.</span>
                    </div>
                )}
            </div>
        </form>
    );
}
