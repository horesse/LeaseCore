import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useNavigate, useSearch } from "@tanstack/react-router";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import type { CalendarDayDto as CalendarDay, CalendarDayKind } from "@/api/generated/model";
import { useCalendarList } from "@/api/generated/production-calendar/production-calendar";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { DateInput } from "@/components/common/date-input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageHeader } from "@/components/common/page-header";
import { formatDate, today } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { cn } from "@/lib/utils";
import { ChoiceCard, Note } from "@/components/common/detail-ui";
import { NsiLayout } from "./nsi-layout";
import { useCalendarMutations } from "./api";

const MONTHS = ["Январь", "Февраль", "Март", "Апрель", "Май", "Июнь", "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"];
const WEEK = ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"];
const WEEKDAYS = ["воскресенье", "понедельник", "вторник", "среда", "четверг", "пятница", "суббота"];

const pad = (n: number) => String(n).padStart(2, "0");
const iso = (year: number, month: number, day: number) => `${year}-${pad(month + 1)}-${pad(day)}`;
const weekday = (date: string) => new Date(`${date}T00:00:00Z`).getUTCDay();

interface Month {
    name: string;
    work: number;
    cells: ({ date: string; day: number; weekend: boolean; mark?: CalendarDay } | null)[];
}

/** The year as twelve months of weeks from Monday, each day with what the calendar says of it. */
function buildYear(year: number, marks: Map<string, CalendarDay>) {
    let total = 0;
    const months: Month[] = MONTHS.map((name, m) => {
        const lead = (new Date(Date.UTC(year, m, 1)).getUTCDay() + 6) % 7;
        const length = new Date(Date.UTC(year, m + 1, 0)).getUTCDate();
        const cells: Month["cells"] = Array.from({ length: lead }, () => null);
        let work = 0;
        for (let d = 1; d <= length; d++) {
            const date = iso(year, m, d);
            const weekend = (lead + d - 1) % 7 >= 5;
            const mark = marks.get(date);
            if (mark ? mark.kind === "WorkingDay" : !weekend) work++;
            cells.push({ date, day: d, weekend, mark });
        }
        total += work;
        return { name, work, cells };
    });
    return { months, total };
}

const kindLabel: Record<CalendarDayKind, string> = { Holiday: "Выходной", WorkingDay: "Рабочий день" };

/**
 * Design R3 «Производственный календарь» (REF-5): the year with the days that differ from the plain week, holidays and
 * days off moved by a transfer in orange, working Saturdays in blue. Schedules move payment dates off days off by it
 * (SCH-4); a day not marked follows the week.
 */
