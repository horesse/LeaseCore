import type { ApplicationDocument, LeasebackBasis, LeasebackDetails, LeasebackValuation, PledgedAsset } from "@/api/generated/model";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { SectionPanel } from "@/components/common/page-header";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import type { FormValue } from "@/components/schema-form/schema-form";
import { formatMoney } from "@/lib/format";
import { useEntries } from "@/features/reference/api";

type Props = { value: FormValue; onChange: (value: FormValue) => void; disabled: boolean; errors?: Record<string, string[]> | null;
    date: string; allowLeaseback: boolean; allowCollateral: boolean };
export function SecurityFields({ value, onChange, disabled, errors, date, allowLeaseback, allowCollateral }: Props) {
    const document = value as ApplicationDocument;
    const leaseback = document.leaseback;
    const collateral = document.collateral ?? [];
    const items = document.items ?? [];
    const files = document.files ?? [];
    const currencies = useEntries(allowCollateral ? "currencies" : undefined, date).data ?? [];
    const setLeaseback = (data: LeasebackDetails | null) => onChange({ ...value, leaseback: data ?? undefined });
    const setCollateral = (data: PledgedAsset[]) => onChange({ ...value, collateral: data });
    const updateCollateral = (index: number, patch: Partial<PledgedAsset>) =>
        setCollateral(collateral.map((entry, i) => i === index ? { ...entry, ...patch } : entry));
    const updateValuation = (index: number, patch: Partial<LeasebackValuation>) => {
        if (!leaseback) return;
        const existing = leaseback.valuations?.find((entry) => entry.itemIndex === index) ?? emptyValuation(index);
        const next = { ...existing, ...patch };
        const valuations = [...(leaseback.valuations ?? []).filter((entry) => entry.itemIndex !== index), next].sort((a, b) => a.itemIndex - b.itemIndex);
        const basis = next.basis === "BookValue" ? next.bookValue
            : next.basis === "MarketDiscount" && next.marketValue != null && next.marketPercent != null ? next.marketValue * next.marketPercent / 100 : null;
        const updatedItems = basis == null ? items : items.map((item, i) => i === index ? { ...item, cost: Math.round(basis * 100) / 100 } : item);
        onChange({ ...value, items: updatedItems, leaseback: { ...leaseback, valuations } });
    };
    const file = (id: string, value: number | null | undefined, onSelect: (id: number | null) => void) =>
        <SelectField id={id} disabled={disabled} value={value ?? ""} onChange={(selected) => onSelect(selected ? Number(selected) : null)}>
            <option value="">Выберите файл</option>
            {files.map((entry) => <option key={entry.fileId} value={entry.fileId}>{entry.name ?? entry.fileId}</option>)}
        </SelectField>;
    if (disabled && !leaseback && collateral.length === 0) return null;
    return <>
        {allowLeaseback && (!disabled || leaseback) && <SectionPanel title="Возвратный лизинг" id="section-leaseback">
            <label className="flex items-center gap-2"><Checkbox disabled={disabled} checked={!!leaseback} onCheckedChange={(checked) => {
                if (!checked) return setLeaseback(null);
                onChange({ ...value, items: items.map((item) => ({ ...item, supplierId: undefined })),
                    leaseback: { valuations: [], ownershipFileId: null, encumbranceFileId: null, approvalRequired: false, approvalFileId: null } });
            }} />Клиент продаёт имущество и берёт его в лизинг</label>
            {leaseback && <>
                <div className="grid gap-3 lg:grid-cols-2">
                    <Field label="Подтверждение права собственности" htmlFor="leaseback-ownershipFileId" error={errors?.["leaseback.ownershipFileId"]}>
                        {file("leaseback-ownershipFileId", leaseback.ownershipFileId, (ownershipFileId) => setLeaseback({ ...leaseback, ownershipFileId }))}
                    </Field>
                    <Field label="Подтверждение отсутствия обременения" htmlFor="leaseback-encumbranceFileId" error={errors?.["leaseback.encumbranceFileId"]}>
                        {file("leaseback-encumbranceFileId", leaseback.encumbranceFileId, (encumbranceFileId) => setLeaseback({ ...leaseback, encumbranceFileId }))}
                    </Field>
                    <label className="flex items-center gap-2"><Checkbox disabled={disabled} checked={leaseback.approvalRequired}
                        onCheckedChange={(approvalRequired) => setLeaseback({ ...leaseback, approvalRequired })} />Требуется решение о согласии на продажу</label>
                    {leaseback.approvalRequired && <Field label="Решение о согласии на продажу" htmlFor="leaseback-approvalFileId"
                        error={errors?.["leaseback.approvalFileId"]}>{file("leaseback-approvalFileId", leaseback.approvalFileId,
                            (approvalFileId) => setLeaseback({ ...leaseback, approvalFileId }))}</Field>}
                </div>
                <Field label="Имущество и оценка" error={errors?.["leaseback.valuations"]}>
                    {items.length === 0 && <p className="text-sm text-muted-foreground">Добавьте предмет в заявлении.</p>}
                    {items.map((item, index) => {
                        const valuation = leaseback.valuations?.find((entry) => entry.itemIndex === index) ?? emptyValuation(index);
                        const prefix = `leaseback-valuation-${index}`;
                        const currency = item.purchaseCurrency ?? document.terms?.currency;
                        return <fieldset key={index} className="mb-2 grid gap-3 border p-3 lg:grid-cols-2">
                            <legend className="px-1 font-medium">Предмет № {index + 1}{item.cost != null && ` · ${formatMoney(item.cost)} ${item.purchaseCurrency ?? document.terms?.currency ?? ""}`}</legend>
                            <Field label="Инвентарный номер" htmlFor={`${prefix}-number`}><Input id={`${prefix}-number`} disabled={disabled} maxLength={150}
                                value={valuation.inventoryNumber ?? ""} onChange={(e) => updateValuation(index, { inventoryNumber: e.target.value })} /></Field>
                            <Field label="Оценщик" htmlFor={`${prefix}-valuer`}><Input id={`${prefix}-valuer`} disabled={disabled} maxLength={300}
                                value={valuation.valuer ?? ""} onChange={(e) => updateValuation(index, { valuer: e.target.value })} /></Field>
                            <Field label={currency ? `Остаточная стоимость у клиента, ${currency}` : "Остаточная стоимость у клиента"} htmlFor={`${prefix}-book`}><NumberInput id={`${prefix}-book`} disabled={disabled || !currency}
                                value={valuation.bookValue} onValueChange={(bookValue) => updateValuation(index, { bookValue })} /></Field>
                            <Field label={currency ? `Рыночная оценка, ${currency}` : "Рыночная оценка"} htmlFor={`${prefix}-market`}><NumberInput id={`${prefix}-market`} disabled={disabled || !currency}
                                value={valuation.marketValue} onValueChange={(marketValue) => updateValuation(index, { marketValue })} /></Field>
                            <Field label="Дата оценки" htmlFor={`${prefix}-date`}><DateInput id={`${prefix}-date`} disabled={disabled}
                                value={valuation.valuedOn} onValueChange={(valuedOn) => updateValuation(index, { valuedOn })} /></Field>
                            <Field label="База финансирования" htmlFor={`${prefix}-basis`}><SelectField id={`${prefix}-basis`} disabled={disabled}
                                value={valuation.basis} onChange={(basis) => updateValuation(index, { basis: basis as LeasebackBasis })}>
                                <option value="BookValue">Остаточная стоимость</option>
                                <option value="MarketDiscount">Доля рыночной оценки</option>
                                <option value="AgreedPrice">Согласованная стоимость предмета</option>
                            </SelectField></Field>
                            {valuation.basis === "MarketDiscount" && <Field label="Доля оценки, %" htmlFor={`${prefix}-percent`}><NumberInput id={`${prefix}-percent`}
                                disabled={disabled} value={valuation.marketPercent} onValueChange={(marketPercent) => updateValuation(index, { marketPercent })} /></Field>}
                        </fieldset>;
                    })}
                    {!disabled && leaseback.valuations?.some((entry) => entry.itemIndex >= items.length) && <Button variant="outline" size="sm"
                        onClick={() => setLeaseback({ ...leaseback, valuations: leaseback.valuations?.filter((entry) => entry.itemIndex < items.length) ?? [] })}>
                        Удалить оценки удалённых предметов
                    </Button>}
                </Field>
            </>}
        </SectionPanel>}
        {allowCollateral && (!disabled || collateral.length > 0) && <SectionPanel title="Залоги" id="section-collateral"
            action={!disabled && <Button size="sm" variant="outline" onClick={() => setCollateral([...collateral,
                { name: "", value: null, identifier: null, currency: document.terms?.currency ?? null, documentFileId: null }])}>Добавить залог</Button>}>
            {errors?.collateral && <p role="alert" className="text-red-700">{errors.collateral.join(" ")}</p>}
            {collateral.length === 0 && <p className="text-sm text-muted-foreground">Залогов нет. Поручители указываются в разделе участников.</p>}
            {collateral.map((entry, i) => <fieldset key={i} className="grid gap-3 border p-3 lg:grid-cols-2">
                <legend className="px-1 font-medium">Залог № {i + 1}</legend>
                <Field label="Наименование" htmlFor={`pledge-${i}-name`}><Input id={`pledge-${i}-name`} disabled={disabled} value={entry.name}
                    maxLength={300} onChange={(e) => updateCollateral(i, { name: e.target.value })} /></Field>
                <Field label="Инвентарный или регистрационный номер" htmlFor={`pledge-${i}-id`}><Input id={`pledge-${i}-id`} disabled={disabled}
                    value={entry.identifier ?? ""} maxLength={150} onChange={(e) => updateCollateral(i, { identifier: e.target.value })} /></Field>
                <Field label="Валюта оценки" htmlFor={`pledge-${i}-currency`}><SelectField id={`pledge-${i}-currency`} disabled={disabled}
                    value={entry.currency ?? ""} onChange={(currency) => updateCollateral(i, { currency: currency || null })}>
                    <option value="">Выберите</option>
                    {entry.currency && !currencies.some((c) => c.code === entry.currency) && <option value={entry.currency}>{entry.currency}</option>}
                    {currencies.map((currency) => <option key={currency.code} value={currency.code}>{currency.code}</option>)}
                </SelectField></Field>
                <Field label="Оценочная стоимость" htmlFor={`pledge-${i}-amount`}><NumberInput id={`pledge-${i}-amount`} disabled={disabled || !entry.currency}
                    value={entry.value} onValueChange={(value) => updateCollateral(i, { value })} /></Field>
                <Field label="Документ залога" htmlFor={`pledge-${i}-file`}>{file(`pledge-${i}-file`, entry.documentFileId,
                    (documentFileId) => updateCollateral(i, { documentFileId }))}</Field>
                {!disabled && <Button variant="outline" size="sm" className="self-end justify-self-end"
                    onClick={() => setCollateral(collateral.filter((_, index) => index !== i))}>Удалить залог</Button>}
            </fieldset>)}
        </SectionPanel>}
    </>;
}

function emptyValuation(itemIndex: number): LeasebackValuation {
    return { itemIndex, basis: "AgreedPrice", inventoryNumber: null, bookValue: null, marketValue: null, valuer: null, valuedOn: null, marketPercent: null };
}
