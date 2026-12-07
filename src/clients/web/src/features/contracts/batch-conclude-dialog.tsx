import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { CalendarRange, Files, Layers3, ListTree } from "lucide-react";
import { Link } from "@tanstack/react-router";
import { contractConcludeBatch, contractPreviewBatch } from "@/api/generated/contracts/contracts";
import type { ApplicationDto, ConcludeContractBatchRequest, ContractBatchResult, ContractGroup } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { ScheduleLines } from "@/features/applications/schedule-preview";
import { formatDate, formatMoney, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { isContractList } from "./api";

type Mode = "one" | "individual" | "groups";
const modes = [
    { key: "one", title: "Один договор", note: "Все предметы в одном графике", icon: Files },
    { key: "individual", title: "По предмету", note: "Свой договор и график на каждый", icon: Layers3 },
    { key: "groups", title: "По группам", note: "Распределите предметы сами", icon: ListTree },
] as const;

export function BatchConcludeDialog({ application, onClose, onSigned }: {
    application: ApplicationDto; onClose: () => void; onSigned: (result: ContractBatchResult) => void;
}) {
    const items = application.document.items ?? [];
    const terms = application.document.terms;
    const hasCollateral = !!application.document.collateral?.length;
    const [mode, setMode] = useState<Mode>(hasCollateral ? "one" : "individual");
    const [signedOn, setSignedOn] = useState<string | null>(today());
    const [assignments, setAssignments] = useState(items.map(() => 1));
    const [groupCount, setGroupCount] = useState(2);
    const [days, setDays] = useState<Record<number, string>>({});
    const [shownSchedule, setShownSchedule] = useState<number | null>(null);
    const [completed, setCompleted] = useState<ContractBatchResult>();
    const queryClient = useQueryClient();
    const invalidate = useInvalidate();
    const preview = useMutation({ mutationFn: (data: ConcludeContractBatchRequest) => contractPreviewBatch(data) });
    const conclude = useMutation({ mutationFn: (data: ConcludeContractBatchRequest) => contractConcludeBatch(data) });
    const indices = items.map((_, i) => i);
    const allocations = mode === "one" ? [indices] : mode === "individual" ? indices.map((i) => [i])
        : Array.from({ length: groupCount }, (_, i) => indices.filter((index) => assignments[index] === i + 1));
    const groups: ContractGroup[] = allocations.map((itemIndexes, group) => ({
        itemIndexes, paymentDay: days[group] ? Number(days[group]) : null,
    }));
    const valid = !!signedOn && groups.every((group) => group.itemIndexes.length > 0
        && (group.paymentDay == null || (Number.isInteger(group.paymentDay) && group.paymentDay >= 1 && group.paymentDay <= 28)));
    const request = { applicationId: application.id, signedOn, groups };
    const isCurrent = preview.isSuccess && JSON.stringify(preview.variables) === JSON.stringify(request);
    const busy = conclude.isPending || preview.isPending;
    const resetDays = (next: Mode) => { setMode(next); setDays({}); preview.reset(); conclude.reset(); };
    const confirm = async () => {
        try {
            const result = await conclude.mutateAsync(request);
            setCompleted(result);
            onSigned(result);
            void queryClient.invalidateQueries({ predicate: isContractList });
            void invalidate("/api/applications");
        } catch {
            // The dialog shows the server error.
        }
    };

    return <Modal open onClose={() => { if (!conclude.isPending) onClose(); }}
        title={completed ? "Договоры оформлены" : "Оформление договоров"} size="wide"
        footer={completed ? <Button onClick={onClose}>К заявлению</Button> : <>
            <Button variant="outline" onClick={onClose} disabled={conclude.isPending}>Отмена</Button>
            <Button variant={isCurrent ? "outline" : "default"} pending={preview.isPending} disabled={!valid || conclude.isPending}
                onClick={() => { setShownSchedule(null); conclude.reset(); preview.mutate(request); }}>Рассчитать графики</Button>
            {isCurrent && <Button pending={conclude.isPending} onClick={() => void confirm()}>Заключить · {groups.length}</Button>}
        </>}>
        {completed ? <div className="max-h-[55vh] overflow-auto">
            {completed.contracts.map((contract, i) => <Link key={contract.id} to="/contracts/$contractId"
                params={{ contractId: String(contract.id) }} search={{ tab: "schedule" }} className="flex items-center justify-between gap-3 border-b p-3 hover:bg-zinc-50">
                <span className="font-medium">Договор {i + 1} · <span className="font-mono">{contract.number}</span></span>
                <span className="text-primary">Открыть график →</span>
            </Link>)}
        </div> : <div className="flex max-h-[67vh] flex-col gap-4 overflow-auto pr-1">
            <ErrorBanner error={conclude.error ?? (JSON.stringify(preview.variables) === JSON.stringify(request) ? preview.error : null)} />
            <div className="flex flex-wrap items-end justify-between gap-3">
                <div>
                    <p className="font-medium">{application.clientName}</p>
                    <p className="text-[13px] text-muted-foreground">{application.number} · {items.length} предметов · {terms?.currency} · {terms?.termMonths} мес. · аванс {terms?.advancePercent}%</p>
                </div>
                <label className="flex flex-col gap-1 text-[13px]" htmlFor="batch-signed-on">Дата подписания
                    <DateInput id="batch-signed-on" value={signedOn} onValueChange={setSignedOn} />
                </label>
            </div>
            <fieldset disabled={busy} className="grid gap-2 sm:grid-cols-3">
                <legend className="mb-2 text-sm font-medium">Как распределить предметы</legend>
                {modes.map(({ key, title, note, icon: Icon }) => <label key={key}
                    className={cn("flex items-start gap-2 border p-3 text-left", hasCollateral && key !== "one" ? "opacity-50" : "cursor-pointer",
                        mode === key ? "border-blue-400 bg-blue-50" : "bg-card hover:bg-zinc-50")}>
                    <input type="radio" name="contract-mode" className="mt-1 accent-blue-700" checked={key === mode}
                        disabled={hasCollateral && key !== "one"} onChange={() => resetDays(key)} />
                    <span><span className="flex items-center gap-1.5 font-semibold"><Icon className="size-4" />{title}</span>
                        <span className="text-xs text-muted-foreground">{note}</span></span>
                </label>)}
            </fieldset>
            {hasCollateral && <p className="text-[13px] text-muted-foreground">Заявление с залогом оформляется одним договором.</p>}
            {mode === "groups" && <div className="flex flex-col gap-2">
                <div className="flex items-center justify-between gap-2"><strong className="text-sm">Распределение предметов</strong>
                    <Button size="sm" variant="outline" disabled={groupCount >= items.length || busy} onClick={() => setGroupCount(groupCount + 1)}>Добавить группу</Button></div>
                <div className="grid max-h-56 gap-1 overflow-auto border p-2 sm:grid-cols-2">
                    {items.map((item, index) => <label key={index} className="flex items-center justify-between gap-2 p-1 text-[13px]">
                        <span>№ {index + 1} <span className="font-mono text-xs text-muted-foreground">{itemLabel(item)}</span></span>
                        <SelectField aria-label={`Группа предмета ${index + 1}`} className="w-28" disabled={busy} value={assignments[index]}
                            onChange={(value) => setAssignments(assignments.map((group, i) => i === index ? Number(value) : group))}>
                            {Array.from({ length: groupCount }, (_, i) => <option key={i} value={i + 1}>Группа {i + 1}</option>)}
                        </SelectField>
                    </label>)}
                </div>
                <div className="flex items-center justify-between gap-2 text-xs text-muted-foreground">
                    {allocations.some((group) => group.length === 0) ? "Добавьте предмет в каждую группу." : `Распределено ${items.length} из ${items.length}`}
                    <Button size="sm" variant="ghost" disabled={groupCount <= 2 || busy}
                        onClick={() => { setGroupCount(groupCount - 1); setAssignments(assignments.map((group) => group === groupCount ? 1 : group)); }}>Убрать последнюю группу</Button>
                </div>
            </div>}
            <div className="flex items-center justify-between gap-3 rounded border bg-zinc-50 px-3 py-2 text-[13px]">
                <span className="flex items-center gap-2 font-semibold"><CalendarRange className="size-4 text-primary" />Договоров и графиков: {groups.length}</span>
                <span className="text-muted-foreground">По умолчанию день платежа {terms?.paymentDay}</span>
            </div>
            <div className="max-h-[300px] shrink-0 overflow-auto border">
                <table className="w-full text-left text-[13px]" aria-label="Состав договоров">
                    <thead className="sticky top-0 bg-zinc-100 text-xs text-zinc-600"><tr>
                        <th scope="col" className="p-3">Договор</th><th scope="col" className="p-3">Предметы</th>
                        <th scope="col" className="p-3">День платежа</th><th scope="col" className="p-3 text-right">Финансирование</th>
                    </tr></thead>
                    <tbody>{groups.map(({ itemIndexes }, index) => {
                        const schedule = isCurrent ? preview.data.schedules[index] : undefined;
                        const monthly = schedule?.lines.find((line) => line.kind === "Lease");
                        return <tr key={index} className="border-t">
                            <th scope="row" className="p-2 pl-3 font-medium">Договор {index + 1}</th>
                            <td className="p-2">{itemIndexes.length === 1 ? <span>№ {itemIndexes[0] + 1} <span className="font-mono text-xs">{itemLabel(items[itemIndexes[0]])}</span></span>
                                : <span title={itemIndexes.map((i) => i + 1).join(", ")}>{itemIndexes.length} предметов</span>}</td>
                            <td className="p-2"><Input type="number" min={1} max={28} step={1} className="w-20" aria-label={`День платежа, договор ${index + 1}`}
                                disabled={busy} placeholder={String(terms?.paymentDay ?? "")} value={days[index] ?? ""}
                                onChange={(e) => setDays({ ...days, [index]: e.target.value })} /></td>
                            <td className="p-2 pr-3 text-right tabular-nums">
                                {schedule ? <><div>{formatMoney(schedule.financed)} {schedule.currency}</div>
                                    {monthly && <button className="text-xs text-primary underline" onClick={() => {
                                        setShownSchedule(index);
                                        requestAnimationFrame(() => document.getElementById("batch-schedule")?.scrollIntoView({ block: "nearest" }));
                                    }}>График · с {formatDate(monthly.date)}</button>}</> : "—"}
                            </td>
                        </tr>;
                    })}</tbody>
                </table>
            </div>
            {isCurrent && shownSchedule !== null && preview.data.schedules[shownSchedule] && <details id="batch-schedule" className="shrink-0 border p-3" open>
                <summary className="cursor-pointer font-semibold">График договора {shownSchedule + 1} <span className="ml-2 font-mono text-xs font-normal text-muted-foreground">{preview.data.numberPattern}</span></summary>
                <div className="mt-3 flex flex-col gap-3">
                    <ScheduleLines schedule={preview.data.schedules[shownSchedule]} items={groups[shownSchedule].itemIndexes.length} seasonalCoefficients={null} />
                </div>
            </details>}
        </div>}
    </Modal>;
}

function itemLabel(item: NonNullable<ApplicationDto["document"]["items"]>[number]) {
    if (!item.characteristics) return "";
    return Object.entries(item.characteristics).find(([key, value]) => /vin|serial/i.test(key) && typeof value === "string")?.[1] as string | undefined
        ?? "";
}