export function CalendarPage() {
    const search = useSearch({ from: "/reference/calendar" }) as { year?: number };
    const navigate = useNavigate();
    const year = search.year ?? Number(today().slice(0, 4));
    const days = useCalendarList({ year });
    const { has } = useSession();
    const admin = has(Permissions.ReferenceWrite);
    const [editing, setEditing] = React.useState<{ date: string; mark?: CalendarDay } | null>(null);
    const marks = React.useMemo(() => new Map((days.data ?? []).map((d) => [d.date, d])), [days.data]);
    const { months, total } = React.useMemo(() => buildYear(year, marks), [year, marks]);
    const now = today();
    const setYear = (y: number) => void navigate({ to: ".", search: { year: y } as never, replace: true });
    const open = (date: string) => admin && setEditing({ date, mark: marks.get(date) });

    return (
        <NsiLayout active="calendar">
            <PageHeader
                crumbs={[{ label: "НСИ" }, { label: "Производственный календарь" }]}
                title={
                    <span className="flex items-center gap-3.5">
                        Производственный календарь
                        <span className="flex h-8 items-center border text-sm">
                            <button type="button" aria-label="Предыдущий год" className="flex size-8 items-center justify-center text-zinc-700" onClick={() => setYear(year - 1)}>
                                <ChevronLeft className="size-4" aria-hidden />
                            </button>
                            <span className="px-2 font-semibold tracking-normal tabular-nums" data-testid="calendar-year">
                                {year}
                            </span>
                            <button type="button" aria-label="Следующий год" className="flex size-8 items-center justify-center text-zinc-700" onClick={() => setYear(year + 1)}>
                                <ChevronRight className="size-4" aria-hidden />
                            </button>
                        </span>
                    </span>
                }
                actions={admin && <Button onClick={() => setEditing({ date: year === Number(now.slice(0, 4)) ? now : iso(year, 0, 1) })}>Отметить день</Button>}
            />
            <div className="flex flex-wrap items-center gap-6 text-[13px] text-zinc-700">
                <Legend className="border border-amber-300 bg-amber-100">Праздник или перенесённый выходной</Legend>
                <Legend className="border border-blue-300 bg-blue-100">Рабочая суббота</Legend>
                <Legend className="bg-zinc-100">Выходной</Legend>
                <Legend className="border-2 border-foreground">Сегодня</Legend>
            </div>
            <ErrorBanner error={days.error} />
            {days.isLoading ? (
                <Skeleton className="h-[600px]" />
            ) : (
                <div className="grid grid-cols-[minmax(0,1fr)_300px] items-start gap-6">
                    <div className="grid grid-cols-[repeat(auto-fill,minmax(196px,1fr))] gap-x-[18px] gap-y-[22px]">
                        {months.map((m) => (
                            <div key={m.name} className="flex flex-col gap-1.5">
                                <div className="flex items-baseline justify-between">
                                    <span className="text-[13px] font-semibold">{m.name}</span>
                                    <span className="text-[11px] text-muted-foreground">{m.work} раб.</span>
                                </div>
                                <div className="grid grid-cols-[repeat(7,26px)] gap-0.5 text-[11px] text-muted-foreground">
                                    {WEEK.map((w) => (
                                        <span key={w} className="flex h-6 w-[26px] items-center justify-center">
                                            {w}
                                        </span>
                                    ))}
                                    {m.cells.map((c, i) =>
                                        c === null ? (
                                            <span key={`e${i}`} />
                                        ) : (
                                            <button
                                                key={c.date}
                                                type="button"
                                                title={c.mark?.name}
                                                aria-label={`${formatDate(c.date)}${c.mark ? `, ${c.mark.name}` : ""}`}
                                                disabled={!admin}
                                                onClick={() => open(c.date)}
                                                className={cn(
                                                    "flex h-6 w-[26px] items-center justify-center text-xs tabular-nums disabled:cursor-default",
                                                    c.mark?.kind === "Holiday"
                                                        ? "bg-amber-100 font-semibold text-amber-800"
                                                        : c.mark?.kind === "WorkingDay"
                                                          ? "bg-blue-100 font-semibold text-blue-800"
                                                          : c.weekend
                                                            ? "bg-zinc-100 text-muted-foreground"
                                                            : "text-foreground",
                                                    c.date === now && "border-2 border-foreground font-semibold",
                                                    admin && "hover:ring-1 hover:ring-zinc-400",
                                                )}
                                            >
                                                {c.day}
                                            </button>
                                        ),
                                    )}
                                </div>
                            </div>
                        ))}
                    </div>
                    <aside className="flex flex-col gap-3.5">
                        <div className="grid grid-cols-2 gap-2.5">
                            <Stat label="Рабочих дней" value={total} />
                            <Stat label="Отмечено дней" value={days.data?.length ?? 0} />
                        </div>
                        <div className="overflow-hidden border bg-card">
                            <h2 className="border-b px-4 py-3 text-sm font-semibold">Отмеченные дни</h2>
                            <ul aria-label="Отмеченные дни">
                                {(days.data ?? []).map((d) => (
                                    <li key={d.date} className="border-b last:border-b-0">
                                        <button type="button" disabled={!admin} onClick={() => open(d.date)} className="flex w-full items-start gap-2.5 px-4 py-[9px] text-left hover:bg-zinc-50 disabled:cursor-default disabled:hover:bg-transparent">
                                            <span className="w-[46px] shrink-0 text-[13px] font-medium tabular-nums">{formatDate(d.date).slice(0, 5)}</span>
                                            <span className="flex min-w-0 flex-col gap-0.5">
                                                <span className="text-[13px]">{d.name}</span>
                                                <span className={cn("text-xs", d.kind === "Holiday" ? "text-amber-800" : "text-blue-800")}>{kindLabel[d.kind]}</span>
                                            </span>
                                        </button>
                                    </li>
                                ))}
                                {days.data?.length === 0 && <li className="px-4 py-3 text-[13px] text-muted-foreground">В {year} году дней не отмечено: все идут по обычной неделе.</li>}
                            </ul>
                        </div>
                        <p className="text-xs text-muted-foreground">Календарь сдвигает даты платежей с выходных и праздников (SCH-4). Неотмеченные дни идут по обычной неделе.</p>
                    </aside>
                </div>
            )}
            <DayModal day={editing} onClose={() => setEditing(null)} />
        </NsiLayout>
    );
}

