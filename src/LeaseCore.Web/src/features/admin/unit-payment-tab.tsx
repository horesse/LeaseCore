import * as React from "react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { OrgUnitDto as OrgUnit } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { cn } from "@/lib/utils";
import { formatIban, useUnitPayment, useUnitPaymentMutations, type PaymentMethod, type SaveUnitPayment, type UnitPayment } from "@/features/payments/api";
import { PaymentMethodsEditor } from "@/features/payments/payment-methods-editor";

const blank: SaveUnitPayment = { recipient: "", recipientUnp: "", purposeTemplate: "Лизинговый платёж по договору {{договор.номер}} от {{договор.дата}}", methods: [] };

const formOf = (data: UnitPayment): SaveUnitPayment => ({
    recipient: data.recipient ?? "",
    recipientUnp: data.recipientUnp ?? "",
    purposeTemplate: data.purposeTemplate,
    methods: data.methods.map((m) => ({ ...m, contractCurrencies: [...m.contractCurrencies] })),
});

/**
 * ORG-16: the unit's «Оплата» tab (design «Оргструктура · Оплата подразделения»). Own methods replace the inherited
 * ones wholesale; «Как у вышестоящего» drops them and the nearest ancestor's apply. Read-only without ReferenceAdmin.
 */
export function UnitPaymentTab({ unit, canEdit, onOpenUnit }: { unit: OrgUnit; canEdit: boolean; onOpenUnit: (id: number) => void }) {
    const payment = useUnitPayment(unit.id);
    const { save, inherit } = useUnitPaymentMutations(unit.id);
    const [own, setOwn] = React.useState(false);
    const [form, setForm] = React.useState<SaveUnitPayment>(blank);
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const data = payment.data;
    const isRoot = unit.parentId === null;

    React.useEffect(() => {
        if (data && data.unitId === unit.id) {
            setOwn(data.own || isRoot);
            // Switching to own settings starts from what applies now: usually only the account changes.
            setForm(formOf(data));
            save.reset();
            inherit.reset();
        }
    }, [unit.id, data]);

    if (!data || data.unitId !== unit.id) return payment.error ? <ErrorBanner error={payment.error} /> : <Skeleton className="h-60" />;
    const dirty = own !== data.own || (own && JSON.stringify(form) !== JSON.stringify(formOf(data)));

    const submit = () => {
        if (own) save.mutate(form, { onSuccess: () => toast.success(`Способы оплаты «${unit.name}» сохранены`) });
        else inherit.mutate(undefined, { onSuccess: (p) => toast.success(`«${unit.name}» платит как «${p.sourceUnitName ?? "вышестоящее"}»`) });
    };

    return (
        <div className="flex max-w-[880px] flex-col gap-4">
            <ErrorBanner error={inherit.error ?? save.error} />
            <div role="radiogroup" aria-label="Источник способов оплаты" className="grid grid-cols-2 gap-2.5">
                {[
                    { value: true, label: "Свои способы оплаты", hint: "У подразделения свой расчётный счёт" },
                    { value: false, label: "Как у вышестоящего", hint: isRoot ? "У головной организации нет вышестоящего" : data.own ? "Свои настройки удалятся" : (data.sourceUnitName ?? "Не настроено") },
                ].map((m) => (
                    <button
                        key={m.label}
                        type="button"
                        role="radio"
                        aria-checked={own === m.value}
                        disabled={!canEdit || (!m.value && isRoot)}
                        onClick={() => setOwn(m.value)}
                        className={cn(
                            "flex min-h-14 flex-col items-start gap-0.5 rounded-[10px] bg-background px-3.5 py-2.5 text-left disabled:cursor-default",
                            own === m.value ? "border-2 border-foreground" : "border",
                            !m.value && isRoot && "opacity-50",
                        )}
                    >
                        <span className="text-sm font-medium">{m.label}</span>
                        <span className="text-xs text-muted-foreground">{m.hint}</span>
                    </button>
                ))}
            </div>
            {!own && !data.own && (
                <div className="rounded-md border bg-zinc-50 px-3.5 py-3 text-[13px] text-zinc-700">
                    {data.sourceUnitId ? (
                        <>
                            Сейчас действуют способы{" "}
                            <button type="button" className="font-medium text-foreground underline-offset-4 hover:underline" onClick={() => onOpenUnit(data.sourceUnitId!)}>
                                «{data.sourceUnitName}»
                            </button>
                            . Изменения там сразу применяются к договорам «{unit.name}» и его дочерних подразделений без своих настроек.
                        </>
                    ) : (
                        "Способы оплаты не настроены ни у одного вышестоящего подразделения: в карточке договора клиенту нечего показать."
                    )}
                </div>
            )}
            {own && canEdit ? (
                <>
                    <p className="text-xs text-muted-foreground">Свои настройки заменяют унаследованные целиком: так нельзя случайно оставить чужой счёт.</p>
                    <div className="grid grid-cols-[1fr_180px] gap-3">
                        <Field label="Получатель" htmlFor="pay-recipient" error={errors.recipient}>
                            <Input id="pay-recipient" value={form.recipient} onChange={(e) => setForm({ ...form, recipient: e.target.value })} />
                        </Field>
                        <Field label="УНП получателя" htmlFor="pay-unp" error={errors.recipientUnp}>
                            <Input id="pay-unp" className="font-mono" value={form.recipientUnp} onChange={(e) => setForm({ ...form, recipientUnp: e.target.value })} />
                        </Field>
                    </div>
                    <Field label="Назначение платежа" htmlFor="pay-purpose" hint="Теги {{договор.номер}} и {{договор.дата}}. Номер обязателен: по нему платёж находит договор" error={errors.purposeTemplate}>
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
                (own || data.sourceUnitId) && <MethodsTable methods={data.methods} from={data.sourceUnitName ?? unit.name} recipient={data.recipient} purpose={data.purposeTemplate} />
            )}
            {canEdit && (
                <div className="flex gap-2">
                    <Button pending={save.isPending || inherit.isPending} disabled={!dirty} onClick={submit}>
                        Сохранить
                    </Button>
                    {dirty && (
                        <Button variant="outline" onClick={() => (setOwn(data.own || isRoot), setForm(formOf(data)))}>
                            Отменить изменения
                        </Button>
                    )}
                </div>
            )}
        </div>
    );
}

