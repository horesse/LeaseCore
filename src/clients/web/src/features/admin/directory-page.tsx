import { useState } from "react";
import { Alert, Card, Switch, Tag } from "antd";
import { RefreshCw } from "lucide-react";
import { directorySave, directorySync, directoryTest, useDirectoryGet } from "@/api/generated/access/access";
import type { DirectorySettings } from "@/api/generated/model";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageHeader } from "@/components/common/page-header";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { Permissions, useSession } from "@/lib/session";
import { AdminLayout } from "./admin-layout";

export function DirectoryPage() {
    const allowed = useSession().has(Permissions.AccessAdmin);
    const settings = useDirectoryGet({ query: { enabled: allowed } });
    return (
        <AdminLayout active="directory">
            <PageHeader crumbs={[{ label: "Администрирование", to: "/admin" }, { label: "Active Directory" }]} title="Active Directory">
                Подключение рабочего каталога для входа сотрудников
            </PageHeader>
            {!allowed ? <Alert type="warning" showIcon message="Для настройки каталога нужны права администратора доступа." /> : (
                <>
                    <ErrorBanner error={settings.error} />
                    {settings.isPending && <Skeleton className="h-72 max-w-3xl" />}
                    {settings.data && <DirectoryForm initial={settings.data} onSaved={() => void settings.refetch()} />}
                </>
            )}
        </AdminLayout>
    );
}

type DirectoryAction = "test" | "save" | "sync";

function DirectoryForm({ initial, onSaved }: { initial: DirectorySettings; onSaved: () => void }) {
    const [saved, setSaved] = useState(initial);
    const [enabled, setEnabled] = useState(initial.enabled);
    const [url, setUrl] = useState(initial.url);
    const [usersDn, setUsersDn] = useState(initial.usersDn);
    const [bindDn, setBindDn] = useState(initial.bindDn);
    const [password, setPassword] = useState("");
    const [pending, setPending] = useState<DirectoryAction>();
    const [error, setError] = useState<unknown>();
    const [notice, setNotice] = useState<{ text: string; type: "success" | "warning" }>();

    const request = { enabled, url: url.trim(), usersDn: usersDn.trim(), bindDn: bindDn.trim(), password: password || undefined };
    const sameServer = saved.url === request.url && saved.bindDn === request.bindDn;
    const ready = Boolean(request.url && request.usersDn && request.bindDn && (password || (saved.hasPassword && sameServer)));
    const changed = saved.enabled !== enabled || !sameServer || saved.usersDn !== request.usersDn || Boolean(password);

    async function run(action: DirectoryAction) {
        setPending(action);
        setNotice(undefined);
        setError(undefined);
        try {
            switch (action) {
                case "test":
                    await directoryTest(request);
                    setNotice({ text: "Keycloak подключился к каталогу и подтвердил учётные данные.", type: "success" });
                    break;
                case "save":
                    setSaved(await directorySave(request));
                    setPassword("");
                    setNotice({ text: "Настройки сохранены.", type: "success" });
                    onSaved();
                    break;
                case "sync": {
                    const { added, updated, failed } = await directorySync();
                    setNotice({ text: `Добавлено ${added}, обновлено ${updated}, ошибок ${failed}.`, type: failed ? "warning" : "success" });
                    break;
                }
            }
        } catch (failure) {
            setError(failure);
        } finally {
            setPending(undefined);
        }
    }

    return (
        <div className="flex max-w-3xl flex-col gap-4">
            <ErrorBanner error={error} />
            {notice && <Alert showIcon type={notice.type} message={notice.text} />}
            <Card title="Подключение" extra={<Tag color={saved.enabled ? "green" : "default"}>{saved.enabled ? "Включено" : "Выключено"}</Tag>}>
                <form className="flex flex-col gap-4" onSubmit={(event) => { event.preventDefault(); if (ready && changed && !pending) void run("save"); }}>
                    <label className="flex items-center gap-3 font-medium" htmlFor="directory-enabled">
                        <Switch id="directory-enabled" checked={enabled} onChange={setEnabled} disabled={Boolean(pending)} />
                        Разрешить вход через Active Directory
                    </label>
                    <Field label="Адрес сервера LDAPS" htmlFor="directory-url" hint="Укажите DNS-имя контроллера домена. Сертификат должен быть доверенным для Keycloak.">
                        <Input id="directory-url" placeholder="ldaps://dc.company.by:636" value={url} onChange={e => setUrl(e.target.value)} disabled={Boolean(pending)} maxLength={512} />
                    </Field>
                    <Field label="Базовый DN пользователей" htmlFor="directory-users" hint="Подразделение или ветка каталога, из которой будут импортированы пользователи.">
                        <Input id="directory-users" placeholder="OU=Staff,DC=company,DC=by" value={usersDn} onChange={e => setUsersDn(e.target.value)} disabled={Boolean(pending)} maxLength={1024} />
                    </Field>
                    <Field label="Bind DN" htmlFor="directory-bind" hint="Служебная учётная запись с правом чтения выбранной ветки.">
                        <Input id="directory-bind" placeholder="CN=svc-leasecore,OU=Service Accounts,DC=company,DC=by" value={bindDn} onChange={e => setBindDn(e.target.value)} disabled={Boolean(pending)} maxLength={1024} />
                    </Field>
                    <Field label="Пароль служебной учётной записи" htmlFor="directory-password"
                        hint={saved.hasPassword && sameServer ? "Пароль сохранён. Оставьте поле пустым, чтобы сохранить текущий пароль." : "Введите пароль для указанного сервера и Bind DN."}>
                        <Input id="directory-password" type="password" autoComplete="new-password" value={password} onChange={e => setPassword(e.target.value)} disabled={Boolean(pending)} maxLength={1024} />
                    </Field>
                    <div className="flex flex-wrap gap-2">
                        <Button variant="outline" pending={pending === "test"} disabled={!ready || Boolean(pending)} onClick={() => void run("test")}>Проверить подключение</Button>
                        <Button type="submit" pending={pending === "save"} disabled={!ready || !changed || Boolean(pending)}>Сохранить</Button>
                    </div>
                </form>
            </Card>
            <Card title="Импорт пользователей">
                <p className="mt-0 mb-4 text-muted-foreground">Импортированные записи появятся в списке учётных записей. Свяжите их с сотрудниками, чтобы выдать доступ к LeaseCore.</p>
                <Button variant="outline" pending={pending === "sync"} disabled={!saved.enabled || changed || Boolean(pending)} onClick={() => void run("sync")}>
                    <RefreshCw size={15} /> Синхронизировать пользователей
                </Button>
            </Card>
        </div>
    );
}
