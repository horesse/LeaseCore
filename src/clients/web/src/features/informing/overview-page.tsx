import * as React from "react";
import { Link, useNavigate, useSearch } from "@tanstack/react-router";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { NativeSelect } from "@/components/ui/native-select";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { formatDate } from "@/lib/format";
import { cn } from "@/lib/utils";
import type { LetterRow, OverviewBatch, OverviewDto } from "@/api/generated/model";
import { plural, useLetterMutations, useOverview } from "./api";
import { useCanManageInforming } from "./subscriptions-page";

export interface OverviewSearch {
    days?: 7 | 90;
}

const months = ["январе", "феврале", "марте", "апреле", "мае", "июне", "июле", "августе", "сентябре", "октябре", "ноябре", "декабре"];

function Stat({ label, value, note, alert }: { label: string; value: React.ReactNode; note: React.ReactNode; alert?: boolean }) {
    return (
        <div className={cn("flex flex-col gap-1.5 rounded-xl border bg-card px-4 py-3.5", alert && "border-orange-200 bg-orange-50")}>
            <span className={cn("text-xs text-muted-foreground", alert && "text-orange-800")}>{label}</span>
            <span className={cn("text-2xl font-semibold tracking-tight tabular-nums", alert && "text-orange-700")}>{value}</span>
            <span className={cn("text-xs text-muted-foreground", alert && "text-orange-800")}>{note}</span>
        </div>
    );
}

function Panel({ title, link, children, className }: { title: React.ReactNode; link?: React.ReactNode; children: React.ReactNode; className?: string }) {
    return (
        <section className={cn("flex flex-col gap-3 rounded-xl border bg-card p-4", className)} aria-label={typeof title === "string" ? title : undefined}>
            <div className="flex items-center justify-between gap-3">
                <h2 className="text-sm font-semibold">{title}</h2>
                {link}
            </div>
            {children}
        </section>
    );
}

const percent = (part: number, whole: number) => (whole === 0 ? "—" : `${((part / whole) * 100).toLocaleString("ru-RU", { maximumFractionDigits: 1 })} %`);

/** «на 8 % больше, чем в сентябре» for 30 days; «за прошлые 7 дней» otherwise. */
function change(o: OverviewDto): string {
    const before = o.days === 30 ? `в ${months[(new Date().getMonth() + 11) % 12]}` : `за прошлые ${o.days} ${plural(o.days, "день", "дня", "дней")}`;
    if (o.previousLetters === 0) return o.letters === 0 ? "писем не было" : `${before} писем не было`;
    const diff = Math.round(((o.letters - o.previousLetters) / o.previousLetters) * 100);
    if (diff === 0) return `столько же, сколько ${before}`;
    return `на ${Math.abs(diff)} % ${diff > 0 ? "больше" : "меньше"}, чем ${before}`;
}

/** «сегодня 18:00», «завтра 09:00», «13.10 09:00». */
function when(iso: string): string {
    const at = new Date(iso);
    const day = new Date(at.getFullYear(), at.getMonth(), at.getDate());
    const now = new Date();
    const diff = Math.round((day.getTime() - new Date(now.getFullYear(), now.getMonth(), now.getDate()).getTime()) / 86_400_000);
    const time = at.toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" });
    const date = diff === 0 ? "сегодня" : diff === 1 ? "завтра" : at.toLocaleDateString("ru-RU", { day: "2-digit", month: "2-digit" });
    return `${date} ${time}`;
}

function Chart({ overview }: { overview: OverviewDto }) {
    const days = overview.byDay;
    const max = Math.max(1, ...days.map((d) => d.delivered + d.failed));
    const width = 640;
    const height = 170;
    const step = width / days.length;
    const bar = Math.max(2, step * 0.72);
    const today = days.length - 1;
    return (
        <div className="flex flex-col gap-2">
            <svg viewBox={`0 0 ${width} ${height}`} width="100%" height={height} role="img" aria-label="Письма по дням" preserveAspectRatio="none">
                {days.map((d, i) => {
                    const total = d.delivered + d.failed;
                    const h = (total / max) * (height - 4);
                    const failed = (d.failed / max) * (height - 4);
                    const x = i * step + (step - bar) / 2;
                    return (
                        <g key={d.date}>
                            <title>{`${formatDate(d.date)}: доставлено ${d.delivered}, не доставлено ${d.failed}`}</title>
                            <rect x={x} y={height - h + failed} width={bar} height={Math.max(0, h - failed)} rx={1.5} className={i === today ? "fill-zinc-400" : "fill-zinc-900"} />
                            {d.failed > 0 && <rect x={x} y={height - h} width={bar} height={failed} rx={1.5} className="fill-orange-600" />}
                        </g>
                    );
                })}
            </svg>
            <div className="flex justify-between text-xs text-muted-foreground">
                <span>{days[0] && formatDate(days[0].date).slice(0, 5)}</span>
                <span>Сегодняшний день серым: он ещё идёт</span>
                <span>{days[today] && formatDate(days[today].date).slice(0, 5)}</span>
            </div>
        </div>
    );
}

