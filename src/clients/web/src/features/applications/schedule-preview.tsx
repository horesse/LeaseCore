import * as React from "react";
import { AlertTriangle, RefreshCw, X } from "lucide-react";
import type { PaymentSchedule, ScheduleLine, SchedulePreviewDto as SchedulePreview } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Pagination, paginate } from "@/components/common/pagination";
import { formatDate, formatMoney, formatNumber } from "@/lib/format";
import { cn } from "@/lib/utils";
import { scheduleTypeLabels } from "@/features/products/api";

/** Design «E3 · график»: 12 payments to a page. */
const ROWS = 12;

const months = ["Я", "Ф", "М", "А", "М", "И", "И", "А", "С", "О", "Н", "Д"];

/**
 * APP-6: the preliminary schedule under the form (design «E3 · график платежей», without the contract header).
 * Built from the form as it is on the screen; nothing is saved.
 */
export function SchedulePreviewSection({
    preview,
    stale,
    busy,
    onRefresh,
    onClose,
}: {
    preview: SchedulePreview;
    stale: boolean;
    busy: boolean;
    onRefresh: () => void;
    onClose: () => void;
}) {
    const { schedule } = preview;
    const rates = [...new Set(preview.rates)];

    return (
        <section id="schedule-preview" aria-label="Предварительный график" className="flex scroll-mt-4 flex-col gap-4 rounded-lg border p-5">
            <div className="flex items-start justify-between gap-4">
                <div className="flex flex-col gap-1">
                    <h2 className="text-[15px] font-semibold">Предварительный график, {schedule.currency}</h2>
                    <span className="text-[13px] text-muted-foreground">
                        {scheduleTypeLabels[schedule.type].toLowerCase()} · {rates.map((r) => `${formatNumber(r)} %`).join(", ")} годовых · НДС {formatNumber(preview.vatPercent)} % · расчёт на{" "}
                        {formatDate(preview.startDate)} ·{" "}
                        <span className="text-green-700">сумма возмещения равна финансированию</span>
                    </span>
                </div>
                <div className="flex shrink-0 items-center gap-2">
                    <Button variant="outline" size="sm" disabled={busy} onClick={onRefresh}>
                        <RefreshCw className={cn(busy && "animate-spin")} />
                        Пересчитать
                    </Button>
                    <Button variant="ghost" size="icon" aria-label="Скрыть график" onClick={onClose}>
                        <X />
                    </Button>
                </div>
            </div>

            {stale && (
                <div role="status" className="flex items-center gap-2 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-[13px] text-amber-900">
                    <AlertTriangle className="size-4 shrink-0" aria-hidden />
                    Форма изменилась после расчёта. Нажмите «Пересчитать».
                </div>
            )}
            {preview.warnings.length > 0 && (
                <div role="status" className="flex flex-col gap-1 rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-[13px] text-amber-900">
                    <span className="font-medium">График построен, но на рассмотрение заявление не пройдёт:</span>
                    {preview.warnings.map((w) => (
                        <span key={w}>{w}</span>
                    ))}
                </div>
            )}

            <ScheduleLines schedule={schedule} items={preview.rates.length} seasonalCoefficients={preview.seasonalCoefficients} />
            <span className="text-xs text-muted-foreground">Расчёт не сохраняется: график договора строится при его заключении. Платёж, выпавший на выходной, переносится на следующий рабочий день.</span>
        </section>
    );
}

