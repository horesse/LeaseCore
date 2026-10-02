import * as React from "react";
import type { ProductVersionDto as ProductVersion } from "@/api/generated/model";
import { Plus, Trash2 } from "lucide-react";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { NativeSelect } from "@/components/ui/native-select";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatDate, formatMoment, today } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useVersionDiff } from "./api";
import { previousDay } from "./product-page";

/** What a version is today: the status a manager reads in the table. */
function statusBadge(v: ProductVersion, activeVersionId: number | null) {
    if (v.status === "Draft") return <Badge variant="draft">черновик</Badge>;
    if (v.status === "Archived") return <Badge variant="secondary">в архиве</Badge>;
    if (v.id === activeVersionId) return <Badge variant="success">действует</Badge>;
    if (v.validFrom && v.validFrom > today()) return <Badge variant="warning">вступит в силу</Badge>;
    return <Badge variant="outline">закрыта</Badge>;
}

/**
 * PRD-3 version history (вне ТЗ: redesign): a timeline of periods, the table with what can be done with each version,
 * and the field-by-field comparison. Periods are shown inclusive, the last day in force is the day before «valid_to».
 */
export function VersionsTab({
    productId,
    versions,
    activeVersionId,
    canEdit,
    onOpen,
    onDeleteDraft,
    onNewDraft,
}: {
    productId: number;
    versions: ProductVersion[];
    activeVersionId: number | null;
    canEdit: boolean;
    onOpen: (number: number) => void;
    onDeleteDraft: () => void;
    onNewDraft: () => void;
}) {
    const sorted = [...versions].sort((a, b) => b.number - a.number);
    const hasDraft = sorted.some((v) => v.status === "Draft");
    return (
        <div className="flex flex-col gap-6">
            <Timeline versions={sorted} activeVersionId={activeVersionId} onOpen={onOpen} />
            <VersionsTable sorted={sorted} activeVersionId={activeVersionId} canEdit={canEdit} onOpen={onOpen} onDeleteDraft={onDeleteDraft} />
            {canEdit && !hasDraft && (
                <div>
                    <Button variant="outline" size="sm" onClick={onNewDraft}>
                        <Plus className="size-3.5" />
                        Новая версия
                    </Button>
                </div>
            )}
            {sorted.length > 1 && <VersionDiff productId={productId} versions={sorted} />}
        </div>
    );
}

/** Published versions left to right as periods; the draft trails them as a dashed box. */
function Timeline({ versions, activeVersionId, onOpen }: { versions: ProductVersion[]; activeVersionId: number | null; onOpen: (number: number) => void }) {
    const ordered = [...versions].filter((v) => v.status !== "Archived").sort((a, b) => a.number - b.number);
    if (ordered.length === 0) return null;
    return (
        <section aria-label="Периоды действия" className="flex flex-col gap-2">
            <h2 className="text-[15px] font-semibold">Периоды действия</h2>
            <div className="flex gap-1">
                {ordered.map((v) => (
                    <button
                        key={v.id}
                        type="button"
                        onClick={() => onOpen(v.number)}
                        className={cn(
                            "flex min-w-0 flex-1 flex-col items-start gap-0.5 rounded-md border px-3 py-2 text-left text-xs hover:brightness-95",
                            v.status === "Draft"
                                ? "border-dashed border-amber-400 bg-amber-50/60"
                                : v.id === activeVersionId
                                  ? "border-green-300 bg-green-50"
                                  : "bg-zinc-50",
                        )}
                    >
                        <span className="text-[13px] font-medium">Версия {v.number}</span>
                        <span className="tabular truncate text-muted-foreground">
                            {v.status === "Draft"
                                ? "черновик, ещё не действует"
                                : `${formatDate(v.validFrom)} — ${v.validTo ? formatDate(previousDay(v.validTo)) : "бессрочно"}`}
                        </span>
                    </button>
                ))}
            </div>
        </section>
    );
}

function VersionsTable({
    sorted,
    activeVersionId,
    canEdit,
    onOpen,
    onDeleteDraft,
}: {
    sorted: ProductVersion[];
    activeVersionId: number | null;
    canEdit: boolean;
    onOpen: (number: number) => void;
    onDeleteDraft: () => void;
}) {
    return (
        <Table data-testid="versions-table">
            <TableHeader>
                <TableRow>
                    <TableHead className="w-24">Версия</TableHead>
                    <TableHead className="w-36">Статус</TableHead>
                    <TableHead className="w-32">Действует с</TableHead>
                    <TableHead className="w-32">Действует по</TableHead>
                    <TableHead>Опубликована</TableHead>
                    <TableHead className="w-64 text-right">Действия</TableHead>
                </TableRow>
            </TableHeader>
            <TableBody>
                {sorted.map((v) => (
                    <TableRow key={v.id}>
                        <TableCell className="font-medium">Версия {v.number}</TableCell>
                        <TableCell>{statusBadge(v, activeVersionId)}</TableCell>
                        <TableCell className="tabular">{v.validFrom ? formatDate(v.validFrom) : EMPTY}</TableCell>
                        <TableCell className="tabular">{v.validTo ? formatDate(previousDay(v.validTo)) : v.validFrom ? "бессрочно" : EMPTY}</TableCell>
                        <TableCell className="tabular">{v.publishedAt ? formatMoment(v.publishedAt) : EMPTY}</TableCell>
                        <TableCell className="text-right">
                            <div className="flex justify-end gap-1.5">
                                <Button variant="ghost" size="sm" aria-label={`Открыть версию ${v.number}`} onClick={() => onOpen(v.number)}>
                                    Открыть
                                </Button>
                                {canEdit && v.status === "Draft" && (
                                    <Button variant="ghost" size="sm" className="text-destructive hover:text-destructive" onClick={onDeleteDraft}>
                                        <Trash2 className="size-3.5" />
                                        Удалить черновик
                                    </Button>
                                )}
                            </div>
                        </TableCell>
                    </TableRow>
                ))}
            </TableBody>
        </Table>
    );
}

