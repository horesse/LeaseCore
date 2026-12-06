import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { RateIndexDto as RateIndex, RateIndexValueDto } from "@/api/generated/model";
import { useRateIndexList, useRateIndexValues } from "@/api/generated/rate-indexes/rate-indexes";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { DateInput } from "@/components/common/date-input";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { PageHeader } from "@/components/common/page-header";
import { EMPTY, formatDate, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { Note } from "@/components/common/detail-ui";
import { NsiLayout } from "./nsi-layout";
import { plural, useEntries, useRateIndexMutations } from "./api";

const pct = (v: number) => v.toLocaleString("ru-RU", { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Design R2: a rate going up is worse for the client, so up is red and down is green. */
function Delta({ value, previous }: { value: number | null; previous: number | null | undefined }) {
    if (value === null || previous === null || previous === undefined) return <span className="text-muted-foreground">{EMPTY}</span>;
    const r = Math.round((value - previous) * 100) / 100;
    if (r === 0) return <span className="text-muted-foreground">без изменений</span>;
    return <span className={r > 0 ? "text-red-700" : "text-green-700"}>{r > 0 ? `▲ +${pct(r)}` : `▼ −${pct(-r)}`}</span>;
}

const contracts = (n: number) => `${n} ${plural(n, "договоре", "договорах", "договорах")}`;

/** Design R2: the values as steps, from the first one to today. */
function StepChart({ values }: { values: RateIndexValueDto[] }) {
    const asc = [...values].sort((a, b) => a.date.localeCompare(b.date));
    if (asc.length === 0) return <div className="flex h-[180px] items-center justify-center text-[13px] text-muted-foreground">Значений пока нет</div>;
    const nums = asc.map((v) => v.value);
    const min = Math.min(...nums) - 0.25;
    const max = Math.max(...nums) + 0.25;
    const t = (iso: string) => new Date(`${iso}T00:00:00Z`).getTime();
    const end = Math.max(t(today()), t(asc[asc.length - 1].date) + 86_400_000);
    const t0 = t(asc[0].date);
    const px = (iso: string) => 40 + ((t(iso) - t0) / (end - t0)) * 720;
    const py = (v: number) => 160 - ((v - min) / (max - min)) * 140;
    let path = "";
    asc.forEach((v, i) => {
        const x = px(v.date).toFixed(1);
        path += i === 0 ? `M${x},${py(v.value).toFixed(1)}` : ` H${x} V${py(v.value).toFixed(1)}`;
    });
    path += " H760";
    const label = "fill-muted-foreground text-[11px]";
    return (
        <svg viewBox="0 0 760 180" width="100%" height="180" role="img" aria-label="Значения индекса по датам">
            <line x1="40" y1="20" x2="760" y2="20" className="stroke-border" />
            <line x1="40" y1="90" x2="760" y2="90" className="stroke-border" />
            <line x1="40" y1="160" x2="760" y2="160" className="stroke-border" />
            <text x="0" y="24" className={label}>
                {pct(max)}
            </text>
            <text x="0" y="94" className={label}>
                {pct((max + min) / 2)}
            </text>
            <text x="0" y="164" className={label}>
                {pct(min)}
            </text>
            <path d={path} fill="none" className="stroke-foreground" strokeWidth="2" strokeLinejoin="round" />
            <text x="40" y="178" className={label}>
                {formatDate(asc[0].date)}
            </text>
            <text x="760" y="178" textAnchor="end" className={label}>
                {formatDate(today())}
            </text>
        </svg>
    );
}

/**
 * Design R2 «Индексы ставок» (REF-4): a card per index with its value now and the change, the chart and the values of
 * the chosen one. A new value is applied from its date: open contracts at «index + margin» rebuild the schedule from
 * it (SCH-6), what was charged before stays.
 */
export function RateIndexesPage() {
    const search = useSearch({ from: "/reference/indexes" }) as { index?: string };
    const navigate = useNavigate();
    const indexes = useRateIndexList();
    const { has } = useSession();
    const admin = has(Permissions.ReferenceWrite);
    const [creating, setCreating] = React.useState(false);
    const [entering, setEntering] = React.useState(false);
    const list = indexes.data ?? [];
    const selected = list.find((i) => i.code === search.index) ?? list[0];
    const values = useRateIndexValues(selected?.code ?? "", { query: { enabled: !!selected } });

    return (
        <NsiLayout active="indexes">
            <PageHeader
                crumbs={[{ label: "НСИ" }, { label: "Индексы ставок" }]}
                title="Индексы ставок"
                actions={
                    admin && (
                        <Button variant="outline" onClick={() => setCreating(true)}>
                            Новый индекс
                        </Button>
                    )
                }
            />
            <ErrorBanner error={indexes.error} />
            {indexes.isLoading ? (
                <Skeleton className="h-24" />
            ) : list.length === 0 ? (
                <EmptyState title="Индексов нет">Создайте индекс, чтобы задавать плавающие ставки.</EmptyState>
            ) : (
                <>
                    <div className="grid grid-cols-3 gap-3">
                        {list.map((i) => {
                            const on = i.code === selected?.code;
                            return (
                                <button
                                    key={i.code}
                                    type="button"
                                    aria-pressed={on}
                                    onClick={() => void navigate({ to: ".", search: { index: i.code } as never, replace: true })}
                                    className={cn(
                                        "flex flex-col items-start gap-2  border bg-card px-4 py-3.5 text-left",
                                        on && "border-amber-600 ring-1 ring-orange-600",
                                    )}
                                >
                                    <span className="flex w-full justify-between gap-2">
                                        <span className="text-[13px] font-medium">{i.name}</span>
                                        <span className="font-mono text-xs text-muted-foreground uppercase">{i.code}</span>
                                    </span>
                                    <span className="flex items-baseline gap-2">
                                        <span className="text-[22px] font-semibold tabular-nums">{i.current === null ? EMPTY : pct(i.current)}</span>
                                        <span className="text-xs text-muted-foreground">% годовых</span>
                                    </span>
                                    <span className="flex w-full justify-between gap-2 text-xs">
                                        <Delta value={i.current} previous={i.previous} />
                                        <span className="text-muted-foreground">{i.currentFrom && `с ${formatDate(i.currentFrom)}`}</span>
                                    </span>
                                </button>
                            );
                        })}
                    </div>
                    {selected && (
                        <section className="grid grid-cols-[minmax(0,1fr)_340px] items-start gap-5">
                            <div className="flex flex-col gap-3.5 border bg-card px-5 py-[18px]">
                                <div className="flex items-baseline justify-between gap-3">
                                    <h2 className="text-[15px] font-semibold">{selected.name}</h2>
                                    <span className="text-xs text-muted-foreground">
                                        {selected.contracts > 0 ? `Используется в ${contracts(selected.contracts)}` : "Не используется в договорах"}
                                    </span>
                                </div>
                                <StepChart values={values.data ?? []} />
                                <p className="text-xs text-muted-foreground">
                                    Плавающая ставка договора = значение индекса на дату начисления + маржа из условий продукта. Новое значение применяется с указанной даты, прошлые
                                    начисления не пересчитываются.
                                </p>
                            </div>
                            <div className="flex flex-col overflow-hidden border bg-card">
                                <div className="flex items-center justify-between border-b py-3 pr-3.5 pl-4">
                                    <h2 className="text-sm font-semibold">Значения</h2>
                                    {admin && (
                                        <Button size="sm" onClick={() => setEntering(true)}>
                                            Внести значение
                                        </Button>
                                    )}
                                </div>
                                <Table aria-label="Значения индекса">
                                    <TableHeader>
                                        <TableRow>
                                            <TableHead>С даты</TableHead>
                                            <TableHead className="text-right">% годовых</TableHead>
                                            <TableHead className="text-right">Изм.</TableHead>
                                        </TableRow>
                                    </TableHeader>
                                    <TableBody>
                                        {(values.data ?? []).map((v, i, all) => (
                                            <TableRow key={v.date} title={v.basis ?? undefined}>
                                                <TableCell className="tabular-nums">{formatDate(v.date)}</TableCell>
                                                <TableCell className="text-right font-medium tabular-nums">{pct(v.value)}</TableCell>
                                                <TableCell className="text-right tabular-nums">
                                                    <Delta value={v.value} previous={all[i + 1]?.value} />
                                                </TableCell>
                                            </TableRow>
                                        ))}
                                    </TableBody>
                                </Table>
                            </div>
                        </section>
                    )}
                </>
            )}
            {selected && <ValueModal index={selected} open={entering} onClose={() => setEntering(false)} />}
            <NewIndexModal open={creating} onClose={() => setCreating(false)} onCreated={(code) => void navigate({ to: ".", search: { index: code } as never, replace: true })} />
        </NsiLayout>
    );
}

/** Design R2ValueModal «Новое значение индекса», with what the value changes in the contracts that follow it. */
function ValueModal({ index, open, onClose }: { index: RateIndex; open: boolean; onClose: () => void }) {
    const toast = useToast();
    const { setValue } = useRateIndexMutations();
    const [form, setForm] = React.useState({ date: today(), value: null as number | null, basis: "" });
    const errors = setValue.error instanceof ApiError ? setValue.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ date: today(), value: null, basis: "" });
            setValue.reset();
        }
    }, [open]);

    const submit = () => {
        if (form.value === null || !form.date) return;
        setValue.mutate(
            { code: index.code, data: { date: form.date, value: form.value, basis: form.basis || null } },
            {
                onSuccess: () => {
                    toast.success(`Значение с ${formatDate(form.date)} сохранено`);
                    onClose();
                },
            },
        );
    };

    const diff = form.value !== null && index.current !== null ? Math.round((form.value - index.current) * 100) / 100 : null;
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title="Новое значение индекса"
            description={`${index.name}${index.current !== null && index.currentFrom ? ` · сейчас ${pct(index.current)} % с ${formatDate(index.currentFrom)}` : ""}`}
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={setValue.isPending} disabled={form.value === null || !form.date}>
                        Сохранить значение
                    </Button>
                </>
            }
        >
            <ErrorBanner error={setValue.error instanceof ApiError && Object.keys(errors).length > 0 ? null : setValue.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Действует с" htmlFor="index-date" error={errors.date}>
                    <DateInput id="index-date" value={form.date} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                </Field>
                <Field label="Значение, % годовых" htmlFor="index-value" error={errors.value}>
                    <NumberInput id="index-value" className="text-left" value={form.value} onValueChange={(v) => setForm({ ...form, value: v })} autoFocus />
                </Field>
            </div>
            <Field label="Основание" htmlFor="index-basis" error={errors.basis}>
                <Input id="index-basis" placeholder="Например: постановление Правления НБ РБ" value={form.basis} onChange={(e) => setForm({ ...form, basis: e.target.value })} />
            </Field>
            <Note>
                <span className="flex flex-col gap-1.5">
                    <b className="font-semibold text-foreground">Что изменится</b>
                    <span className="text-foreground">
                        {index.contracts > 0
                            ? `${index.contracts} ${plural(index.contracts, "договор", "договора", "договоров")} с плавающей ставкой пересчитают проценты с ${formatDate(form.date)}${
                                  diff === null || diff === 0 ? "." : `: ставка ${diff < 0 ? "снизится" : "повысится"} на ${pct(Math.abs(diff))} п. п.`
                              }`
                            : "Договоров с этим индексом нет: значение возьмут новые заявления по продуктам с плавающей ставкой."}
                    </span>
                    {index.contracts > 0 && <span>Уже начисленное до {formatDate(form.date).slice(0, 5)} не меняется. Новые графики придут в договоры допсоглашением «Изменение ставки по индексу».</span>}
                </span>
            </Note>
        </EditDrawer>
    );
}

