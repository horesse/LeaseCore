import { useState } from "react";
import { useLeaseCashFlowPreview } from "@/api/generated/contracts/contracts";
import type { ContractDto, LeaseCashFlowPreviewParams } from "@/api/generated/model";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { NumberInput } from "@/components/common/number-input";
import { Button } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { formatDate, formatMoney, formatNumber, today } from "@/lib/format";

export function LeaseCashFlowDialog({ contract, onClose }: { contract: ContractDto; onClose: () => void }) {
    const [on, setOn] = useState<string | null>(today());
    const [rate, setRate] = useState<number | null>(null);
    const [residual, setResidual] = useState<number | null>(null);
    const [residualOn, setResidualOn] = useState<string | null>(null);
    const [params, setParams] = useState<LeaseCashFlowPreviewParams | null>(null);
    const query = useLeaseCashFlowPreview(contract.id, params ?? { on: today(), rate: 0, residual: 0 }, { query: { enabled: !!params } });
    const report = query.data;
    const submit = () => {
        if (on && rate != null) setParams({ on, rate, residual: residual ?? 0, residualOn: residualOn ?? undefined });
    };
    return <Modal open onClose={onClose} size="wide" title="МСФО 16 · будущие платежи"
        description="Расчёт берёт будущие платежи из редакции на отчётную дату без НДС и страховых взносов. Ставку и негарантированную остаточную стоимость задаёт бухгалтер."
        onSubmit={submit}
        footer={<><Button type="button" variant="outline" onClick={onClose}>Закрыть</Button>
            <Button type="submit" pending={query.isFetching} disabled={!on || rate === null || (residual != null && residual > 0 && !residualOn)}>Рассчитать</Button></>}>
        <div className="grid grid-cols-2 gap-3">
            <Field label="Отчётная дата" htmlFor="lease-flow-date"><DateInput id="lease-flow-date" value={on} onValueChange={setOn} /></Field>
            <Field label="Годовая ставка дисконтирования, %" htmlFor="lease-flow-rate"><NumberInput id="lease-flow-rate" value={rate}
                onValueChange={setRate} /></Field>
            <Field label={`Негарантированная остаточная стоимость, ${contract.currency}`} htmlFor="lease-flow-residual">
                <NumberInput id="lease-flow-residual" value={residual} onValueChange={setResidual} />
            </Field>
            <Field label="Дата реализации остаточной стоимости" htmlFor="lease-flow-residual-date">
                <DateInput id="lease-flow-residual-date" value={residualOn} onValueChange={setResidualOn} />
            </Field>
        </div>
        <ErrorBanner error={query.error} />
        {report && <>
            <div className="text-sm text-muted-foreground">На {formatDate(report.on)} · редакция {report.revision} · ставка {formatNumber(report.rate)} % · ACT/365</div>
            <Table>
                <TableHeader><TableRow><TableHead>Срок после отчётной даты</TableHead><TableHead>Будущие платежи</TableHead><TableHead>Приведённая стоимость</TableHead></TableRow></TableHeader>
                <TableBody>{report.maturities.map((band) => <TableRow key={band.firstYear}>
                    <TableCell>{band.lastYear ? `${band.firstYear}-й год` : `С ${band.firstYear}-го года`}</TableCell>
                    <TableCell className="tabular">{formatMoney(band.undiscounted)} {report.currency}</TableCell>
                    <TableCell className="tabular">{formatMoney(band.presentValue)} {report.currency}</TableCell>
                </TableRow>)}</TableBody>
            </Table>
            <dl className="grid grid-cols-2 gap-2 text-sm">
                <dt>Будущие платежи</dt><dd className="tabular">{formatMoney(report.scheduledPayments)} {report.currency}</dd>
                <dt>Будущий финансовый доход</dt><dd className="tabular">{formatMoney(report.unearnedFinanceIncome)} {report.currency}</dd>
                <dt>Приведённая остаточная стоимость</dt><dd className="tabular">{formatMoney(report.discountedResidual)} {report.currency}</dd>
                <dt className="font-medium">Приведённая стоимость с остатком</dt><dd className="tabular font-medium">{formatMoney(report.discountedTotal)} {report.currency}</dd>
            </dl>
        </>}
    </Modal>;
}
