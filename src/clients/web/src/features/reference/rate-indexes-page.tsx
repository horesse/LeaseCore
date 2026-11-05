import * as React from "react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { NumberInput } from "@/components/common/number-input";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { formatDate, formatNumber, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import type { RateIndexDto as RateIndex } from "@/api/generated/model";
import { useRateIndexList, useRateIndexValues } from "@/api/generated/rate-indexes/rate-indexes";
import { useRateIndexMutations } from "./api";

/**
 * REF-4: indexes for floating rates (refinancing rate, EURIBOR) and their values by date. A new value rebuilds the
 * schedules of contracts at «index + margin» from its date (SCH-6).
 */
export function RateIndexesPage() {
    const indexes = useRateIndexList();
    const { has } = useSession();
    const admin = has(Permissions.ReferenceWrite);
    const [selected, setSelected] = React.useState<RateIndex | null>(null);
    const [creating, setCreating] = React.useState(false);

    return (
        <>
            <Breadcrumbs items={[{ label: "НСИ" }, { label: "Индексы ставок" }]} />
            <PageTitle title="Индексы ставок">{admin && <Button onClick={() => setCreating(true)}>Новый индекс</Button>}</PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <p className="text-[13px] text-muted-foreground">
                    Ставка продукта «индекс + маржа» берёт значение индекса на дату заявления. Новое значение пересчитывает будущие платежи действующих договоров с даты значения.
                </p>
                {indexes.error ? (
                    <ErrorBanner error={indexes.error} />
                ) : (
                    <Table aria-label="Индексы">
                        <TableHeader>
                            <TableRow>
                                <TableHead>Индекс</TableHead>
                                <TableHead className="w-40">Код</TableHead>
                                <TableHead className="w-40 text-right">Сейчас, % годовых</TableHead>
                                <TableHead className="w-36">Действует с</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {indexes.isLoading ? (
                                <TableRow>
                                    <TableCell colSpan={4}>
                                        <Skeleton className="h-5" />
                                    </TableCell>
                                </TableRow>
                            ) : (
                                (indexes.data ?? []).map((i) => (
                                    <TableRow key={i.code} className="cursor-pointer hover:bg-zinc-50" onClick={() => setSelected(i)}>
                                        <TableCell className="font-medium">{i.name}</TableCell>
                                        <TableCell className="font-mono text-xs">{i.code}</TableCell>
                                        <TableCell className="tabular text-right">{i.current === null ? "—" : formatNumber(i.current)}</TableCell>
                                        <TableCell className="tabular">{formatDate(i.currentFrom)}</TableCell>
                                    </TableRow>
                                ))
                            )}
                        </TableBody>
                    </Table>
                )}
                {!indexes.isLoading && (indexes.data ?? []).length === 0 && <EmptyState title="Индексов нет">Создайте индекс, чтобы задавать плавающие ставки.</EmptyState>}
            </div>
            <ValuesSheet index={selected} admin={admin} onClose={() => setSelected(null)} />
            <CreateSheet open={creating} onClose={() => setCreating(false)} />
        </>
    );
}

function ValuesSheet({ index, admin, onClose }: { index: RateIndex | null; admin: boolean; onClose: () => void }) {
    const values = useRateIndexValues(index?.code ?? "");
    const { setValue } = useRateIndexMutations();
    const [form, setForm] = React.useState<{ date: string; value: number | null }>({ date: today(), value: null });
    const errors = setValue.error instanceof ApiError ? setValue.error.fieldErrors : {};

    React.useEffect(() => {
        if (index) {
            setForm({ date: today(), value: index.current });
            setValue.reset();
        }
    }, [index]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        if (!index || form.value === null) return;
        setValue.mutate(
            { code: index.code, data: { date: form.date, value: form.value } },
            { onSuccess: () => toast.success(`Значение с ${formatDate(form.date)} сохранено. Графики договоров с этим индексом пересчитываются.`) },
        );
    };

    return (
        <Sheet open={!!index} onOpenChange={(open) => !open && onClose()}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>{index?.name}</SheetTitle>
                        <SheetDescription>Значения по датам, % годовых. Значение действует с даты до следующего.</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        {admin && (
                            <div className="mb-5 flex flex-col gap-3 rounded-lg border p-4">
                                <ErrorBanner error={setValue.error instanceof ApiError && [400, 422].includes(setValue.error.status) ? null : setValue.error} />
                                <div className="grid grid-cols-2 gap-4">
                                    <Field label="С даты" htmlFor="index-date" error={errors.date}>
                                        <DateInput id="index-date" className="w-full" value={form.date} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                                    </Field>
                                    <Field label="Значение, %" htmlFor="index-value" error={errors.value}>
                                        <NumberInput id="index-value" value={form.value} onValueChange={(v) => setForm({ ...form, value: v })} />
                                    </Field>
                                </div>
                                <Button type="submit" className="self-start" pending={setValue.isPending} disabled={form.value === null}>
                                    Сохранить значение
                                </Button>
                            </div>
                        )}
                        <Table aria-label="Значения индекса">
                            <TableHeader>
                                <TableRow>
                                    <TableHead>С даты</TableHead>
                                    <TableHead className="text-right">% годовых</TableHead>
                                </TableRow>
                            </TableHeader>
                            <TableBody>
                                {(values.data ?? []).map((v) => (
                                    <TableRow key={v.date}>
                                        <TableCell className="tabular">{formatDate(v.date)}</TableCell>
                                        <TableCell className="tabular text-right">{formatNumber(v.value)}</TableCell>
                                    </TableRow>
                                ))}
                            </TableBody>
                        </Table>
                        {!values.isLoading && (values.data ?? []).length === 0 && <p className="py-4 text-[13px] text-muted-foreground">Значений ещё нет.</p>}
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Закрыть
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}

function CreateSheet({ open, onClose }: { open: boolean; onClose: () => void }) {
    const { create } = useRateIndexMutations();
    const [form, setForm] = React.useState({ code: "", name: "" });
    const errors = create.error instanceof ApiError ? create.error.fieldErrors : {};

    React.useEffect(() => {
        if (open) {
            setForm({ code: "", name: "" });
            create.reset();
        }
    }, [open]);

    return (
        <Sheet open={open} onOpenChange={(o) => !o && onClose()}>
            <SheetContent>
                <form
                    className="flex h-full flex-col"
                    onSubmit={(e) => {
                        e.preventDefault();
                        create.mutate({ data: form }, { onSuccess: () => (toast.success("Индекс создан"), onClose()) });
                    }}
                >
                    <SheetHeader>
                        <SheetTitle>Новый индекс</SheetTitle>
                        <SheetDescription>Код используется в ставке продукта «индекс + маржа».</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={create.error instanceof ApiError && [400, 422].includes(create.error.status) ? null : create.error} />
                        <div className="flex flex-col gap-4">
                            <Field label="Код" htmlFor="index-code" error={errors.code}>
                                <Input id="index-code" className="font-mono" value={form.code} onChange={(e) => setForm({ ...form, code: e.target.value })} />
                            </Field>
                            <Field label="Название" htmlFor="index-name" error={errors.name}>
                                <Input id="index-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                            </Field>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={create.isPending}>
                            Создать
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}