/** Design R2NewIndexModal «Новый индекс ставки» with its first value. */
function NewIndexModal({ open, onClose, onCreated }: { open: boolean; onClose: () => void; onCreated: (code: string) => void }) {
    const toast = useToast();
    const { create } = useRateIndexMutations();
    const currencies = useEntries(open ? "currencies" : undefined, today());
    const empty = { code: "", name: "", currency: "", from: today(), value: null as number | null };
    const [form, setForm] = React.useState(empty);
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm(empty);
            create.reset();
        }
    }, [open]);

    const submit = () =>
        create.mutate(
            { data: { code: form.code, name: form.name, currency: form.currency || null, firstFrom: form.value === null ? null : form.from, firstValue: form.value } },
            {
                onSuccess: (i) => {
                    toast.success(`Индекс «${i.name}» создан`);
                    onCreated(i.code);
                    onClose();
                },
            },
        );

    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title="Новый индекс ставки"
            onSubmit={submit}
            footer={
                <>
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={create.isPending} disabled={!form.code.trim() || !form.name.trim()}>
                        Создать индекс
                    </Button>
                </>
            }
        >
            <ErrorBanner error={create.error instanceof ApiError && Object.keys(errors).length > 0 ? null : create.error} />
            <div className="grid grid-cols-2 gap-3.5">
                <Field label="Код" htmlFor="new-index-code" error={errors.code} hint="Латиница и цифры. После создания не меняется.">
                    <Input id="new-index-code" className="font-mono text-xs uppercase" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} autoFocus />
                </Field>
                <Field label="Валюта договоров" htmlFor="new-index-currency" error={errors.currency}>
                    <SelectField id="new-index-currency" value={form.currency} onChange={(selection) => setForm({ ...form, currency: selection })}>
                        <option value="">Любая</option>
                        {(currencies.data ?? []).map((c) => (
                            <option key={c.id} value={c.code}>
                                {c.code}
                            </option>
                        ))}
                    </SelectField>
                </Field>
                <Field label="Название" htmlFor="new-index-name" error={errors.name} className="col-span-2">
                    <Input id="new-index-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                </Field>
                <Field label="Первое значение с" htmlFor="new-index-from" error={errors.firstFrom}>
                    <DateInput id="new-index-from" value={form.from} onValueChange={(v) => setForm({ ...form, from: v ?? "" })} />
                </Field>
                <Field label="Значение, % годовых" htmlFor="new-index-value" error={errors.firstValue ?? errors.value}>
                    <NumberInput id="new-index-value" className="text-left" value={form.value} onValueChange={(v) => setForm({ ...form, value: v })} />
                </Field>
            </div>
        </EditDrawer>
    );
}
