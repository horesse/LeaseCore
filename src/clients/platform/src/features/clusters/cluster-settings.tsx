import * as React from "react";
import { Link } from "@tanstack/react-router";
import { Pencil } from "lucide-react";
import { toast } from "sonner";
import { useClusterSettingsGet, useClusterSettingsSet } from "@/api/generated/clusters/clusters";
import type { AdviceDto, AdviceLevel, ClusterSettingDto, ClusterTuningDto, DatabaseLoadDto } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { NativeSelect } from "@/components/ui/native-select";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EMPTY, formatBytes, formatNumber, minskParts } from "@/lib/format";
import { Bar, FillBox, Pill, percentOf } from "./cluster-parts";

/** A changed setting refreshes the tab (the server's values and the advice) and the journal. */
function useRefresh(clusterId: string) {
    const invalidate = useInvalidate();
    return () => invalidate(`/api/clusters/${clusterId}`, "/api/journal");
}

const adviceLevels: Record<AdviceLevel, { name: string; tone: "red" | "amber" | "blue" }> = {
    Critical: { name: "Критично", tone: "red" },
    Warning: { name: "Внимание", tone: "amber" },
    Info: { name: "Совет", tone: "blue" },
};

const memoryUnits = ["B", "kB", "MB", "GB", "TB"];
const timeUnits = ["us", "ms", "s", "min", "h", "d"];

/** What to type into the value: «256MB» for memory, «30s» for time, the current value otherwise. */
function placeholderOf(setting: ClusterSettingDto) {
    const own = setting.unit?.replace(/^[\d.]+/, "") ?? null;
    if (own && memoryUnits.includes(own)) return "например 256MB";
    if (own && timeUnits.includes(own)) return "например 30s";
    return setting.value;
}

/** «от 1 до 262143 · 8kB» from the server's own limits. */
function rangeOf(setting: ClusterSettingDto) {
    if (setting.min == null || setting.max == null) return null;
    return `от ${formatNumber(setting.min)} до ${formatNumber(setting.max)}${setting.unit ? ` · в единицах ${setting.unit}` : ""}`;
}

const deadShare = (d: DatabaseLoadDto) => (d.deadRows != null && d.liveRows != null && d.deadRows + d.liveRows > 0 ? (d.deadRows / (d.deadRows + d.liveRows)) * 100 : null);

const percent = (value: number) => `${formatNumber(Math.round(value * 10) / 10)} %`;

const milliseconds = (value: number) => `${formatNumber(value >= 10 ? Math.round(value) : Math.round(value * 10) / 10)} мс`;

/** The settings in the order the platform sends them, a heading per group. */
function groupsOf(settings: ClusterSettingDto[]) {
    const groups: { group: string; settings: ClusterSettingDto[] }[] = [];
    for (const s of settings) {
        const last = groups.find((g) => g.group === s.group);
        if (last) last.settings.push(s);
        else groups.push({ group: s.group, settings: [s] });
    }
    return groups;
}

function TableSection({ title, aside, children }: { title: string; aside?: React.ReactNode; children: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-3">
            <header className="flex items-baseline justify-between">
                <h2 className="text-sm font-semibold">{title}</h2>
                {aside}
            </header>
            {children}
        </section>
    );
}

