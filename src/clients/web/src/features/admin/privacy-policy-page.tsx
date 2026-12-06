import { useState } from "react";
import { Alert, Card, Tag } from "antd";
import { useQueryClient } from "@tanstack/react-query";
import { getPrivacyPolicyGetQueryKey, privacyPolicyPublish, privacyPolicySave, usePrivacyPolicyGet } from "@/api/generated/access/access";
import type { PrivacyPolicyContent, PrivacyPolicySettings } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageHeader } from "@/components/common/page-header";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Textarea } from "@/components/ui/textarea";
import { formatMoment } from "@/lib/format";
import { Permissions, useSession } from "@/lib/session";
import { AdminLayout } from "./admin-layout";

const operatorFields = [
    { key: "operatorName", label: "Наименование оператора", maxLength: 300 },
    { key: "operatorAddress", label: "Место нахождения", maxLength: 600 },
    { key: "operatorContact", label: "Контакт для обращений", maxLength: 600 },
] as const;

const processingFields = [
    { key: "legalBases", label: "Правовые основания", hint: "Укажите основания обработки по каждой цели." },
    { key: "retention", label: "Сроки хранения", hint: "Укажите сроки или критерии их определения по категориям данных." },
    { key: "recipients", label: "Получатели и уполномоченные лица", hint: "Укажите получателей, цели и основания предоставления данных." },
    { key: "transfers", label: "Места размещения и трансграничная передача", hint: "Опишите размещение данных и применимые условия передачи." },
] as const;

export function PrivacyPolicyPage() {
    const allowed = useSession().has(Permissions.AccessAdmin);
    const settings = usePrivacyPolicyGet({ query: { enabled: allowed } });
    return (
        <AdminLayout active="privacy">
            <PageHeader crumbs={[{ label: "Администрирование", to: "/admin" }, { label: "Политика конфиденциальности" }]}
                title="Политика конфиденциальности"
                actions={<a className="text-primary" href="/privacy.html" target="_blank" rel="noopener noreferrer">Открыть публичную страницу</a>} />
            {!allowed ? <Alert type="warning" showIcon message="Для настройки политики нужны права администратора доступа." /> : (
                <>
                    <ErrorBanner error={settings.error} />
                    {settings.isPending && <Skeleton className="h-72" />}
                    {settings.data && <PrivacyPolicyForm initial={settings.data} />}
                </>
            )}
        </AdminLayout>
    );
}

function PrivacyPolicyForm({ initial }: { initial: PrivacyPolicySettings }) {
    const queryClient = useQueryClient();
    const [saved, setSaved] = useState(initial);
    const [draft, setDraft] = useState(initial.draft);
    const [pending, setPending] = useState<"save" | "publish">();
    const [error, setError] = useState<unknown>();
    const [notice, setNotice] = useState<string>();
    const dirty = JSON.stringify(draft) !== JSON.stringify(saved.draft);

    function update(field: keyof PrivacyPolicyContent, value: string | null) {
        setDraft(current => ({ ...current, [field]: value }));
        setNotice(undefined);
    }

    async function run(action: "save" | "publish") {
        setPending(action);
        setError(undefined);
        setNotice(undefined);
        try {
            const result = action === "save"
                ? await privacyPolicySave({ revision: saved.revision, draft })
                : await privacyPolicyPublish({ revision: saved.revision });
            setSaved(result);
            setDraft(result.draft);
            queryClient.setQueryData(getPrivacyPolicyGetQueryKey(), result);
            setNotice(action === "save" ? "Черновик сохранён." : `Редакция ${result.publishedEdition} опубликована.`);
        } catch (failure) {
            setError(failure);
        } finally {
            setPending(undefined);
        }
    }

    return (
        <form className="grid max-w-6xl gap-4" onSubmit={event => {
            event.preventDefault();
            if (dirty && !pending) void run("save");
        }}>
            <ErrorBanner error={error} />
            {notice && <Alert type="success" showIcon message={notice} />}
            <Card title="Публикация" extra={<Tag color={saved.publishedAt ? "green" : "default"}>{saved.publishedAt ? "Опубликовано" : "Проект"}</Tag>}>
                <div className="flex flex-wrap items-center justify-between gap-4">
                    <div className="grid gap-1">
                        <strong>{saved.publishedAt ? `Редакция ${saved.publishedEdition} · ${formatMoment(saved.publishedAt)}` : "На публичной странице открыт проект политики"}</strong>
                        <span className="text-muted-foreground">Черновик виден в администрировании. Для публикации заполните все поля и сохраните его.</span>
                    </div>
                    <div className="flex flex-wrap gap-2">
                        <Button type="submit" variant="outline" pending={pending === "save"} disabled={!dirty || Boolean(pending)}>Сохранить черновик</Button>
                        <Button pending={pending === "publish"} disabled={dirty || !saved.hasUnpublishedChanges || Boolean(pending)} onClick={() => void run("publish")}>
                            Опубликовать
                        </Button>
                    </div>
                </div>
            </Card>
            <div className="grid items-start gap-4 xl:grid-cols-2">
                <div className="grid gap-4">
                    <Card title="Редакция">
                        <div className="grid gap-4 sm:grid-cols-2">
                            <Field label="Номер редакции" htmlFor="policy-edition">
                                <Input id="policy-edition" placeholder="1.0" maxLength={40} value={draft.edition} disabled={Boolean(pending)} onChange={event => update("edition", event.target.value)} />
                            </Field>
                            <Field label="Дата вступления в силу" htmlFor="policy-date">
                                <Input id="policy-date" type="date" value={draft.effectiveOn ?? ""} disabled={Boolean(pending)} onChange={event => update("effectiveOn", event.target.value || null)} />
                            </Field>
                        </div>
                    </Card>
                    <Card title="Сведения об операторе">
                        <div className="grid gap-4">
                            {operatorFields.map(({ key, label, maxLength }) => (
                                <Field key={key} label={label} htmlFor={`policy-${key}`}>
                                    <Input id={`policy-${key}`} maxLength={maxLength} value={draft[key]} disabled={Boolean(pending)} onChange={event => update(key, event.target.value)} />
                                </Field>
                            ))}
                        </div>
                    </Card>
                </div>
                <Card title="Условия обработки данных">
                    <div className="grid gap-4">
                        {processingFields.map(({ key, label, hint }) => (
                            <Field key={key} label={label} htmlFor={`policy-${key}`} hint={hint}>
                                <Textarea id={`policy-${key}`} rows={3} maxLength={4000} value={draft[key]} disabled={Boolean(pending)} onChange={event => update(key, event.target.value)} />
                            </Field>
                        ))}
                    </div>
                </Card>
            </div>
        </form>
    );
}