function batchLabel(b: OverviewBatch): string {
    return b.batch ? "пакет" : "срочные и повторы";
}

function FailedRow({ letter }: { letter: LetterRow }) {
    const canManage = useCanManageInforming();
    const { resend } = useLetterMutations();
    const noAddress = letter.status === "Skipped";
    return (
        <li className="flex items-center justify-between gap-3 border-b py-2.5 last:border-b-0">
            <div className="flex min-w-0 flex-col gap-0.5">
                <span className="truncate text-[13px]">
                    {letter.clientName} · {letter.subscriptionName}
                </span>
                <span className="truncate text-xs text-muted-foreground">{noAddress ? "У клиента не указана почта" : (letter.reason ?? "Почтовый сервер не принял письмо")}</span>
            </div>
            {noAddress ? (
                <Button variant="outline" size="sm" asChild>
                    <Link to="/informing/letters" search={{ letter: letter.id }}>
                        Указать почту
                    </Link>
                </Button>
            ) : canManage ? (
                <Button variant="outline" size="sm" pending={resend.isPending && resend.variables?.id === letter.id} onClick={() => resend.mutate({ id: letter.id }, { onSuccess: () => toast.success("Письмо снова в очереди") })}>
                    Повторить
                </Button>
            ) : (
                <Button variant="outline" size="sm" asChild>
                    <Link to="/informing/letters" search={{ letter: letter.id }}>
                        Открыть
                    </Link>
                </Button>
            )}
        </li>
    );
}

