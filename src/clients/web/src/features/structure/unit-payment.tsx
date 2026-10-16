import * as React from "react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Box } from "@/components/common/page-header";
import { cn } from "@/lib/utils";
import { formatIban, useUnitPayment, useUnitPaymentMutations, type PaymentMethod, type SaveUnitPayment, type UnitPayment as Payment } from "@/features/payments/api";
import { PaymentMethodsEditor } from "@/features/payments/payment-methods-editor";

const blank: SaveUnitPayment = { recipient: "", recipientUnp: "", purposeTemplate: "Лизинговый платёж по договору {{договор.номер}} от {{договор.дата}}", methods: [] };

const formOf = (data: Payment): SaveUnitPayment => ({
    recipient: data.recipient ?? "",
    recipientUnp: data.recipientUnp ?? "",
    purposeTemplate: data.purposeTemplate,
    methods: data.methods.map((m) => ({ ...m, contractCurrencies: [...m.contractCurrencies] })),
});

/**
 * Design S3, ORG-16: where the clients of the unit pay. Its own details replace the inherited ones wholesale; «Как у …»
 * drops them and the nearest unit above with its own applies. Units below without their own take these.
 */
export function UnitPayment({ unit, canEdit, onOpenUnit }: { unit: OrgUnit; canEdit: boolean; onOpenUnit: (id: number) => void }) {
    const payment = useUnitPayment(unit.id);
    const { save, inherit } = useUnitPaymentMutations(unit.id);
    const [editing, setEditing] = React.useState(false);
    const [own, setOwn] = React.useState(false);
    const [form, setForm] = React.useState<SaveUnitPayment>(blank);
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const data = payment.data;
    const isRoot = unit.parentId === null;

    React.useEffect(() => {
        if (data && data.unitId === unit.id) {
            setOwn(data.own || isRoot);
            setForm(formOf(data));
            save.reset();
            inherit.reset();
        }
    }, [unit.id, data]);
    React.useEffect(() => setEditing(false), [unit.id]);

    if (!data || data.unitId !== unit.id) return payment.error ? <ErrorBanner error={payment.error} /> : <Skeleton className="h-60 max-w-[860px]" />;
    const inheritLabel = !isRoot && !data.own && data.sourceUnitName ? `Как у «${data.sourceUnitName}»` : "Как у вышестоящего";

    const submit = () => {
        const done = () => (setEditing(false), toast.success(`Реквизиты «${unit.name}» сохранены`));
        if (own) save.mutate(form, { onSuccess: done });
        else inherit.mutate(undefined, { onSuccess: done });
    };

    return (
        <div className="flex max-w-[860px] flex-col gap-4">
            <Box className="flex flex-col gap-3 px-[18px] py-4" role="region" aria-label="Куда платят клиенты подразделения">
                <div className="flex items-center justify-between gap-3">
                    <h3 className="text-[15px] font-semibold">Куда платят клиенты подразделения</h3>
                    {canEdit && !editing && (
                        <Button variant="outline" size="sm" onClick={() => setEditing(true)}>
                            Изменить
                        </Button>
                    )}
                </div>
                <div role="radiogroup" aria-label="Чьи реквизиты" className="flex flex-wrap gap-2.5">
                    {[
                        { value: true, label: "Свои реквизиты" },
                        { value: false, label: inheritLabel },
                    ].map((m) => {
                        const on = (editing ? own : data.own || isRoot) === m.value;
                        return (
                            <button
                                key={String(m.value)}
                                type="button"
                                role="radio"
                                aria-checked={on}
                                disabled={!editing || (!m.value && isRoot)}
                                onClick={() => setOwn(m.value)}
                                className={cn(
                                    "inline-flex h-[26px] items-center rounded-full border px-3 text-xs font-medium disabled:cursor-default",
                                    on ? "border-foreground bg-foreground text-background" : "bg-card text-zinc-700 dark:text-zinc-300",
                                    !m.value && isRoot && "opacity-50",
                                )}
                            >
                                {m.label}
                            </button>
                        );
                    })}
                </div>
                <ErrorBanner error={inherit.error ?? (save.error instanceof ApiError && save.error.status === 400 ? null : save.error)} />
                {editing && own ? (
                    <div className="flex flex-col gap-3.5">
                        <div className="grid grid-cols-[1fr_180px] gap-3">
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
                            <span className="text-sm font-medium">Счета и ЕРИП</span>
                            {errors.methods && (
                                <p role="alert" className="text-xs text-destructive">
                                    {errors.methods.join(" ")}
                                </p>
                            )}
                            <PaymentMethodsEditor id="pay" field="methods" value={form.methods} onChange={(methods) => setForm({ ...form, methods })} errors={errors} />
                        </div>
                    </div>
                ) : editing && !own ? (
                    <p className="text-[13px] text-zinc-700 dark:text-zinc-300">
                        {data.own ? "Свои реквизиты удалятся, клиенты будут платить по реквизитам вышестоящего." : "Клиенты платят по реквизитам вышестоящего."}
                    </p>
                ) : data.own || data.sourceUnitId ? (
                    <Details payment={data} />
                ) : (
                    <p className="text-[13px] text-muted-foreground">Реквизиты не заданы ни здесь, ни выше: в договоре клиенту нечего показать.</p>
                )}
                {!editing && !data.own && data.sourceUnitId && data.sourceUnitId !== unit.id && (
                    <p className="text-xs text-muted-foreground">
                        Реквизиты{" "}
                        <button type="button" className="font-medium text-foreground underline-offset-4 hover:underline" onClick={() => onOpenUnit(data.sourceUnitId!)}>
                            «{data.sourceUnitName}»
                        </button>
                        : их изменения сразу действуют и здесь.
                    </p>
                )}
                {editing && (
                    <div className="flex justify-end gap-2 border-t pt-3.5">
                        <Button variant="outline" onClick={() => (setEditing(false), setOwn(data.own || isRoot), setForm(formOf(data)))}>
                            Отмена
                        </Button>
                        <Button pending={save.isPending || inherit.isPending} onClick={submit}>
                            Сохранить
                        </Button>
                    </div>
                )}
            </Box>
            <p className="text-[13px] text-muted-foreground">Отделы без своих реквизитов берут эти. Реквизиты печатаются в договоре и в письмах клиентам.</p>
        </div>
    );
}