function Legend({ className, children }: { className: string; children: React.ReactNode }) {
    return (
        <span className="flex items-center gap-1.5">
            <span className={cn("size-3.5 ", className)} aria-hidden />
            {children}
        </span>
    );
}

function Stat({ label, value }: { label: string; value: number }) {
    return (
        <div className="border bg-card px-3.5 py-3">
            <div className="text-xs text-muted-foreground">{label}</div>
            <div className="text-[22px] font-semibold tabular-nums">{value}</div>
        </div>
    );
}

/**
 * Design R3DayModal «Отметить день»: a day off on a weekday (a holiday or a transfer) or a working Saturday or Sunday,
 * with its name. A marked day can be taken out of the calendar, and then follows the week again.
 */
function DayModal({ day, onClose }: { day: { date: string; mark?: CalendarDay } | null; onClose: () => void }) {
    const toast = useToast();
    const { set, remove } = useCalendarMutations();
    const [form, setForm] = React.useState({ date: "", kind: "Holiday" as CalendarDayKind, name: "" });
    const errors = set.error instanceof ApiError ? set.error.fieldErrors : {};

    React.useEffect(() => {
        if (day) {
            const weekend = [0, 6].includes(weekday(day.date));
            setForm({ date: day.date, kind: day.mark?.kind ?? (weekend ? "WorkingDay" : "Holiday"), name: day.mark?.name ?? "" });
            set.reset();
            remove.reset();
        }
    }, [day]);

    const submit = () =>
        set.mutate(
            { date: form.date, data: { kind: form.kind, name: form.name } },
            { onSuccess: () => (toast.success(`${formatDate(form.date)} отмечен в календаре`), onClose()) },
        );
    const marked = day?.mark && day.mark.date === form.date;

    return (
        <EditDrawer
            open={!!day}
            onClose={onClose}
            title={marked ? formatDate(form.date) : "Отметить день"}
            description={marked ? day?.mark?.name : undefined}
            onSubmit={submit}
            footer={
                <>
                    {marked && (
                        <Button
                            type="button"
                            variant="outline"
                            className="mr-auto"
                            pending={remove.isPending}
                            onClick={() => remove.mutate({ date: form.date }, { onSuccess: () => (toast.success(`${formatDate(form.date)} убран из календаря`), onClose()) })}
                        >
                            Убрать из календаря
                        </Button>
                    )}
                    <Button type="button" variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={set.isPending} disabled={!form.date || !form.name.trim()}>
                        Сохранить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={(set.error instanceof ApiError && Object.keys(errors).length > 0 ? null : set.error) ?? remove.error} />
            <Field label="Дата" htmlFor="day-date" error={errors.date}>
                <div className="relative">
                    <DateInput id="day-date" value={form.date} disabled={!!marked} onValueChange={(v) => setForm({ ...form, date: v ?? "" })} />
                    {form.date && <span className="pointer-events-none absolute top-2 left-[104px] text-sm text-muted-foreground">· {WEEKDAYS[weekday(form.date)]}</span>}
                </div>
            </Field>
            <div className="flex flex-col gap-2">
                <span className="text-sm font-medium">Что за день</span>
                {errors.kind && (
                    <p role="alert" className="text-xs text-destructive">
                        {errors.kind.join(" ")}
                    </p>
                )}
                <div className="grid grid-cols-2 gap-2.5">
                    <ChoiceCard name="day-kind" checked={form.kind === "Holiday"} onSelect={() => setForm({ ...form, kind: "Holiday" })}>
                        <b className="font-semibold">Выходной</b>
                        <span className="text-muted-foreground">праздник или перенос</span>
                    </ChoiceCard>
                    <ChoiceCard name="day-kind" checked={form.kind === "WorkingDay"} onSelect={() => setForm({ ...form, kind: "WorkingDay" })}>
                        <b className="font-semibold">Рабочий день</b>
                        <span className="text-muted-foreground">рабочая суббота</span>
                    </ChoiceCard>
                </div>
            </div>
            <Field label="Название" htmlFor="day-name" error={errors.name}>
                <Input id="day-name" placeholder="Например: Перенос с 03.01" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
            </Field>
            <Note>
                Графики, которые считаются после сохранения (новые заявления, договоры и допсоглашения), сдвинут платежи с этого дня по правилам своих продуктов. Уже
                подписанные графики не меняются.
            </Note>
        </EditDrawer>
    );
}