/** Design I0 «Обзор»: what informing did over a period, what goes next and what needs a person. */
export function OverviewPage() {
    const search = useSearch({ strict: false }) as OverviewSearch;
    const navigate = useNavigate();
    const canManage = useCanManageInforming();
    const days = search.days ?? 30;
    const overview = useOverview(days);
    const o = overview.data;

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Информирование" }, { label: "Обзор" }]}
                title="Обзор"
                actions={
                    <>
                        <NativeSelect
                            aria-label="Период"
                            className="w-32"
                            value={days}
                            onChange={(e) => void navigate({ to: "/informing", search: { days: e.target.value === "30" ? undefined : (Number(e.target.value) as 7 | 90) } })}
                        >
                            <option value={7}>7 дней</option>
                            <option value={30}>30 дней</option>
                            <option value={90}>90 дней</option>
                        </NativeSelect>
                        {canManage && (
                            <Button asChild>
                                <Link to="/informing/subscriptions/new">
                                    Новая подписка
                                </Link>
                            </Button>
                        )}
                    </>
                }
            />
            <ErrorBanner error={overview.error} />
            {!o ? (
                <div className="grid grid-cols-5 gap-3">
                    {Array.from({ length: 5 }, (_, i) => (
                        <Skeleton key={i} className="h-24" />
                    ))}
                </div>
            ) : (
                <>
                    <div className="grid grid-cols-[repeat(auto-fit,minmax(180px,1fr))] gap-3">
                        <Stat label={`Отправлено за ${o.days} ${plural(o.days, "день", "дня", "дней")}`} value={o.letters.toLocaleString("ru-RU")} note={change(o)} />
                        <Stat label="Доставлено" value={percent(o.delivered, o.letters)} note={`${o.delivered.toLocaleString("ru-RU")} ${plural(o.delivered, "письмо", "письма", "писем")}`} />
                        <Stat label="Пропущено" value={o.skipped.toLocaleString("ru-RU")} note="условие не выполнено или нет почты" />
                        <Stat label="В очереди" value={o.queued.toLocaleString("ru-RU")} note={o.nextBatchAt ? `пакет уйдёт ${when(o.nextBatchAt)}` : "пакетов по расписанию нет"} />
                        <Stat label="Не доставлено" value={o.failing.toLocaleString("ru-RU")} note={o.failing > 0 ? "нужно исправить адрес или повторить" : "всё дошло"} alert={o.failing > 0} />
                    </div>
                    <div className="grid grid-cols-[minmax(0,1.7fr)_minmax(0,1fr)] gap-4 max-xl:grid-cols-1">
                        <Panel
                            title="Письма по дням"
                            link={
                                <div className="flex items-center gap-3 text-xs text-muted-foreground">
                                    <span className="flex items-center gap-1.5">
                                        <i className="size-2 rounded-[2px] bg-zinc-900" /> доставлено
                                    </span>
                                    <span className="flex items-center gap-1.5">
                                        <i className="size-2 rounded-[2px] bg-orange-600" /> не доставлено
                                    </span>
                                </div>
                            }
                        >
                            <Chart overview={o} />
                        </Panel>
                        <Panel
                            title="Ближайшие отправки"
                            link={
                                <Link to="/informing/settings" className="text-xs text-muted-foreground underline">
                                    Расписание
                                </Link>
                            }
                        >
                            {o.upcoming.length === 0 ? (
                                <p className="text-[13px] text-muted-foreground">В очереди нет писем.</p>
                            ) : (
                                <ul className="flex flex-col" aria-label="Ближайшие отправки">
                                    {o.upcoming.map((b) => (
                                        <li key={b.at} className="flex items-center justify-between gap-3 border-b py-2.5 text-[13px] last:border-b-0">
                                            <span>
                                                <b className="font-medium">{when(b.at)}</b> · {batchLabel(b)}
                                            </span>
                                            <span className="tabular-nums">{b.letters}</span>
                                        </li>
                                    ))}
                                </ul>
                            )}
                            <p className="text-xs text-muted-foreground">Срочные письма уходят сразу, остальные собираются в пакет.</p>
                        </Panel>
                    </div>
                    <div className="grid grid-cols-2 gap-4 max-xl:grid-cols-1">
                        <Panel
                            title={`Не дошло до клиента · ${o.failed.length}`}
                            link={
                                <Link to="/informing/letters" search={{ status: "Failed" }} className="text-xs text-muted-foreground underline">
                                    Все в журнале
                                </Link>
                            }
                        >
                            {o.failed.length === 0 ? (
                                <p className="text-[13px] text-muted-foreground">Все письма дошли до почтовых серверов клиентов.</p>
                            ) : (
                                <ul className="flex flex-col" aria-label="Не дошло до клиента">
                                    {o.failed.map((l) => (
                                        <FailedRow key={l.id} letter={l} />
                                    ))}
                                </ul>
                            )}
                        </Panel>
                        <Panel
                            title={`Подписки за ${o.days} ${plural(o.days, "день", "дня", "дней")}`}
                            link={
                                <Link to="/informing/subscriptions" className="text-xs text-muted-foreground underline">
                                    Все подписки
                                </Link>
                            }
                        >
                            {o.subscriptions.length === 0 ? (
                                <p className="text-[13px] text-muted-foreground">За период писем не было.</p>
                            ) : (
                                <ul className="flex flex-col gap-2.5" aria-label="Подписки за период">
                                    {o.subscriptions.map((s) => {
                                        const top = o.subscriptions[0].letters || 1;
                                        return (
                                            <li key={s.id} className="grid grid-cols-[minmax(0,1.3fr)_minmax(0,1.6fr)_48px_48px] items-center gap-3 text-[13px]">
                                                <Link to="/informing/subscriptions/$subscriptionId" params={{ subscriptionId: String(s.id) }} className="truncate hover:underline">
                                                    {s.name}
                                                </Link>
                                                <span className="h-1.5 overflow-hidden rounded-full bg-zinc-100">
                                                    <span className="block h-full rounded-full bg-zinc-900" style={{ width: `${(s.letters / top) * 100}%` }} />
                                                </span>
                                                <span className="text-right tabular-nums">{s.letters.toLocaleString("ru-RU")}</span>
                                                <span className="text-right text-xs text-muted-foreground tabular-nums">{percent(s.delivered, s.letters)}</span>
                                            </li>
                                        );
                                    })}
                                </ul>
                            )}
                            <p className="text-xs text-muted-foreground">
                                Справа доля доставленных писем. {o.subscriptionCount - o.enabledCount} {plural(o.subscriptionCount - o.enabledCount, "подписка", "подписки", "подписок")} из{" "}
                                {o.subscriptionCount} {o.subscriptionCount - o.enabledCount === 1 ? "выключена" : "выключены"}.
                            </p>
                        </Panel>
                    </div>
                </>
            )}
        </PageBody>
    );
}