/** SCH-2: the cards, the lines and the totals of a schedule; the application's preview and the contract show the same. */
export function ScheduleLines({ schedule, items, seasonalCoefficients }: { schedule: PaymentSchedule; items: number; seasonalCoefficients: number[] | null }) {
    const [page, setPage] = React.useState(1);
    React.useEffect(() => setPage(1), [schedule]);
    const lease = schedule.lines.filter((l) => l.kind === "Lease");
    const last = lease[lease.length - 1];
    const advanceLine = schedule.lines.find((l) => l.kind === "Advance");

    return (
        <>
            <div className={cn("grid gap-3", seasonalCoefficients ? "grid-cols-[repeat(4,minmax(0,1fr))_300px]" : "grid-cols-4")}>
                <Card label="Стоимость предметов" value={formatMoney(schedule.cost)} hint={`${schedule.currency} · предметов: ${items}`} />
                <Card label="Аванс" value={formatMoney(schedule.advance)} hint={advanceLine ? `до ${formatDate(advanceLine.date)}` : "без аванса"} />
                <Card label="Финансирование" value={formatMoney(schedule.financed)} hint="сумма возмещения" />
                <Card label="Выкупная стоимость" value={formatMoney(schedule.buyout)} hint="по условиям продукта" />
                {seasonalCoefficients && <Seasons coefficients={seasonalCoefficients} />}
            </div>

            <Table aria-label="Строки графика">
                <TableHeader>
                    <TableRow>
                        <TableHead className="w-12 text-right">№</TableHead>
                        <TableHead className="w-[220px]">Дата</TableHead>
                        <TableHead className="text-right">Возмещение стоимости</TableHead>
                        <TableHead className="text-right">Доход лизингодателя</TableHead>
                        <TableHead className="text-right">НДС</TableHead>
                        <TableHead className="text-right">Итого</TableHead>
                        <TableHead className="text-right">Остаток</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody className="tabular whitespace-nowrap">
                    {paginate(schedule.lines, page, ROWS).map((line, i) => (
                        <Line key={`${line.kind}-${line.number}-${i}`} line={line} />
                    ))}
                </TableBody>
                <tfoot>
                    <tr className="h-10 border-t bg-zinc-50 font-semibold whitespace-nowrap tabular">
                        <td />
                        <td className="px-2">Итого по графику · платежей: {lease.length}</td>
                        <td className="px-2 text-right" data-testid="schedule-total-principal">
                            {formatMoney(schedule.totals.principal)}
                        </td>
                        <td className="px-2 text-right">{formatMoney(schedule.totals.income)}</td>
                        <td className="px-2 text-right">{formatMoney(schedule.totals.vat)}</td>
                        <td className="px-2 text-right">{formatMoney(schedule.totals.total)}</td>
                        <td className="pr-3" />
                    </tr>
                </tfoot>
            </Table>
            <Pagination
                total={schedule.lines.length}
                page={page}
                size={ROWS}
                onPage={setPage}
                note={
                    last && schedule.roundingAdjustment !== 0
                        ? `Платёж ${last.number} (${formatDate(last.date)}): поправка округления ${schedule.roundingAdjustment > 0 ? "+" : "−"}${formatMoney(Math.abs(schedule.roundingAdjustment))} ушла в последний платёж`
                        : undefined
                }
            />
        </>
    );
}

function Line({ line }: { line: ScheduleLine }) {
    const moved = line.date !== line.plannedDate;
    const label = line.kind === "Advance" ? "Аванс" : line.kind === "Buyout" ? "Выкуп" : String(line.number);
    return (
        <TableRow className={cn(line.kind !== "Lease" && "bg-zinc-50/60")}>
            <TableCell className="text-right text-muted-foreground">{label}</TableCell>
            <TableCell>
                {formatDate(line.date)}
                {moved && <span className="ml-2 rounded-full bg-zinc-100 px-1.5 py-px text-[11px] text-zinc-600">перенесено с {formatDate(line.plannedDate).slice(0, 5)}</span>}
            </TableCell>
            <TableCell className="text-right">{formatMoney(line.principal)}</TableCell>
            <TableCell className="text-right">{formatMoney(line.income)}</TableCell>
            <TableCell className="text-right text-zinc-700">{formatMoney(line.vat)}</TableCell>
            <TableCell className="text-right font-medium">{formatMoney(line.total)}</TableCell>
            <TableCell className="text-right text-zinc-700">{formatMoney(line.balance)}</TableCell>
        </TableRow>
    );
}

function Card({ label, value, hint }: { label: string; value: string; hint: string }) {
    return (
        <div className="flex flex-col gap-1 rounded-lg border px-3.5 py-3">
            <span className="text-xs text-muted-foreground">{label}</span>
            <span className="tabular text-lg font-semibold whitespace-nowrap">{value}</span>
            <span className="text-xs text-muted-foreground">{hint}</span>
        </div>
    );
}

function Seasons({ coefficients }: { coefficients: number[] }) {
    const max = Math.max(...coefficients, 1);
    return (
        <div className="flex flex-col gap-2 rounded-lg border px-3.5 py-3">
            <span className="text-xs text-muted-foreground">Сезонные коэффициенты возмещения</span>
            <div className="flex h-11 items-end gap-1" aria-label="Коэффициенты по месяцам">
                {coefficients.map((k, i) => (
                    <div key={i} className="flex flex-1 flex-col items-center gap-0.5" title={`Коэффициент ${formatNumber(k)}`}>
                        <div
                            className={cn("w-full rounded-sm", k > 1 ? "bg-zinc-900" : k < 1 ? "bg-zinc-300" : "bg-zinc-400")}
                            style={{ height: `${Math.max(2, (k / max) * 28)}px` }}
                        />
                        <span className="text-[10px] text-muted-foreground">{months[i]}</span>
                    </div>
                ))}
            </div>
        </div>
    );
}
