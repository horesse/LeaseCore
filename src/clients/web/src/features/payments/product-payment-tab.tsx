import * as React from "react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { useProductPaymentGet } from "@/api/generated/products/products";
import type { PaymentUse, ProductPaymentRules } from "@/api/generated/model";
import { useContracts } from "@/features/contracts/api";
import { cn } from "@/lib/utils";
import { describeMethod, exclusionLabels, useContractPayment, useLabels, useProductPaymentMutation } from "./api";
import { HowToPay } from "./how-to-pay";
import { PaymentMethodsEditor } from "./payment-methods-editor";

const uses: PaymentUse[] = ["Erip", "Transfer", "ConvertedTransfer"];

/**
 * PRD-8: Product → «Оплата» (design «Продукт: способы оплаты»). Where to pay is set by the contract's unit (ORG-16);
 * the product only supplements: turns a use off, adds its own account, and decides on other currencies. Not per version.
 */
export function ProductPaymentTab({ productId, canEdit }: { productId: number; canEdit: boolean }) {
    const toast = useToast();
    const saved = useProductPaymentGet(productId);
    const save = useProductPaymentMutation(productId);
    const [value, setValue] = React.useState<ProductPaymentRules | null>(null);
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};

    React.useEffect(() => {
        if (saved.data) setValue(structuredClone(saved.data));
    }, [saved.data]);

    if (saved.isLoading || !value) return saved.error ? <ErrorBanner error={saved.error} /> : <Skeleton className="h-60" />;
    const dirty = JSON.stringify(value) !== JSON.stringify(saved.data);
    const readOnly = !canEdit;

    return (
        <div className="flex items-start gap-6">
            <div className="flex min-w-0 grow flex-col gap-5">
                <p className="text-[13px] text-muted-foreground">
                    Куда платить, задаёт подразделение договора в «Оргструктуре»: свои способы или унаследованные от вышестоящего. Продукт только дополняет: может не
                    использовать какой-то способ и добавить свой счёт, например для госпрограммы. Настройка общая для всех версий продукта.
                </p>
                <ErrorBanner error={save.error} />
                <section className="flex flex-col gap-2.5">
                    <h2 className="text-[15px] font-semibold">Способы подразделения</h2>
                    <div className="overflow-hidden border bg-card">
                        {uses.map((u, i) => {
                            const on = !value.disabledUses.includes(u);
                            return (
                                <label key={u} className={cn("flex min-h-14 items-center gap-3 px-3.5 py-2.5 text-[13px]", i > 0 && "border-t border-zinc-100")}>
                                    <Checkbox
                                        aria-label={useLabels[u].name}
                                        checked={on}
                                        disabled={readOnly}
                                        onCheckedChange={(checked) =>
                                            setValue({ ...value, disabledUses: checked ? value.disabledUses.filter((x) => x !== u) : [...value.disabledUses, u] })
                                        }
                                    />
                                    <span className="flex grow flex-col gap-0.5">
                                        <span className="font-medium">{useLabels[u].name}</span>
                                        <span className="text-xs text-muted-foreground">{useLabels[u].hint}</span>
                                    </span>
                                    <span className="text-xs text-muted-foreground">{on ? "используется" : "не используется в продукте"}</span>
                                </label>
                            );
                        })}
                    </div>
                </section>
                <section className="flex flex-col gap-2.5">
                    <h2 className="text-[15px] font-semibold">Дополнительно для продукта</h2>
                    <span className="text-xs text-muted-foreground">Эти способы действуют для договоров продукта во всех подразделениях.</span>
                    <PaymentMethodsEditor id="extra" field="extras" value={value.extras} onChange={(extras) => setValue({ ...value, extras })} errors={errors} readOnly={readOnly} />
                </section>
                <section role="radiogroup" aria-label="Платёж не в валюте договора" className="flex flex-col gap-2.5 border bg-card p-4 text-[13px]">
                    <h2 className="text-[15px] font-semibold">Платёж не в валюте договора</h2>
                    {(
                        [
                            ["Convert", "Принимать и пересчитывать по курсу НБ РБ на день поступления"],
                            ["ContractCurrencyOnly", "Принимать только в валюте договора, остальное — в неопознанные"],
                        ] as const
                    ).map(([rule, label]) => (
                        <label key={rule} className="flex items-center gap-2">
                            <input
                                type="radio"
                                name="foreign-currency"
                                className="size-4"
                                checked={value.foreignCurrency === rule}
                                disabled={readOnly}
                                onChange={() => setValue({ ...value, foreignCurrency: rule })}
                            />
                            {label}
                        </label>
                    ))}
                    <span className="text-xs text-muted-foreground">
                        Во втором случае такой платёж не разносится сам, бухгалтер привязывает его вручную. Способы в другой валюте клиенту не показываются.
                    </span>
                </section>
                {canEdit && (
                    <div className="flex gap-2">
                        <Button pending={save.isPending} disabled={!dirty} onClick={() => save.mutate({ id: productId, data: value }, { onSuccess: () => toast.success("Способы оплаты продукта сохранены") })}>
                            Сохранить
                        </Button>
                        {dirty && (
                            <Button variant="outline" onClick={() => setValue(structuredClone(saved.data!))}>
                                Отменить изменения
                            </Button>
                        )}
                    </div>
                )}
            </div>
            <ContractCheck productId={productId} dirty={dirty} />
        </div>
    );
}

