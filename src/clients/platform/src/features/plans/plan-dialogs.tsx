import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { toast } from "sonner";
import { usePlanArchive, usePlanCreate, usePlanDelete } from "@/api/generated/plans/plans";
import type { PlanDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { NativeSelect } from "@/components/ui/native-select";
import { formatMoney, parseNumber } from "@/lib/format";

/** What a change of the plans refreshes: the plans, their functions, the companies' cards, the overview and the journal. */
function useRefresh() {
    const invalidate = useInvalidate();
    return () => invalidate("/api/plans", "/api/features", "/api/tenants", "/api/overview", "/api/journal");
}

interface DialogProps {
    open: boolean;
    onOpenChange: (open: boolean) => void;
}

/** B3 «Новый тариф»: empty or a copy of another plan's offer and limits; it goes on sale at once. */
export function NewPlanDialog({ plans, open, onOpenChange }: DialogProps & { plans: PlanDto[] }) {
    const refresh = useRefresh();
    const navigate = useNavigate();
    const create = usePlanCreate({ mutation: { onSuccess: refresh } });
    const [code, setCode] = React.useState("");
    const [name, setName] = React.useState("");
    const [price, setPrice] = React.useState("");
    const [priceFrom, setPriceFrom] = React.useState(false);
    const [copyOf, setCopyOf] = React.useState("");
    const errors = create.error?.fieldErrors ?? {};
    const fields = ["code", "name", "monthlyPrice", "priceFrom", "copyOf"];
    const general = create.error && !fields.some((f) => errors[f]) ? create.error : null;
    const monthly = parseNumber(price);
    const badPrice = price.trim() !== "" && (monthly === null || monthly < 0);

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent className="w-[560px]">
                <DialogHeader>
                    <DialogTitle>Новый тариф</DialogTitle>
                    <DialogDescription>Тариф сразу в продаже, последним в списке. Функции и лимиты настраиваются на его странице.</DialogDescription>
                </DialogHeader>
                <form
                    id="plan-form"
                    className="grid grid-cols-2 gap-4"
                    onSubmit={(e) => {
                        e.preventDefault();
                        if (monthly === null || monthly < 0) return;
                        create.mutate(
                            { data: { code: code.trim(), name: name.trim(), monthlyPrice: monthly, priceFrom, copyOf: copyOf || null } },
                            {
                                onSuccess: (plan) => {
                                    toast.success(`Тариф «${plan.name}» создан`);
                                    onOpenChange(false);
                                    void navigate({ to: "/plans/$code", params: { code: plan.code } });
                                },
                            },
                        );
                    }}
                >
                    <Field label="Код" htmlFor="new-plan-code" hint="Латиница, цифры и дефис, например business-plus. Не меняется." error={errors.code}>
                        <Input id="new-plan-code" className="font-mono" value={code} onChange={(e) => setCode(e.target.value)} required maxLength={30} autoFocus />
                    </Field>
                    <Field label="Название" htmlFor="new-plan-name" error={errors.name}>
                        <Input id="new-plan-name" value={name} onChange={(e) => setName(e.target.value)} required maxLength={100} />
                    </Field>
                    <Field
                        label="Цена в месяц, BYN без НДС"
                        htmlFor="new-plan-price"
                        error={badPrice ? "Число, например 2490 или 2490,50" : errors.monthlyPrice}
                    >
                        <Input id="new-plan-price" inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} required aria-invalid={badPrice} />
                    </Field>
                    <Field label="Скопировать из" htmlFor="new-plan-copy" hint="Функции, лимиты и льготный период." error={errors.copyOf}>
                        <NativeSelect id="new-plan-copy" value={copyOf} onChange={(e) => setCopyOf(e.target.value)}>
                            <option value="">пустой</option>
                            {plans
                                .filter((p) => !p.trial)
                                .map((p) => (
                                    <option key={p.code} value={p.code}>
                                        {p.name} · {p.priceFrom ? "от " : ""}
                                        {formatMoney(p.monthlyPrice)} BYN
                                    </option>
                                ))}
                        </NativeSelect>
                    </Field>
                    <Label className="col-span-2 flex items-center gap-2 font-normal">
                        <Checkbox checked={priceFrom} onCheckedChange={(v) => setPriceFrom(v === true)} />
                        Цена «от»: итог договаривается с арендатором
                    </Label>
                    <div className="col-span-2">
                        <ErrorBanner error={general} />
                    </div>
                </form>
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="plan-form" pending={create.isPending} disabled={monthly === null || monthly < 0}>
                        Создать тариф
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** «Снять с продажи» and «Вернуть в продажу»: an archived plan is not offered to new companies, those on it keep it. */
export function ArchivePlanDialog({ plan, open, onOpenChange }: DialogProps & { plan: PlanDto }) {
    const refresh = useRefresh();
    const archived = !plan.archived;
    // Closed before the refresh: the refetched plan remounts the editor (its key is the plan) and would flip the title.
    const archive = usePlanArchive({
        mutation: {
            onSuccess: (p) => {
                toast.success(p.archived ? `Тариф «${p.name}» снят с продажи` : `Тариф «${p.name}» снова в продаже`);
                onOpenChange(false);
                return refresh();
            },
        },
    });

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>{archived ? `Снять тариф «${plan.name}» с продажи?` : `Вернуть тариф «${plan.name}» в продажу?`}</DialogTitle>
                    <DialogDescription>
                        {archived
                            ? `Новым компаниям и при смене тарифа его больше не предложат. ${plan.tenants} арендат. на нём остаются, их функции и цена не меняются.`
                            : "Тариф снова можно выбрать для новой компании и при смене тарифа."}
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={archive.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button
                        pending={archive.isPending}
                        onClick={() => archive.mutate({ code: plan.code, data: { archived } })}
                    >
                        {archived ? "Снять с продажи" : "Вернуть в продажу"}
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}

/** «Удалить»: only a plan no company has ever been on; the platform says why not otherwise. */
export function DeletePlanDialog({ plan, open, onOpenChange }: DialogProps & { plan: PlanDto }) {
    const refresh = useRefresh();
    const navigate = useNavigate();
    // The page shows the plan from the list: leave it first, so the refreshed list does not answer «Тарифа нет».
    const remove = usePlanDelete({
        mutation: {
            onSuccess: async () => {
                toast.success(`Тариф «${plan.name}» удалён`);
                await navigate({ to: "/plans" });
                return refresh();
            },
        },
    });

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Удалить тариф «{plan.name}»?</DialogTitle>
                    <DialogDescription>
                        Удалить можно тариф, на котором не было ни одной компании. Тариф с арендаторами, даже закрытыми, снимают с продажи.
                    </DialogDescription>
                </DialogHeader>
                <ErrorBanner error={remove.error} />
                <DialogFooter>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button variant="destructive" pending={remove.isPending} onClick={() => remove.mutate({ code: plan.code })}>
                        Удалить тариф
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
