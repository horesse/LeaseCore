import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { useExchangeRateList } from "@/api/generated/exchange-rates/exchange-rates";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { formatDate, today } from "@/lib/format";
import { rate4, useEntries, useRateMutations } from "./api";

/**
 * Design R1RateModal «Ввести курс вручную»: for a currency the National Bank does not publish, or to correct one. A rate
 * the bank already gave for the date is shown: the manual one replaces it in calculations from that date, both stay in
 * the history of the rate.
 */
export function RateModal({ open, onClose }: { open: boolean; onClose: () => void }) {
    const toast = useToast();
    const empty = { currency: "USD", date: today(), scale: 1 as number | null, rate: null as number | null, note: "" };
    const [form, setForm] = React.useState(empty);
    const currencies = useEntries(open ? "currencies" : undefined, today());
    const { set } = useRateMutations();
    const existing = useExchangeRateList({ currency: form.currency, from: form.date, to: form.date }, { query: { enabled: open && !!form.date } }).data?.items[0];
    const previous = useExchangeRateList({ currency: form.currency, to: form.date }, { query: { enabled: open && !!form.date } }).data?.items[0];
    const errors = set.error instanceof ApiError ? set.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm(empty);
            set.reset();
        }
    }, [open]);

    // The units follow the currency's last rate: 100 for the rouble, 1 for the euro.
    React.useEffect(() => {
        if (previous) setForm((f) => ({ ...f, scale: previous.scale }));
    }, [previous?.currencyCode, previous?.scale]);

    const submit = () => {
        if (form.rate === null || form.scale === null) return;
        set.mutate(
            { data: { currencyCode: form.currency, date: form.date, rate: form.rate, scale: form.scale, note: form.note || null } },
            {
                onSuccess: (r) => {
                    toast.success(`Курс ${r.currencyCode} с ${formatDate(r.date)} сохранён`);
                    onClose();
                },
            },
        );
    };

    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title="Ввести курс вручную"
            description="Для валют, которых нет у НБ РБ, или для исправления"
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={set.isPending} disabled={form.rate === null || form.scale === null || !form.date}>
                        Сохранить курс
                    </Button>
                </>
            }
        >
            <ErrorBanner error={set.error instanceof ApiError && [400, 422].includes(set.error.status) && Object.keys(errors).length > 0 ? null : set.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Валюта" htmlFor="rate-currency" error={errors.currencyCode}>
                    <SelectField id="rate-currency" value={form.currency} onChange={(selection) => setForm({ ...form, currency: selection })}>
                        {(currencies.data ?? [])
                            .filter((c) => c.code !== "BYN")
                            .map((c) => (
                                <option key={c.id} value={c.code}>
                                    {c.code} · {c.name}
                                </option>
                            ))}
                        {!currencies.data && <option value={form.currency}>{form.currency}</option>}
                    </SelectField>
                </Field>
                <Field label="Действует с" htmlFor="rate-date" error={errors.date}>
                    <DateInput id="rate-date" value={form.date} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                </Field>
                <Field label="За единиц" htmlFor="rate-scale" error={errors.scale}>
                    <NumberInput id="rate-scale" className="text-left" value={form.scale} onValueChange={(v) => setForm({ ...form, scale: v })} />
                </Field>
                <Field label="Курс, BYN" htmlFor="rate-value" error={errors.rate}>
                    <NumberInput id="rate-value" className="text-left" value={form.rate} onValueChange={(v) => setForm({ ...form, rate: v })} autoFocus />
                </Field>
            </div>
            {existing && (
                <div role="note" className="border border-amber-200 bg-amber-50 px-3.5 py-3 text-[13px] leading-[1.45] text-amber-900">
                    {existing.source === "Nbrb"
                        ? `На ${formatDate(existing.date)} уже есть курс НБ РБ ${rate4(existing.rate)}. Ручной курс заменит его в расчётах с этой даты, оба останутся в истории.`
                        : `На ${formatDate(existing.date)} уже введён курс ${rate4(existing.rate)}${existing.enteredBy ? ` (${existing.enteredBy})` : ""}. Новый заменит его, прежний останется в истории.`}
                </div>
            )}
            <Field label="Основание" htmlFor="rate-note" error={errors.note}>
                <Input id="rate-note" placeholder="Например: письмо банка, курс по договору" value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} />
            </Field>
        </EditDrawer>
    );
}