/** «Проверка на договоре»: what a contract of the product offers with the saved settings, and why the rest is not offered. */
function ContractCheck({ productId, dirty }: { productId: number; dirty: boolean }) {
    const contracts = useContracts({ product: productId });
    const [contractId, setContractId] = React.useState<number | undefined>(undefined);
    const items = contracts.data?.items ?? [];
    const chosen = items.find((contract) => contract.id === contractId)?.id ?? items[0]?.id;
    const payment = useContractPayment(chosen);

    return (
        <aside className="flex w-[340px] shrink-0 flex-col gap-3">
            <h2 className="text-[15px] font-semibold">Проверка на договоре</h2>
            {contracts.isLoading ? (
                <Skeleton className="h-10" />
            ) : contracts.error ? (
                <ErrorBanner error={contracts.error} />
            ) : items.length === 0 ? (
                <span className="text-[13px] text-muted-foreground">Договоров по продукту пока нет: проверить не на чем.</span>
            ) : (
                <>
                    <Field label="Договор" htmlFor="check-contract" hint={dirty ? "По сохранённым настройкам: сохраните изменения, чтобы их проверить" : undefined}>
                        <SelectField id="check-contract" value={chosen} onChange={(selection) => setContractId(Number(selection))}>
                            {items.map((c) => (
                                <option key={c.id} value={c.id}>
                                    {c.number} · {c.clientName} · {c.currency}
                                </option>
                            ))}
                        </SelectField>
                    </Field>
                    <ErrorBanner error={payment.error} />
                    {payment.data && (
                        <>
                            <ol aria-label="Способы на договоре" className="flex list-decimal flex-col gap-1 border bg-zinc-50 py-3 pr-3 pl-8 text-[13px] text-zinc-700">
                                {payment.data.methods.length === 0 && <li className="list-none">Ни подразделение, ни продукт способов не задали.</li>}
                                {payment.data.methods.map((m, i) => (
                                    <li key={i} className={cn(m.excluded && "text-muted-foreground")}>
                                        <span className={cn(m.excluded && "line-through decoration-zinc-400")}>
                                            {describeMethod(m.method)}, в {m.method.currency} — {m.origin === "Product" ? "от продукта" : `от «${payment.data.sourceUnitName}»`}
                                        </span>
                                        {m.excluded && <span className="ml-1">({exclusionLabels[m.excluded]})</span>}
                                    </li>
                                ))}
                            </ol>
                            <span className="text-[13px] font-medium">Так увидит клиент</span>
                            <HowToPay payment={payment.data} className="" />
                        </>
                    )}
                </>
            )}
        </aside>
    );
}
