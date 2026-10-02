import * as React from "react";
import { CheckCircle2, Plus, X, XCircle } from "lucide-react";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { formatMoment } from "@/lib/format";
import { useLetterGetSettings, useSubscriptionSummary } from "@/api/generated/informing/informing";
import type { SettingsDto, SettingsRequest } from "@/api/generated/model";
import { useSettingsMutations } from "./api";
import { InformingHeader } from "./layout";
import { useCanManageInforming } from "./subscriptions-page";

function Block({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <section className="flex flex-col gap-4 rounded-[10px] border p-5" aria-label={title}>
            <h2 className="text-[15px] font-semibold">{title}</h2>
            {children}
        </section>
    );
}

/** Informing → Настройки: the batch windows, the sender, attempts and limits; the SMTP server is the environment's. */
export function InformingSettingsPage() {
    const settings = useLetterGetSettings();
    return (
        <>
            <InformingHeader crumbs={[{ label: "Настройки" }]} title="Настройки информирования" />
            <div className="px-6 pt-5 pb-6">
                <ErrorBanner error={settings.error} />
                {settings.data ? <SettingsForm key={settings.data.updatedAt} settings={settings.data} /> : <Skeleton className="h-96" />}
            </div>
        </>
    );
}

function SettingsForm({ settings }: { settings: SettingsDto }) {
    const canManage = useCanManageInforming();
    const summary = useSubscriptionSummary();
    const { save, check } = useSettingsMutations();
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
    });
    const [time, setTime] = React.useState("");
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};
    const set = (patch: Partial<SettingsRequest>) => setValue((v) => ({ ...v, ...patch }));
    const num = (key: keyof SettingsRequest) => (e: React.ChangeEvent<HTMLInputElement>) => set({ [key]: Number(e.target.value.replace(/\D/g, "")) || 0 } as Partial<SettingsRequest>);
    const disabled = !canManage;

    return (
        <div className="grid max-w-5xl grid-cols-2 gap-4">
            <div className="col-span-2 flex items-center justify-between">
                <ErrorBanner error={save.error} />
                <span />
                {canManage && (
                    <Button pending={save.isPending} onClick={() => save.mutate({ data: value }, { onSuccess: () => toast.success("Настройки сохранены") })}>
                        Сохранить
                    </Button>
                )}
            </div>
            <Block title="Пакетная рассылка">
                <Field label="Время рассылок" error={errors.batchTimes}>
                    <div className="flex flex-wrap items-center gap-2">
                        {value.batchTimes.map((t) => (
                            <Badge key={t} variant="outline" className="h-7 gap-1.5 px-2.5 text-[13px] font-normal tabular">
                                {t}
                                {!disabled && value.batchTimes.length > 1 && (
                                    <button type="button" aria-label={`Убрать ${t}`} onClick={() => set({ batchTimes: value.batchTimes.filter((x) => x !== t) })}>
                                        <X className="size-3.5" aria-hidden />
                                    </button>
                                )}
                            </Badge>
                        ))}
                        {!disabled && (
                            <form
                                className="flex items-center gap-1"
                                onSubmit={(e) => {
                                    e.preventDefault();
                                    if (/^\d{2}:\d{2}$/.test(time) && !value.batchTimes.includes(time)) {
                                        set({ batchTimes: [...value.batchTimes, time].sort() });
                                        setTime("");
                                    }
                                }}
                            >
                                <Input aria-label="Новое время" className="h-7 w-20 text-[13px]" placeholder="15:00" value={time} onChange={(e) => setTime(e.target.value)} />
                                <Button type="submit" variant="ghost" size="xs">
                                    <Plus aria-hidden /> Время
                                </Button>
                            </form>
                        )}
                    </div>
                </Field>
                <Field label="Часовой пояс" htmlFor="tz" error={errors.timeZone} hint="Время рассылок и «сегодня» для писем по дате.">
                    <Input id="tz" value={value.timeZone} disabled={disabled} onChange={(e) => set({ timeZone: e.target.value })} />
                </Field>
                <label className="flex items-center gap-2 text-[13px]">
                    <Checkbox checked={value.skipDaysOff} disabled={disabled} onCheckedChange={(c) => set({ skipDaysOff: c === true })} />
                    Не отправлять пакеты в выходные и праздники по производственному календарю
                </label>
                <p className="text-xs text-muted-foreground">
                    Срочные письма рассылок не ждут.
                    {summary.data?.nextBatchAt && ` Следующая рассылка: ${formatMoment(summary.data.nextBatchAt)}, в очереди ${summary.data.waitingBatch}.`}
                </p>
            </Block>
            <Block title="Отправитель">
                <Field label="Имя отправителя" htmlFor="sender-name" error={errors.senderName}>
                    <Input id="sender-name" value={value.senderName} disabled={disabled} onChange={(e) => set({ senderName: e.target.value })} />
                </Field>
                <Field label="Адрес отправителя" htmlFor="sender-address" error={errors.senderAddress}>
                    <Input id="sender-address" value={value.senderAddress} disabled={disabled} onChange={(e) => set({ senderAddress: e.target.value })} />
                </Field>
                <Field label="Ответы приходят на" htmlFor="reply-to" error={errors.replyTo} hint="Пусто: ответы идут на адрес отправителя.">
                    <Input id="reply-to" value={value.replyTo ?? ""} disabled={disabled} onChange={(e) => set({ replyTo: e.target.value || null })} />
                </Field>
            </Block>
            <Block title="Повторы при сбое и вложения">
                <div className="grid grid-cols-2 gap-4">
                    <Field label="Попыток отправки" htmlFor="attempts" error={errors.maxAttempts}>
                        <Input id="attempts" inputMode="numeric" value={value.maxAttempts} disabled={disabled} onChange={num("maxAttempts")} />
                    </Field>
                    <Field label="Пауза между попытками, мин." htmlFor="retry" error={errors.retryMinutes}>
                        <Input id="retry" inputMode="numeric" value={value.retryMinutes} disabled={disabled} onChange={num("retryMinutes")} />
                    </Field>
                    <Field label="Вложения письма не больше, МБ" htmlFor="limit" error={errors.maxAttachmentsMb}>
                        <Input id="limit" inputMode="numeric" value={value.maxAttachmentsMb} disabled={disabled} onChange={num("maxAttachmentsMb")} />
                    </Field>
                    <Field label="Хранить письма в журнале, мес." htmlFor="retention" error={errors.retentionMonths}>
                        <Input id="retention" inputMode="numeric" value={value.retentionMonths} disabled={disabled} onChange={num("retentionMonths")} />
                    </Field>
                    <Field
                        label="Отправить само, если email появился в течение, дней"
                        htmlFor="await-email"
                        error={errors.awaitEmailDays}
                        hint="Письмо, пропущенное из-за отсутствия email у клиента. 0 — только кнопкой в журнале."
                    >
                        <Input id="await-email" inputMode="numeric" value={value.awaitEmailDays} disabled={disabled} onChange={num("awaitEmailDays")} />
                    </Field>
                </div>
            </Block>
            <Block title="Почтовый сервер">
                <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-[13px]">
                    <dt className="text-muted-foreground">SMTP</dt>
                    <dd className="font-mono">{settings.smtpServer ?? "не настроен"}</dd>
                    <dt className="text-muted-foreground">Учётная запись</dt>
                    <dd>задаётся в конфигурации среды, пароль не показывается</dd>
                    {check.data && (
                        <>
                            <dt className="text-muted-foreground">Состояние</dt>
                            <dd className={check.data.ok ? "flex items-center gap-1.5 text-green-800" : "flex items-center gap-1.5 text-red-800"}>
                                {check.data.ok ? <CheckCircle2 className="size-4" aria-hidden /> : <XCircle className="size-4" aria-hidden />}
                                {check.data.message}
                            </dd>
                        </>
                    )}
                </dl>
                {canManage && (
                    <Button variant="outline" className="self-start" pending={check.isPending} onClick={() => check.mutate()}>
                        Проверить соединение
                    </Button>
                )}
                <ErrorBanner error={check.error} />
                <p className="text-xs text-muted-foreground">
                    Адрес сервера (ConnectionStrings:smtp) и учётная запись (Informing:Smtp) лежат в конфигурации среды, не в базе. На стенде это Mailpit, письма смотрятся в
                    его веб-интерфейсе.
                </p>
            </Block>
        </div>
    );
}