function Details({ payment }: { payment: Payment }) {
    const label = (m: PaymentMethod) => (m.kind === "Erip" ? "ЕРИП" : `Счёт ${m.currency}`);
    return (
        <dl className="grid grid-cols-[170px_minmax(0,1fr)] gap-x-3.5 gap-y-2.5 text-[13px]">
            <dt className="text-muted-foreground">Получатель</dt>
            <dd>
                {payment.recipient}
                {payment.recipientUnp && ` · УНП ${payment.recipientUnp}`}
            </dd>
            {payment.methods.map((m, i) => (
                <React.Fragment key={i}>
                    <dt className="text-muted-foreground">{m.title ?? label(m)}</dt>
                    {m.kind === "Erip" ? (
                        <dd>
                            {m.eripPath} · код услуги {m.eripServiceCode}
                        </dd>
                    ) : (
                        <dd className="font-mono text-xs leading-5">
                            {formatIban(m.account)} · {m.bic}
                            <span className="ml-2 font-sans text-muted-foreground">
                                {m.bankName}
                                {m.contractCurrencies.length > 0 && `, для договоров в ${m.contractCurrencies.join(", ")}`}
                            </span>
                        </dd>
                    )}
                </React.Fragment>
            ))}
            <dt className="text-muted-foreground">Назначение платежа</dt>
            <dd className="font-mono text-xs leading-5">{payment.purposeTemplate}</dd>
        </dl>
    );
}
