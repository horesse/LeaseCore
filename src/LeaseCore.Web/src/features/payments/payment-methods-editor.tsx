import { Plus, Trash2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Field } from "@/components/common/field";
import type { PaymentMethod, PaymentMethodKind } from "@/api/generated/model";
import { currencies, emptyMethod } from "./api";

/**
 * ORG-16, PRD-8: a list of ways to pay, one card each. Errors come from the API keyed as «methods[0].account»:
 * <paramref name="field"/> is the list's key in them.
 */
export function PaymentMethodsEditor({
    id,
    field,
    value,
    onChange,
    errors,
    readOnly = false,
}: {
    id: string;
    field: string;
    value: PaymentMethod[];
    onChange: (value: PaymentMethod[]) => void;
    errors: Record<string, string[]>;
    readOnly?: boolean;
}) {
    const set = (i: number, patch: Partial<PaymentMethod>) => onChange(value.map((m, j) => (j === i ? { ...m, ...patch } : m)));
    const add = (kind: PaymentMethodKind) => onChange([...value, emptyMethod(kind)]);
    const error = (i: number, name: string) => errors[`${field}[${i}].${name}`];

    return (
        <div className="flex flex-col gap-3">
            {value.map((m, i) => {
                const at = `${id}-${i}`;
                return (
                    <fieldset key={i} aria-label={`Способ ${i + 1}`} className="flex flex-col gap-3 rounded-[10px] border p-4" disabled={readOnly}>
                        <div className="flex items-center justify-between gap-3">
                            <span className="text-sm font-medium">{m.kind === "Erip" ? "ЕРИП" : "Банковский перевод"}</span>
                            {!readOnly && (
                                <Button variant="ghost" size="icon" className="size-8 text-zinc-600" aria-label={`Удалить способ ${i + 1}`} onClick={() => onChange(value.filter((_, j) => j !== i))}>
                                    <Trash2 />
                                </Button>
                            )}
                        </div>
                        {errors[`${field}[${i}]`] && (
                            <p role="alert" className="text-xs text-destructive">
                                {errors[`${field}[${i}]`].join(" ")}
                            </p>
                        )}
                        {m.kind === "Erip" ? (
                            <div className="grid grid-cols-[1fr_160px] gap-3">
                                <Field label="Путь в дереве ЕРИП" htmlFor={`${at}-path`} error={error(i, "eripPath")}>
                                    <Input id={`${at}-path`} value={m.eripPath ?? ""} placeholder="Финансовые услуги › Лизинг › …" onChange={(e) => set(i, { eripPath: e.target.value })} />
                                </Field>
                                <Field label="Код услуги" htmlFor={`${at}-code`} error={error(i, "eripServiceCode")}>
                                    <Input id={`${at}-code`} className="font-mono" inputMode="numeric" value={m.eripServiceCode ?? ""} onChange={(e) => set(i, { eripServiceCode: e.target.value })} />
                                </Field>
                            </div>
                        ) : (
                            <>
                                <Field label="Счёт (IBAN)" htmlFor={`${at}-account`} error={error(i, "account")}>
                                    <Input id={`${at}-account`} className="font-mono" value={m.account ?? ""} placeholder="BY00 XXXX 3012 0000 0000 0000 0000" onChange={(e) => set(i, { account: e.target.value })} />
                                </Field>
                                <div className="grid grid-cols-[1fr_160px] gap-3">
                                    <Field label="Банк" htmlFor={`${at}-bank`} error={error(i, "bankName")}>
                                        <Input id={`${at}-bank`} value={m.bankName ?? ""} onChange={(e) => set(i, { bankName: e.target.value })} />
                                    </Field>
                                    <Field label="БИК" htmlFor={`${at}-bic`} error={error(i, "bic")}>
                                        <Input id={`${at}-bic`} className="font-mono" value={m.bic ?? ""} onChange={(e) => set(i, { bic: e.target.value })} />
                                    </Field>
                                </div>
                            </>
                        )}
                        <div className="grid grid-cols-[160px_1fr] gap-3">
                            <Field label="Валюта платежа" htmlFor={`${at}-currency`} error={error(i, "currency")}>
                                <NativeSelect id={`${at}-currency`} value={m.currency} disabled={m.kind === "Erip" || readOnly} onChange={(e) => set(i, { currency: e.target.value })}>
                                    {currencies.map((c) => (
                                        <option key={c}>{c}</option>
                                    ))}
                                </NativeSelect>
                            </Field>
                            <Field label="Для договоров в" error={error(i, "contractCurrencies")}>
                                <div className="flex h-9 items-center gap-4">
                                    {currencies.map((c) => (
                                        <label key={c} className="flex items-center gap-2 text-sm">
                                            <Checkbox
                                                aria-label={`Способ ${i + 1}: для договоров в ${c}`}
                                                checked={m.contractCurrencies.includes(c)}
                                                disabled={readOnly}
                                                onCheckedChange={(on) =>
                                                    set(i, { contractCurrencies: on ? currencies.filter((x) => x === c || m.contractCurrencies.includes(x)) : m.contractCurrencies.filter((x) => x !== c) })
                                                }
                                            />
                                            {c}
                                        </label>
                                    ))}
                                </div>
                            </Field>
                        </div>
                        <Field label="Название для клиента" htmlFor={`${at}-title`} hint="Необязательно, например «Субсидия по госпрограмме»" error={error(i, "title")}>
                            <Input id={`${at}-title`} value={m.title ?? ""} onChange={(e) => set(i, { title: e.target.value })} />
                        </Field>
                    </fieldset>
                );
            })}
            {!readOnly && (
                <div className="flex gap-2">
                    <Button variant="outline" size="sm" onClick={() => add("Erip")}>
                        <Plus />
                        ЕРИП
                    </Button>
                    <Button variant="outline" size="sm" onClick={() => add("BankTransfer")}>
                        <Plus />
                        Банковский перевод
                    </Button>
                </div>
            )}
        </div>
    );
}