function MethodsTable({ methods, from, recipient, purpose }: { methods: PaymentMethod[]; from: string; recipient: string | null; purpose: string }) {
    return (
        <div className="flex flex-col gap-2">
            <Table aria-label="Способы оплаты">
                <TableHeader>
                    <TableRow>
                        <TableHead className="w-44">Способ</TableHead>
                        <TableHead>Куда платить</TableHead>
                        <TableHead className="w-32">Валюта платежа</TableHead>
                        <TableHead className="w-40">Для договоров в</TableHead>
                        <TableHead className="w-44">Откуда</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {methods.map((m, i) => (
                        <TableRow key={i}>
                            <TableCell className="font-medium">{m.title ?? (m.kind === "Erip" ? "ЕРИП" : "Банковский перевод")}</TableCell>
                            <TableCell>
                                {m.kind === "Erip" ? (
                                    <span className="flex flex-col">
                                        <span>{m.eripPath}</span>
                                        <span className="text-xs text-muted-foreground">код услуги {m.eripServiceCode}</span>
                                    </span>
                                ) : (
                                    <span className="flex flex-col">
                                        <span className="font-mono text-xs">{formatIban(m.account)}</span>
                                        <span className="text-xs text-muted-foreground">
                                            {m.bankName}, БИК {m.bic}
                                        </span>
                                    </span>
                                )}
                            </TableCell>
                            <TableCell>{m.currency}</TableCell>
                            <TableCell className="text-zinc-700">{m.contractCurrencies.join(", ")}</TableCell>
                            <TableCell className="text-muted-foreground">{from}</TableCell>
                        </TableRow>
                    ))}
                </TableBody>
            </Table>
            <p className="text-xs text-muted-foreground">
                Получатель: {recipient}. Назначение: <span className="font-mono">{purpose}</span>
            </p>
        </div>
    );
}
