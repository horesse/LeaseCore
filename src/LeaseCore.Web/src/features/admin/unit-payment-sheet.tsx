import * as React from "react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { OrgUnit } from "@/api/types";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Sheet, SheetBody, SheetContent, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { cn } from "@/lib/utils";
import { describeMethod, useUnitPayment, useUnitPaymentMutations, type SaveUnitPayment } from "@/features/payments/api";
import { PaymentMethodsEditor } from "@/features/payments/payment-methods-editor";

const blank: SaveUnitPayment = { recipient: "", recipientUnp: "", purposeTemplate: "Лизинговый платёж по договору {{договор.номер}} от {{договор.дата}}", methods: [] };

/**
 * ORG-16: «Оплата» of a unit (design «Оргструктура: оплата подразделения»). Own methods replace the inherited ones
 * wholesale; «Как у вышестоящего» drops them and the nearest ancestor's apply.
 */
export function UnitPaymentSheet({ unit, onClose }: { unit: OrgUnit | null; onClose: () => void }) {
    const payment = useUnitPayment(unit?.id);
    const { save, inherit } = useUnitPaymentMutations(unit?.id);
    const [own, setOwn] = React.useState(false);
    const [form, setForm] = React.useState<SaveUnitPayment>(blank);
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const data = payment.data;
    const isRoot = unit?.parentId === null;

    React.useEffect(() => {
        if (unit && data && data.unitId === unit.id) {
            setOwn(data.own || isRoot);
            // Switching to own settings starts from what applies now: usually only the account changes.
            setForm({
                recipient: data.recipient ?? "",
                recipientUnp: data.recipientUnp ?? "",
                purposeTemplate: data.purposeTemplate,
                methods: data.methods.map((m) => ({ ...m })),
            });
            save.reset();
            inherit.reset();
        }
    }, [unit, data]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!unit) return;
        if (own) {
            save.mutate(form, { onSuccess: () => (toast.success(`Способы оплаты «${unit.name}» сохранены`), onClose()) });
        } else {
            inherit.mutate(undefined, { onSuccess: (p) => (toast.success(`«${unit.name}» платит как «${p.sourceUnitName ?? "вышестоящее"}»`), onClose()) });
        }
    };

    return (
        <Sheet open={unit !== null} onOpenChange={(open) => !open && onClose()}>
            <SheetContent aria-describedby={undefined} width={640}>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>Оплата · {unit?.name}</SheetTitle>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={payment.error ?? inherit.error ?? save.error} />
                        {!data ? (
                            <Skeleton className="h-60" />
                        ) : (
                            <>
                                <div role="radiogroup" aria-label="Источник способов оплаты" className="grid grid-cols-2 gap-2.5">
                                    {[
                                        { value: true, label: "Свои способы оплаты", hint: "У подразделения свой расчётный счёт" },
                                        {
                                            value: false,
                                            label: "Как у вышестоящего",
                                            hint: isRoot ? "У головной организации нет вышестоящего" : data.own ? "Свои настройки удалятся" : (data.sourceUnitName ?? "Не настроено"),
                                        },
                                    ].map((m) => (
                                        <button
                                            key={m.label}
                                            type="button"
                                            role="radio"
                                            aria-checked={own === m.value}
                                            disabled={!m.value && isRoot}
                                            onClick={() => setOwn(m.value)}
                                            className={cn(
                                                "flex min-h-14 flex-col items-start gap-0.5 rounded-[10px] bg-background px-3.5 py-2.5 text-left disabled:opacity-50",
                                                own === m.value ? "border-2 border-foreground" : "border",
                                            )}
                                        >
                                            <span className="text-sm font-medium">{m.label}</span>
                                            <span className="text-xs text-muted-foreground">{m.hint}</span>
                                        </button>
                                    ))}
                                </div>
                                {own ? (
                                    <>
                                        <p className="text-xs text-muted-foreground">
                                            Свои настройки заменяют унаследованные целиком: так нельзя случайно оставить чужой счёт. Они действуют для договоров подразделения и
                                            дочерних без своих настроек.
                                        </p>
                                        <div className="grid grid-cols-[1fr_160px] gap-3">
                                            <Field label="Получатель" htmlFor="pay-recipient" error={errors.recipient}>
                                                <Input id="pay-recipient" value={form.recipient} onChange={(e) => setForm({ ...form, recipient: e.target.value })} />
                                            </Field>
                                            <Field label="УНП получателя" htmlFor="pay-unp" error={errors.recipientUnp}>
                                                <Input id="pay-unp" className="font-mono" value={form.recipientUnp} onChange={(e) => setForm({ ...form, recipientUnp: e.target.value })} />
                                            </Field>
                                        </div>
                                        <Field
                                            label="Назначение платежа"
                                            htmlFor="pay-purpose"
                                            hint="Теги {{договор.номер}} и {{договор.дата}}. Номер обязателен: по нему платёж находит договор"
                                            error={errors.purposeTemplate}
                                        >
                                            <Input id="pay-purpose" className="font-mono text-[13px]" value={form.purposeTemplate} onChange={(e) => setForm({ ...form, purposeTemplate: e.target.value })} />
                                        </Field>
                                        <div className="flex flex-col gap-2">
                                            <span className="text-sm font-medium">Способы</span>
                                            {errors.methods && (
                                                <p role="alert" className="text-xs text-destructive">
                                                    {errors.methods.join(" ")}
                                                </p>
                                            )}
                                            <PaymentMethodsEditor id="pay" field="methods" value={form.methods} onChange={(methods) => setForm({ ...form, methods })} errors={errors} />
                                        </div>
                                    </>
                                ) : (
                                    <Inherited sourceName={data.own ? null : data.sourceUnitName} methods={data.own ? [] : data.methods.map(describeMethod)} own={data.own} />
                                )}
                            </>
                        )}
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={save.isPending || inherit.isPending} disabled={!data || (!own && !data.own)}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

function Inherited({ sourceName, methods, own }: { sourceName: string | null; methods: string[]; own: boolean }) {
    if (own) {
        return (
            <div className="rounded-md border bg-zinc-50 px-3.5 py-3 text-[13px] text-zinc-700">
                После сохранения свои способы удалятся и будут действовать способы ближайшего вышестоящего подразделения, у которого они настроены.
            </div>
        );
    }

    if (!sourceName) {
        return (
            <div className="rounded-md border border-amber-200 bg-amber-50 px-3.5 py-3 text-[13px] text-amber-900">
                Способы оплаты не настроены ни у одного вышестоящего подразделения: в карточке договора клиенту нечего показать.
            </div>
        );
    }

    return (
        <div className="flex flex-col gap-2 rounded-md border bg-zinc-50 px-3.5 py-3 text-[13px] text-zinc-700">
            <span>
                Сейчас действуют способы <span className="font-medium text-foreground">«{sourceName}»</span>. Изменения там сразу применяются к договорам этого подразделения.
            </span>
            <ul className="flex list-disc flex-col gap-1 pl-5">
                {methods.map((m) => (
                    <li key={m}>{m}</li>
                ))}
            </ul>
        </div>
    );
}
