import * as React from "react";
import { Plus, X } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Switch } from "@/components/ui/switch";
import { Textarea } from "@/components/ui/textarea";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { formatMoment } from "@/lib/format";
import { cn } from "@/lib/utils";
import { useLetterGetSettings, useSubscriptionSummary } from "@/api/generated/informing/informing";
import type { SettingsDto, SettingsRequest } from "@/api/generated/model";
import { useSettingsMutations } from "./api";
import { useCanManageInforming } from "./subscriptions-page";

function Panel({ title, note, children }: { title: string; note?: string; children: React.ReactNode }) {
    return (
        <section aria-label={title} className="flex flex-col gap-4 border bg-card p-5">
            <div className="flex flex-col gap-0.5">
                <h2 className="text-sm font-semibold">{title}</h2>
                {note && <p className="text-xs text-muted-foreground">{note}</p>}
            </div>
            {children}
        </section>
    );
}

/** Design I7 «Настройки»: the sender, the schedule with quiet hours, the signature and the limits, in four cards. */
export function InformingSettingsPage() {
    const settings = useLetterGetSettings();
    return settings.data ? (
        <SettingsForm key={settings.data.updatedAt} settings={settings.data} />
    ) : (
        <PageBody>
            <PageHeader crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Настройки" }]} title="Настройки" />
            <ErrorBanner error={settings.error} />
            {!settings.error && <Skeleton className="h-96" />}
        </PageBody>
    );
}