/** C2 «Параметры»: the load of the server, what to change first, its PostgreSQL settings and the heavy databases and queries. */
export function ClusterSettings({ clusterId, canManage }: { clusterId: string; canManage: boolean }) {
    const tuning = useClusterSettingsGet(clusterId);
    const [editing, setEditing] = React.useState<ClusterSettingDto | null>(null);
    const data = tuning.data;

    if (tuning.error) return <ErrorBanner error={tuning.error} />;
    if (!data) {
        return (
            <div className="flex flex-col gap-4">
                <Skeleton className="h-28 rounded-xl" />
                <Skeleton className="h-96 rounded-xl" />
            </div>
        );
    }

    return (
        <>
            <Summary data={data} />
            {data.advice.length > 0 && <Advice clusterId={clusterId} advice={data.advice} canManage={canManage} />}
            <TableSection
                title="Настройки PostgreSQL"
                aside={<span className="text-xs text-muted-foreground">{data.writer === "CloudNativePG" ? "меняются через спецификацию CloudNativePG" : "меняются через ALTER SYSTEM"}</span>}
            >
                <Table>
                    <TableHeader>
                        <TableRow>
                            <TableHead className="w-64">Параметр</TableHead>
                            <TableHead>Зачем</TableHead>
                            <TableHead className="w-32">Сейчас</TableHead>
                            <TableHead className="w-32">По умолчанию</TableHead>
                            {canManage && <TableHead className="w-12" />}
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {groupsOf(data.settings).map((g) => (
                            <React.Fragment key={g.group}>
                                <TableRow className="bg-muted/50 hover:bg-muted/50">
                                    <TableCell colSpan={canManage ? 5 : 4} className="py-1.5 text-xs font-medium text-muted-foreground">
                                        {g.group}
                                    </TableCell>
                                </TableRow>
                                {g.settings.map((s) => (
                                    <TableRow key={s.name} data-setting={s.name}>
                                        <TableCell>
                                            <span className="flex flex-col items-start gap-1">
                                                <span className="font-mono text-xs">{s.name}</span>
                                                {(s.needsRestart || s.pendingRestart || s.setFromRegistry) && (
                                                    <span className="flex flex-wrap gap-1">
                                                        {s.pendingRestart ? (
                                                            <Pill tone="amber">ждёт перезапуска</Pill>
                                                        ) : (
                                                            s.needsRestart && <Pill tone="zinc">нужен перезапуск</Pill>
                                                        )}
                                                        {s.setFromRegistry && (
                                                            <Pill tone="blue" title={`Задано: ${s.setFromRegistry}`}>
                                                                задано из платформы
                                                            </Pill>
                                                        )}
                                                    </span>
                                                )}
                                            </span>
                                        </TableCell>
                                        <TableCell className="text-[13px] text-muted-foreground">{s.purpose}</TableCell>
                                        <TableCell className="font-mono text-xs font-medium">{s.display}</TableCell>
                                        <TableCell className="font-mono text-xs text-muted-foreground">{s.default}</TableCell>
                                        {canManage && (
                                            <TableCell>
                                                <Button size="icon" variant="ghost" className="size-7" aria-label={`Изменить ${s.name}`} onClick={() => setEditing(s)}>
                                                    <Pencil className="size-3.5" aria-hidden />
                                                </Button>
                                            </TableCell>
                                        )}
                                    </TableRow>
                                ))}
                            </React.Fragment>
                        ))}
                    </TableBody>
                </Table>
            </TableSection>
            <TableSection title="Нагрузка баз" aside={<span className="text-xs text-muted-foreground">по статистике сервера</span>}>
                {data.databases.length === 0 ? (
                    <EmptyState title="Баз на кластере нет" />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Арендатор</TableHead>
                                <TableHead className="text-right">Размер</TableHead>
                                <TableHead className="text-right">Соединения</TableHead>
                                <TableHead className="text-right">Транзакции</TableHead>
                                <TableHead className="text-right">Мёртвые строки</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {data.databases.map((d) => {
                                const dead = deadShare(d);
                                return (
                                    <TableRow key={d.database} data-database={d.database}>
                                        <TableCell>
                                            <span className="flex flex-col">
                                                {d.tenantId ? (
                                                    <Link to="/tenants/$id" params={{ id: d.tenantId }} className="font-medium hover:underline">
                                                        {d.tenantName ?? d.tenantId}
                                                    </Link>
                                                ) : (
                                                    <span className="font-medium">{EMPTY}</span>
                                                )}
                                                <span className="font-mono text-xs text-muted-foreground">{d.database}</span>
                                            </span>
                                        </TableCell>
                                        <TableCell className="text-right text-[13px] tabular-nums">{formatBytes(d.sizeBytes)}</TableCell>
                                        <TableCell className="text-right text-[13px] tabular-nums">{formatNumber(d.connections)}</TableCell>
                                        <TableCell className="text-right text-[13px] tabular-nums">{formatNumber(d.commits)}</TableCell>
                                        <TableCell className={dead != null && dead >= 20 ? "text-right text-[13px] text-amber-800 tabular-nums" : "text-right text-[13px] tabular-nums"}>
                                            {dead == null ? EMPTY : percent(dead)}
                                        </TableCell>
                                    </TableRow>
                                );
                            })}
                        </TableBody>
                    </Table>
                )}
            </TableSection>
            <TableSection title="Тяжёлые запросы" aside={data.statements && <span className="text-xs text-muted-foreground">по общему времени, pg_stat_statements</span>}>
                {data.statements == null ? (
                    <EmptyState title="Расширение pg_stat_statements не установлено">
                        <p>Без него сервер не считает время запросов. Его подключают в shared_preload_libraries и создают в базе postgres.</p>
                    </EmptyState>
                ) : data.statements.length === 0 ? (
                    <EmptyState title="Запросов в статистике пока нет" />
                ) : (
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-48">База</TableHead>
                                <TableHead>Запрос</TableHead>
                                <TableHead className="w-28 text-right">Вызовы</TableHead>
                                <TableHead className="w-32 text-right">Всего</TableHead>
                                <TableHead className="w-28 text-right">В среднем</TableHead>
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {data.statements.map((s, i) => (
                                <TableRow key={i}>
                                    <TableCell className="font-mono text-xs">{s.database}</TableCell>
                                    <TableCell className="max-w-0">
                                        <span className="line-clamp-2 font-mono text-xs break-all" title={s.query}>
                                            {s.query}
                                        </span>
                                    </TableCell>
                                    <TableCell className="text-right text-[13px] tabular-nums">{formatNumber(s.calls)}</TableCell>
                                    <TableCell className="text-right text-[13px] tabular-nums">{milliseconds(s.totalMs)}</TableCell>
                                    <TableCell className="text-right text-[13px] tabular-nums">{milliseconds(s.meanMs)}</TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                )}
            </TableSection>
            {editing && <SettingDialog clusterId={clusterId} setting={editing} open onOpenChange={(open) => !open && setEditing(null)} />}
        </>
    );
}

function Summary({ data }: { data: ClusterTuningDto }) {
    return (
        <section className="grid grid-cols-5 gap-3 rounded-xl border bg-card px-5 py-4" aria-label="Нагрузка сервера">
            <FillBox
                label="Подключения"
                value={formatNumber(data.connections)}
                max={formatNumber(data.maxConnections)}
                hint={<Bar percent={percentOf(data.connections, data.maxConnections)} label="Подключения" />}
            />
            <FillBox
                label="Доля чтений из кэша"
                value={data.cacheHit == null ? EMPTY : percent(data.cacheHit * 100)}
                hint={<span className="text-xs text-muted-foreground">{data.cacheHit == null ? "мало данных для оценки" : "хорошо от 99 %"}</span>}
            />
            <FillBox
                label="Временные файлы"
                value={formatBytes(data.tempBytes)}
                hint={<span className="text-xs text-muted-foreground">{formatNumber(data.tempFiles)} файлов</span>}
            />
            <FillBox
                label="Статистика с"
                value={data.statsSince ? minskParts(data.statsSince).date : EMPTY}
                hint={<span className="text-xs text-muted-foreground">{data.statsSince ? `в ${minskParts(data.statsSince).time}` : "сервер её не сбрасывал"}</span>}
            />
            <FillBox
                label="Как применяется"
                value={data.writer}
                hint={<span className="text-xs text-muted-foreground">{data.writer === "CloudNativePG" ? "через спецификацию кластера" : "в postgresql.auto.conf сервера"}</span>}
            />
        </section>
    );
}

function Advice({ clusterId, advice, canManage }: { clusterId: string; advice: AdviceDto[]; canManage: boolean }) {
    const refresh = useRefresh(clusterId);
    const apply = useClusterSettingsSet({ mutation: { onSuccess: refresh } });

    return (
        <section className="flex flex-col rounded-xl border bg-card" aria-label="Рекомендации">
            <header className="flex h-12 items-center border-b px-5">
                <h2 className="text-sm font-semibold">Рекомендации</h2>
            </header>
            <ul className="flex flex-col">
                {advice.map((a) => {
                    const level = adviceLevels[a.level];
                    const setting = a.setting;
                    return (
                        <li key={a.code} data-advice={a.code} className="flex items-start gap-4 border-b px-5 py-3.5 last:border-0">
                            <Pill tone={level.tone} className="mt-0.5">
                                {level.name}
                            </Pill>
                            <div className="flex min-w-0 grow flex-col gap-0.5 text-[13px]">
                                <span className="font-medium">{a.title}</span>
                                <span className="text-muted-foreground">{a.detail}</span>
                            </div>
                            {setting && a.value != null && canManage && (
                                <Button
                                    size="sm"
                                    variant="outline"
                                    pending={apply.isPending && apply.variables?.name === setting}
                                    onClick={() =>
                                        apply.mutate(
                                            { id: clusterId, name: setting, data: { value: a.value } },
                                            { onSuccess: (s) => toast.success(`${s.name} = ${s.display}${s.needsRestart ? ", нужен перезапуск" : ""}`) },
                                        )
                                    }
                                >
                                    Применить <span className="font-mono">{setting} = {a.value}</span>
                                </Button>
                            )}
                            {a.tenantId && (
                                <Button size="sm" variant="outline" asChild>
                                    <Link to="/tenants/$id" params={{ id: a.tenantId }}>
                                        Перенести компанию
                                    </Link>
                                </Button>
                            )}
                        </li>
                    );
                })}
            </ul>
            {apply.error && (
                <div className="border-t px-5 py-3">
                    <ErrorBanner error={apply.error} />
                </div>
            )}
        </section>
    );
}

/** A new value of one setting, or back to the server's default; the platform checks it against the server's limits. */
function SettingDialog({ clusterId, setting, open, onOpenChange }: { clusterId: string; setting: ClusterSettingDto; open: boolean; onOpenChange: (open: boolean) => void }) {
    const refresh = useRefresh(clusterId);
    const set = useClusterSettingsSet({ mutation: { onSuccess: refresh } });
    const choices = setting.type === "bool" ? ["on", "off"] : setting.choices;
    const [value, setValue] = React.useState(choices.length > 0 ? setting.value : "");
    const error = set.error?.fieldErrors.value;
    const range = rangeOf(setting);

    const save = (next: string | null) =>
        set.mutate(
            { id: clusterId, name: setting.name, data: { value: next } },
            {
                onSuccess: (s) => {
                    toast.success(`${s.name} = ${s.display}${s.needsRestart ? ", нужен перезапуск" : ""}`);
                    onOpenChange(false);
                },
            },
        );

    return (
        <Dialog open={open} onOpenChange={onOpenChange}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle className="font-mono">{setting.name}</DialogTitle>
                    <DialogDescription>
                        {setting.purpose} Сейчас <span className="font-mono">{setting.display}</span>, по умолчанию <span className="font-mono">{setting.default}</span>.
                        {setting.needsRestart && " Новое значение заработает после перезапуска сервера."}
                    </DialogDescription>
                </DialogHeader>
                <form
                    id="setting-form"
                    onSubmit={(e) => {
                        e.preventDefault();
                        save(value.trim());
                    }}
                >
                    <Field label="Значение" htmlFor="setting-value" hint={range} error={error}>
                        {choices.length > 0 ? (
                            <NativeSelect id="setting-value" value={value} onChange={(e) => setValue(e.target.value)}>
                                {choices.map((c) => (
                                    <option key={c} value={c}>
                                        {c}
                                    </option>
                                ))}
                            </NativeSelect>
                        ) : (
                            <Input
                                id="setting-value"
                                className="font-mono"
                                value={value}
                                placeholder={placeholderOf(setting)}
                                onChange={(e) => setValue(e.target.value)}
                                maxLength={100}
                                required
                                autoFocus
                            />
                        )}
                    </Field>
                </form>
                <ErrorBanner error={set.error && !error ? set.error : null} />
                <DialogFooter>
                    <Button variant="ghost" className="mr-auto" disabled={set.isPending} onClick={() => save(null)}>
                        Сбросить к умолчанию
                    </Button>
                    <Button variant="outline" onClick={() => onOpenChange(false)}>
                        Отмена
                    </Button>
                    <Button type="submit" form="setting-form" pending={set.isPending}>
                        Сохранить
                    </Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