/** Russian names of the parameters, by path; the rest shows its path. */
const labels: Record<string, string> = {
    "terms.assetTypeIds": "Виды имущества",
    "terms.clientTypes": "Типы клиентов",
    "terms.currencies": "Валюты",
    "terms.termMonths.min": "Срок от, мес.",
    "terms.termMonths.max": "Срок до, мес.",
    "terms.advancePercent.min": "Аванс от, %",
    "terms.advancePercent.max": "Аванс до, %",
    "terms.amounts": "Суммы финансирования",
    "terms.rate.kind": "Ставка: способ",
    "terms.rate.value": "Ставка, %",
    "terms.rate.indexCode": "Ставка: индекс",
    "terms.rate.expression": "Ставка: формула",
    "terms.advance.kind": "Мин. аванс: способ",
    "terms.advance.value": "Мин. аванс, %",
    "terms.advance.expression": "Мин. аванс: формула",
    "terms.commission.kind": "Комиссия: способ",
    "terms.commission.value": "Комиссия, %",
    "terms.commission.expression": "Комиссия: формула",
    "terms.scheduleTypes": "Типы графика",
    "terms.seasonalCoefficients": "Сезонные коэффициенты",
    "terms.buyoutPercent": "Выкупная стоимость, %",
    "terms.vatPercent": "НДС, %",
    "terms.exchangeRateMarkupPercent": "Надбавка к курсу НБ РБ, %",
    "terms.allocationStrategy": "Порядок разнесения",
    "terms.penaltyRatePerDay": "Пеня, % в день",
    "terms.agentFeePercent": "Вознаграждение агента, %",
    "terms.contractNumberMask": "Маска номера договора",
};

/** A diff path in words: «Ставка: формула», «Правило «Пробег»: условие». */
export function pathLabel(path: string): string {
    if (labels[path]) return labels[path];
    const rule = /^rules\[(.+?)\]\.(\w+)$/.exec(path);
    if (rule) return `Правило «${rule[1]}»: ${{ name: "название", condition: "условие", constraint: "ограничение", message: "текст ошибки", code: "код" }[rule[2]] ?? rule[2]}`;
    if (path.startsWith("form.")) return `Форма: ${path.slice(5)}`;
    return path;
}

/** A JSON value from the diff as text. */
export function showValue(json: string | null): string {
    if (json === null) return "—";
    try {
        const value: unknown = JSON.parse(json);
        if (Array.isArray(value)) return value.join(", ") || "пусто";
        if (typeof value === "boolean") return value ? "да" : "нет";
        return value === null ? "—" : String(value);
    } catch {
        return json;
    }
}

/** PRD-6: pick two versions and see what changed, field by field. */
function VersionDiff({ productId, versions }: { productId: number; versions: ProductVersion[] }) {
    const [to, setTo] = React.useState(versions[0].number);
    const [from, setFrom] = React.useState(versions[1].number);
    const diff = useVersionDiff(productId, from, to);
    const pick = (value: number, onChange: (n: number) => void, label: string) => (
        <NativeSelect aria-label={label} className="w-36" value={String(value)} onChange={(e) => onChange(Number(e.target.value))}>
            {versions.map((v) => (
                <option key={v.id} value={v.number}>
                    Версия {v.number}
                </option>
            ))}
        </NativeSelect>
    );
    return (
        <section aria-label="Сравнение версий" className="flex flex-col gap-3">
            <div className="flex items-center gap-2 text-sm">
                <h2 className="mr-2 text-[15px] font-semibold">Сравнение версий</h2>
                {pick(from, setFrom, "Было")}
                <span className="text-muted-foreground">→</span>
                {pick(to, setTo, "Стало")}
            </div>
            {from === to ? (
                <p className="text-[13px] text-muted-foreground">Выберите две разные версии.</p>
            ) : (
                <Table data-testid="version-diff">
                    <TableHeader>
                        <TableRow>
                            <TableHead>Что</TableHead>
                            <TableHead className="w-1/3">Версия {from}</TableHead>
                            <TableHead className="w-1/3">Версия {to}</TableHead>
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {(diff.data ?? []).map((c) => (
                            <TableRow key={c.path}>
                                <TableCell>
                                    <div className="flex flex-col">
                                        <span>{pathLabel(c.path)}</span>
                                        <span className="font-mono text-[11px] text-muted-foreground">{c.path}</span>
                                    </div>
                                </TableCell>
                                <TableCell className="break-all font-mono text-xs text-red-700">{showValue(c.before)}</TableCell>
                                <TableCell className="break-all font-mono text-xs text-green-700">{showValue(c.after)}</TableCell>
                            </TableRow>
                        ))}
                        {diff.data?.length === 0 && (
                            <TableRow>
                                <TableCell colSpan={3} className="h-12 text-center text-muted-foreground">
                                    Версии совпадают
                                </TableCell>
                            </TableRow>
                        )}
                    </TableBody>
                </Table>
            )}
        </section>
    );
}