function SettingsForm({ settings }: { settings: SettingsDto }) {
    const toast = useToast();
    const canManage = useCanManageInforming();
    const summary = useSubscriptionSummary();
    const { save, check, test } = useSettingsMutations();
    const [value, setValue] = React.useState<SettingsRequest>({
        batchTimes: settings.batchTimes,
        timeZone: settings.timeZone,
        skipDaysOff: settings.skipDaysOff,
        senderName: settings.senderName,
        senderAddress: settings.senderAddress,
        replyTo: settings.replyTo,
        maxAttempts: settings.maxAttempts,
        retryMinutes: settings.retryMinutes,
        maxAttachmentsMb: settings.maxAttachmentsMb,
        retentionMonths: settings.retentionMonths,
        awaitEmailDays: settings.awaitEmailDays,
        signature: settings.signature,
        quietFrom: settings.quietFrom,
        quietTo: settings.quietTo,
    });
    const [time, setTime] = React.useState("");
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const set = (patch: Partial<SettingsRequest>) => setValue((v) => ({ ...v, ...patch }));
    const num = (key: keyof SettingsRequest) => (e: React.ChangeEvent<HTMLInputElement>) => set({ [key]: Number(e.target.value.replace(/\D/g, "")) || 0 } as Partial<SettingsRequest>);
    const disabled = !canManage;
    const quiet = !!value.quietFrom && !!value.quietTo;
    const addTime = () => {
        if (/^\d{2}:\d{2}$/.test(time) && !value.batchTimes.includes(time)) {
            set({ batchTimes: [...value.batchTimes, time].sort() });
            setTime("");
        }
    };

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Информирование", to: "/informing" }, { label: "Настройки" }]}
                title="Настройки"
                actions={
                    canManage && (
                        <>
                            <Button
                                variant="outline"
                                pending={test.isPending}
                                onClick={() => test.mutate(undefined, { onSuccess: () => toast.success("Тестовое письмо ушло на вашу почту"), onError: (e) => toast.error(e.message) })}
                            >
                                Отправить тестовое письмо
                            </Button>
                            <Button pending={save.isPending} onClick={() => save.mutate({ data: value }, { onSuccess: () => toast.success("Настройки сохранены") })}>
                                Сохранить
                            </Button>
                        </>
                    )
                }
            />
            <ErrorBanner error={save.error} />
            <div className="grid max-w-[1080px] grid-cols-1 items-start gap-4 lg:grid-cols-2">
                <Panel title="Отправитель">
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Имя" htmlFor="sender-name" error={errors.senderName}>
                            <Input id="sender-name" value={value.senderName} disabled={disabled} onChange={(e) => set({ senderName: e.target.value })} />
                        </Field>
                        <Field label="Адрес" htmlFor="sender-address" error={errors.senderAddress}>
                            <Input id="sender-address" value={value.senderAddress} disabled={disabled} onChange={(e) => set({ senderAddress: e.target.value })} />
                        </Field>
                    </div>
                    <Field label="Ответы на" htmlFor="reply-to" error={errors.replyTo} hint="Клиент нажмёт «Ответить», письмо придёт сюда. Пусто: на адрес отправителя.">
                        <Input id="reply-to" value={value.replyTo ?? ""} disabled={disabled} onChange={(e) => set({ replyTo: e.target.value || null })} />
                    </Field>
                    <div className="flex items-center justify-between gap-3 text-[13px]">
                        <span className={cn(check.data && !check.data.ok && "text-red-700")}>
                            {check.data
                                ? check.data.message
                                : settings.smtpServer
                                  ? `Почтовый сервер ${settings.smtpServer}${settings.lastSentAt ? ` · последняя отправка ${formatMoment(settings.lastSentAt)}` : ""}`
                                  : "Почтовый сервер не настроен"}
                        </span>
                        {canManage && (
                            <Button variant="outline" size="sm" pending={check.isPending} onClick={() => check.mutate()}>
                                Проверить
                            </Button>
                        )}
                    </div>
                    <ErrorBanner error={check.error} />
                </Panel>
                <Panel title="Расписание" note="Срочные письма уходят сразу, остальные копятся до пакета.">
                    <Field label="Пакет уходит в" error={errors.batchTimes}>
                        <div className="flex flex-wrap items-center gap-2">
                            {value.batchTimes.map((t) => (
                                <span key={t} className="flex h-8 items-center gap-1.5 border px-2.5 text-[13px] tabular">
                                    {t}
                                    {!disabled && value.batchTimes.length > 1 && (
                                        <button type="button" aria-label={`Убрать ${t}`} onClick={() => set({ batchTimes: value.batchTimes.filter((x) => x !== t) })}>
                                            <X className="size-3.5" aria-hidden />
                                        </button>
                                    )}
                                </span>
                            ))}
                            {!disabled && (
                                <span className="flex items-center gap-1">
                                    <Input
                                        aria-label="Новое время"
                                        className="h-8 w-20 text-[13px]"
                                        placeholder="15:00"
                                        value={time}
                                        onChange={(e) => setTime(e.target.value)}
                                        onKeyDown={(e) => e.key === "Enter" && (e.preventDefault(), addTime())}
                                    />
                                    <Button variant="ghost" size="sm" onClick={addTime}>
                                        <Plus aria-hidden /> Время
                                    </Button>
                                </span>
                            )}
                        </div>
                    </Field>
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Дни отправки" htmlFor="days">
                            <SelectField id="days" value={value.skipDaysOff ? "work" : "all"} disabled={disabled} onChange={(selection) => set({ skipDaysOff: selection === "work" })}>
                                <option value="work">рабочие по производственному календарю</option>
                                <option value="all">все дни</option>
                            </SelectField>
                        </Field>
                        <Field label="Часовой пояс" htmlFor="tz" error={errors.timeZone}>
                            <Input id="tz" value={value.timeZone} disabled={disabled} onChange={(e) => set({ timeZone: e.target.value })} />
                        </Field>
                    </div>
                    <div className="flex items-center justify-between gap-3">
                        <div className="flex flex-col">
                            <span className="text-[13px]">Тихие часы{quiet && ` ${value.quietFrom}–${value.quietTo}`}</span>
                            <span className="text-xs text-muted-foreground">Срочные письма ночью ждут утра</span>
                        </div>
                        <Switch
                            aria-label="Тихие часы"
                            checked={quiet}
                            disabled={disabled}
                            onCheckedChange={(on) => set(on ? { quietFrom: "21:00", quietTo: "08:00" } : { quietFrom: null, quietTo: null })}
                        />
                    </div>
                    {quiet && (
                        <div className="grid grid-cols-2 gap-3">
                            <Field label="С" htmlFor="quiet-from" error={errors.quietFrom}>
                                <Input id="quiet-from" type="time" value={value.quietFrom ?? ""} disabled={disabled} onChange={(e) => set({ quietFrom: e.target.value })} />
                            </Field>
                            <Field label="До" htmlFor="quiet-to" error={errors.quietTo}>
                                <Input id="quiet-to" type="time" value={value.quietTo ?? ""} disabled={disabled} onChange={(e) => set({ quietTo: e.target.value })} />
                            </Field>
                        </div>
                    )}
                    {summary.data?.nextBatchAt && (
                        <p className="text-xs text-muted-foreground">
                            Следующий пакет {formatMoment(summary.data.nextBatchAt)}, в нём {summary.data.waitingBatch}.
                        </p>
                    )}
                </Panel>
                <Panel title="Подпись">
                    <Field label="Подпись под каждым письмом" htmlFor="signature" error={errors.signature} hint="Добавляется после текста шаблона. Пусто: без подписи.">
                        <Textarea
                            id="signature"
                            className="min-h-24"
                            value={value.signature ?? ""}
                            disabled={disabled}
                            placeholder={"ООО «Демо Лизинг»\n+375 17 200-00-00"}
                            onChange={(e) => set({ signature: e.target.value || null })}
                        />
                    </Field>
                </Panel>
                <Panel title="Ограничения">
                    <div className="grid grid-cols-2 gap-3">
                        <Field label="Попыток при сбое" htmlFor="attempts" error={errors.maxAttempts}>
                            <Input id="attempts" inputMode="numeric" value={value.maxAttempts} disabled={disabled} onChange={num("maxAttempts")} />
                        </Field>
                        <Field label="Пауза между попытками, мин." htmlFor="retry" error={errors.retryMinutes}>
                            <Input id="retry" inputMode="numeric" value={value.retryMinutes} disabled={disabled} onChange={num("retryMinutes")} />
                        </Field>
                        <Field label="Вложения не больше, МБ" htmlFor="limit" error={errors.maxAttachmentsMb}>
                            <Input id="limit" inputMode="numeric" value={value.maxAttachmentsMb} disabled={disabled} onChange={num("maxAttachmentsMb")} />
                        </Field>
                        <Field label="Хранить журнал, мес." htmlFor="retention" error={errors.retentionMonths}>
                            <Input id="retention" inputMode="numeric" value={value.retentionMonths} disabled={disabled} onChange={num("retentionMonths")} />
                        </Field>
                    </div>
                    <Field
                        label="Ждать почту клиента, дней"
                        htmlFor="await-email"
                        error={errors.awaitEmailDays}
                        hint="Письмо без адреса уйдёт само, если почта появится в этот срок. 0: только кнопкой в журнале."
                    >
                        <Input id="await-email" inputMode="numeric" className="w-32" value={value.awaitEmailDays} disabled={disabled} onChange={num("awaitEmailDays")} />
                    </Field>
                </Panel>
            </div>
            <p className="text-xs text-muted-foreground">Адрес почтового сервера и учётная запись лежат в конфигурации среды, не в базе. На стенде это Mailpit.</p>
        </PageBody>
    );
}
