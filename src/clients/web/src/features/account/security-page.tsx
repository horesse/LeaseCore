import { useState } from "react";
import { useSearch } from "@tanstack/react-router";
import { Alert, Card, Tag } from "antd";
import { Fingerprint, KeyRound, ListChecks } from "lucide-react";
import { useAccountSecurityGet } from "@/api/generated/account/account";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";
import { manageCredential } from "@/lib/auth";
import { appVersion } from "@/lib/config";
import { useSession } from "@/lib/session";

const results = {
    success: { type: "success", message: "Настройки безопасности обновлены." },
    cancelled: { type: "info", message: "Действие отменено." },
    error: { type: "error", message: "Действие не завершилось. Попробуйте ещё раз." },
} as const;

export function AccountSecurityPage() {
    const { result } = useSearch({ from: "/account/security" });
    const { me } = useSession();
    const status = useAccountSecurityGet();
    const [pending, setPending] = useState(false);
    const [error, setError] = useState<unknown>();
    const account = status.data;
    const outcome = result ? results[result] : undefined;

    async function start(action: Parameters<typeof manageCredential>[0]) {
        setPending(true);
        setError(undefined);
        try {
            await manageCredential(action, me?.userName ?? undefined);
        } catch (failure) {
            setError(failure);
            setPending(false);
        }
    }

    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Профиль" }, { label: "Безопасность" }]} title="Безопасность учётной записи">{me?.userName}</PageHeader>
            <div className="flex max-w-3xl flex-col gap-4">
                {outcome && <Alert showIcon {...outcome} />}
                <ErrorBanner error={status.error || error} />
                {status.isPending && <Skeleton className="h-56" />}
                {account && (
                    <>
                        <Card title="Пароль">
                            <p className="mt-0 mb-4 text-muted-foreground">
                                {account.federated ? "Для смены рабочего пароля воспользуйтесь средствами корпоративного каталога или обратитесь в ИТ-службу." : "Чтобы сменить пароль, подтвердите вход в учётную запись."}
                            </p>
                            {!account.federated && <Button variant="outline" disabled={pending} onClick={() => void start("UPDATE_PASSWORD")}><KeyRound size={15} /> Сменить пароль</Button>}
                        </Card>
                        <Card title="Двухфакторный вход" extra={<Tag color={account.twoFactor ? "green" : "default"}>
                            {account.twoFactor ? "Подключён" : account.twoFactorRequired ? "Требует настройки" : "Отключён"}
                        </Tag>}>
                            <p className="mt-0 mb-4 text-muted-foreground">Приложение-аутентификатор создаёт одноразовые коды. Если устройство недоступно, войдите с резервным кодом.</p>
                            <div className="flex flex-wrap gap-2">
                                <Button variant="outline" disabled={pending} onClick={() => void start("CONFIGURE_TOTP")}><Fingerprint size={15} />{account.twoFactor ? "Добавить устройство" : "Настроить 2FA"}</Button>
                                {account.twoFactor && <Button variant="outline" disabled={pending} onClick={() => void start("CONFIGURE_RECOVERY_AUTHN_CODES")}><ListChecks size={15} /> Выпустить резервные коды</Button>}
                            </div>
                        </Card>
                    </>
                )}
                <footer className="flex flex-wrap justify-between gap-2 text-[13px] text-muted-foreground">
                    <a className="text-primary" href="/privacy.html" target="_blank" rel="noopener noreferrer">Политика конфиденциальности</a>
                    <span>LeaseCore {appVersion}</span>
                </footer>
            </div>
        </PageBody>
    );
}
