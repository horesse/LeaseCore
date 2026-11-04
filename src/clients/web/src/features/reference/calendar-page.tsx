import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Sheet, SheetBody, SheetContent, SheetDescription, SheetFooter, SheetHeader, SheetTitle } from "@/components/ui/sheet";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { DateInput } from "@/components/common/date-input";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { formatDate, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import type { CalendarDayDto as CalendarDay, CalendarDayKind } from "@/api/generated/model";
import { useCalendarList } from "@/api/generated/production-calendar/production-calendar";
import { useCalendarMutations } from "./api";

const kindLabels: Record<CalendarDayKind, string> = { Holiday: "Выходной", WorkingDay: "Рабочий по переносу" };

const weekday = (iso: string) => new Date(`${iso}T00:00:00`).toLocaleDateString("ru-RU", { weekday: "short" });

/**
 * REF-5: the production calendar of Belarus. Only the days that differ from the plain week are listed; schedules move a
 * payment that falls on a day off to the next working day by it (SCH-5).
 */
export function CalendarPage() {
    const search = useSearch({ from: "/reference/calendar" }) as { year?: number };
    const navigate = useNavigate();
    const { has } = useSession();
    const year = search.year ?? new Date().getFullYear();
    const days = useCalendarList({ year });
    const [editing, setEditing] = React.useState<CalendarDay | "new" | null>(null);
    const admin = has(Permissions.ReferenceWrite);

    return (
        <>
            <Breadcrumbs items={[{ label: "НСИ" }, { label: "Производственный календарь" }]} />
            <PageTitle title="Производственный календарь">{admin && <Button onClick={() => setEditing("new")}>Отметить день</Button>}</PageTitle>
            <div className="flex flex-col gap-3 px-6 pb-6">
                <div className="flex items-center gap-2">
                    <NativeSelect aria-label="Год" className="w-[120px]" value={String(year)} onChange={(e) => void navigate({ to: ".", search: { year: Number(e.target.value) } as never, replace: true })}>
                        {Array.from({ length: 5 }, (_, i) => new Date().getFullYear() - 1 + i).map((y) => (
                            <option key={y}>{y}</option>
                        ))}
                    </NativeSelect>
                    <span className="text-[13px] text-muted-foreground">
                        Суббота и воскресенье выходные, остальные дни рабочие, если ниже не сказано иное.{admin && " Нажмите на день, чтобы изменить или убрать его."}
                    </span>
                </div>
                {days.error ? (
                    <ErrorBanner error={days.error} />
                ) : (
                    <Table aria-label="Дни календаря">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-36">Дата</TableHead>
                                <TableHead className="w-20">День</TableHead>
                                <TableHead className="w-48">Что</TableHead>
                                <TableHead>Название</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {days.isLoading
                                ? [0, 1, 2].map((i) => (
                                      <TableRow key={i}>
                                          <TableCell colSpan={4}>
                                              <Skeleton className="h-5" />
                                          </TableCell>
                                      </TableRow>
                                  ))
                                : (days.data ?? []).map((d) => (
                                      <TableRow
                                          key={d.date}
                                          className={admin ? "cursor-pointer hover:bg-zinc-50" : undefined}
                                          onClick={admin ? () => setEditing(d) : undefined}
                                      >
                                          <TableCell className="tabular">{formatDate(d.date)}</TableCell>
                                          <TableCell className="text-muted-foreground">{weekday(d.date)}</TableCell>
                                          <TableCell>
                                              <Badge variant={d.kind === "Holiday" ? "warning" : "outline"}>{kindLabels[d.kind]}</Badge>
                                          </TableCell>
                                          <TableCell>{d.name}</TableCell>
                                      </TableRow>
                                  ))}
                        </TableBody>
                    </Table>
                )}
                {!days.isLoading && (days.data ?? []).length === 0 && <EmptyState title={`В ${year} году отмеченных дней нет`}>Все дни идут по обычной неделе.</EmptyState>}
            </div>
            <DaySheet day={editing} onClose={() => setEditing(null)} />
        </>
    );
}

function DaySheet({ day, onClose }: { day: CalendarDay | "new" | null; onClose: () => void }) {
    const { set, remove } = useCalendarMutations();
    const [form, setForm] = React.useState<CalendarDay>({ date: today(), kind: "Holiday", name: "" });
    const errors = set.error instanceof ApiError ? set.error.fieldErrors : {};
    const isNew = day === "new";

    React.useEffect(() => {
        if (day) {
            setForm(day === "new" ? { date: today(), kind: "Holiday", name: "" } : day);
            set.reset();
            remove.reset();
        }
    }, [day]);

    const submit = (e: React.FormEvent) => {
        e.preventDefault();
        set.mutate({ date: form.date, data: { kind: form.kind, name: form.name } }, { onSuccess: () => (toast.success("День сохранён"), onClose()) });
    };

    return (
        <Sheet open={!!day} onOpenChange={(open) => !open && onClose()}>
            <SheetContent>
                <form onSubmit={submit} className="flex h-full flex-col">
                    <SheetHeader>
                        <SheetTitle>{isNew ? "Отметить день" : `День ${formatDate(form.date)}`}</SheetTitle>
                        <SheetDescription>Праздник в будний день или рабочая суббота по переносу. Новые графики сразу учитывают изменение.</SheetDescription>
                    </SheetHeader>
                    <SheetBody>
                        <ErrorBanner error={set.error instanceof ApiError && [400, 422].includes(set.error.status) ? null : set.error} />
                        <ErrorBanner error={remove.error} />
                        <div className="flex flex-col gap-4">
                            <Field label="Дата" htmlFor="day-date" error={errors.date}>
                                <DateInput id="day-date" className="w-full" disabled={!isNew} value={form.date} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                            </Field>
                            <Field label="Что" htmlFor="day-kind" error={errors.kind}>
                                <NativeSelect id="day-kind" value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value as CalendarDayKind })}>
                                    <option value="Holiday">Выходной (праздник или перенос)</option>
                                    <option value="WorkingDay">Рабочий по переносу (суббота или воскресенье)</option>
                                </NativeSelect>
                            </Field>
                            <Field label="Название" htmlFor="day-name" error={errors.name}>
                                <Input id="day-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
                            </Field>
                        </div>
                    </SheetBody>
                    <SheetFooter>
                        {!isNew && (
                            <Button
                                variant="outline"
                                className="mr-auto border-red-200 text-red-600 hover:bg-red-50 hover:text-red-700"
                                pending={remove.isPending}
                                onClick={() =>
                                    remove.mutate({ date: form.date }, {
                                        onSuccess: () => (toast.success(`${formatDate(form.date)} убран из календаря`), onClose()),
                                    })
                                }
                            >
                                Убрать из календаря
                            </Button>
                        )}
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={set.isPending}>
                            Сохранить
                        </Button>
                    </SheetFooter>
                </form>
            </SheetContent>
        </Sheet>
    );
}
