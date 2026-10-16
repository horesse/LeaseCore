import type { ReactNode } from "react";
import { useAuth } from "react-oidc-context";
import { Loader2, Lock, MapPinOff } from "lucide-react";
import { Button } from "@/components/ui/button";
import { ApiError } from "@/api/client";
import { useTenantGetSubscription } from "@/api/generated/account/account";
import type { TenantInfo } from "@/api/generated/model";
import { formatDate, formatMoney } from "@/lib/format";
import { cn } from "@/lib/utils";

/** Support of the platform, the same on every screen about the company itself. */
const support = "support@leasecore.by · +375 17 300-00-00";

function BrandMark() {
    return (
        <svg width="28" height="28" viewBox="0 0 32 32" fill="none" aria-hidden>
            <rect x="0.5" y="0.5" width="31" height="31" rx="7.5" fill="#2a2c33" />
            <path d="M10 9v14h12" stroke="#fafafa" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
            <path d="M15 18l3-3 2 2 3-4" stroke="#f97316" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
    );
}

/**
 * A page about the company instead of the app (design row «Основное приложение · арендатор недоступен»): the brand
 * and the company over a card, the address and the code under it, so support knows what the user saw.
 */
function TenantScreen({
    company,
    tone,
    icon,
    title,
    code,
    children,
}: {
    company?: string;
    tone: "danger" | "neutral";
    icon: ReactNode;
    title: string;
    code: string;
    children: ReactNode;
}) {
    return (
        <div className="flex min-h-full flex-col bg-background text-foreground">
            <header className="flex h-16 items-center gap-3 px-8">
                <BrandMark />
                <span className="text-[15px] font-semibold">LeaseCore</span>
                {company && (
                    <>
                        <span className="h-5 w-px bg-border" aria-hidden />
                        <span className="text-sm text-muted-foreground">{company}</span>
                    </>
                )}
            </header>
            <main className="flex grow items-start justify-center px-4 pt-[72px] pb-8">
                <section aria-labelledby="tenant-title" className="flex w-[560px] max-w-full flex-col gap-[18px] rounded-xl border bg-card p-8 shadow-xs">
                    <span
                        className={cn(
                            "flex size-12 items-center justify-center rounded-xl border",
                            tone === "danger"
                                ? "border-red-200 bg-red-50 text-red-700 dark:border-red-900 dark:bg-red-950 dark:text-red-300"
                                : "bg-muted text-muted-foreground",
                        )}
                    >
                        {icon}
                    </span>
                    <h1 id="tenant-title" className="text-[22px] font-semibold tracking-tight">
                        {title}
                    </h1>
                    {children}
                </section>
            </main>
            <footer className="flex flex-wrap justify-center gap-4 px-4 pt-5 pb-7 text-xs text-muted-foreground">
                <span>
                    {window.location.host} · код {code}
                </span>
                <span>{support}</span>
            </footer>
        </div>
    );
}

function Facts({ rows }: { rows: [string, ReactNode][] }) {
    return (
        <dl className="grid grid-cols-[minmax(0,170px)_minmax(0,1fr)] gap-x-3 gap-y-2.5 rounded-[10px] border bg-muted/40 px-4 py-3.5 text-[13px]">
            {rows.map(([term, value]) => (
                <div key={term} className="contents">
                    <dt className="text-muted-foreground">{term}</dt>
                    <dd>{value}</dd>
                </div>
            ))}
        </dl>
    );
}

/** Signs out when there is a session in this browser; the screen itself needs none. */
function SignOut({ label }: { label: string }) {
    const auth = useAuth();
    if (!auth.isAuthenticated) return null;
    return (
        <div className="flex flex-wrap gap-2">
            <Button variant="outline" onClick={() => void auth.signoutRedirect()}>
                {label}
            </Button>
        </div>
    );
}

/**
 * X2: the company's administrator signs in on the closed company's screen and sees the invoice that closed it and how
 * to pay; anyone else signed in is told that only the administrator sees it.
 */
function OwnerInvoice() {
    const auth = useAuth();
    const subscription = useTenantGetSubscription({
        query: { enabled: auth.isAuthenticated, retry: false },
    });

    if (!auth.isAuthenticated) {
        return (
            <div className="flex flex-col gap-2 rounded-[10px] border px-4 py-3.5 text-[13px]">
                <span>Администратор компании может войти и увидеть неоплаченный счёт.</span>
                <Button variant="outline" className="self-start" onClick={() => void auth.signinRedirect()}>
                    Войти как администратор
                </Button>
            </div>
        );
    }

    if (subscription.error) {
        const forbidden = subscription.error instanceof ApiError && subscription.error.status === 403;
        return (
            <p className="text-[13px] text-muted-foreground">
                {forbidden ? "Счёт и условия видит только администратор компании." : "Не удалось загрузить счёт, попробуйте позже."}
            </p>
        );
    }

    const invoice = subscription.data?.unpaidInvoice;
    if (!subscription.data) return null;
    if (!invoice) return <p className="text-[13px] text-muted-foreground">Неоплаченных счетов нет. Узнайте причину закрытия в поддержке платформы.</p>;

    return (
        <div className="flex flex-col gap-2" data-testid="unpaid-invoice">
            <Facts
                rows={[
                    ["Неоплаченный счёт", <span className="font-mono">{invoice.number}</span>],
                    ["Сумма с НДС", `${formatMoney(invoice.total)} BYN`],
                    ["Срок оплаты был", formatDate(invoice.dueOn)],
                    ["Тариф", subscription.data.plan ?? "—"],
                ]}
            />
            <p className="text-[13px] leading-relaxed text-foreground/85">
                Оплатите счёт по реквизитам из письма и пришлите платёжное поручение на support@leasecore.by: после отметки об оплате компания заработает сама,
                данные на месте.
            </p>
        </div>
    );
}

/** X1: the company is closed (403 TENANT_DISABLED). Nobody works in it; the data waits until the date. */
export function TenantDisabled({ tenant }: { tenant: TenantInfo }) {
    const rows: [string, ReactNode][] = [];
    if (tenant.reason) rows.push(["Причина", tenant.reason]);
    if (tenant.since) rows.push(["Закрыт", formatDate(tenant.since.slice(0, 10))]);
    rows.push(["Что делать", "Обратитесь к администратору вашей компании"]);
    return (
        <TenantScreen
            company={tenant.name}
            tone="danger"
            icon={<Lock className="size-[22px]" aria-hidden />}
            title="Доступ к LeaseCore закрыт"
            code="TENANT_DISABLED"
        >
            <p className="leading-relaxed text-foreground/85">
                Работа «{tenant.name}» в LeaseCore остановлена. Войти и смотреть данные сейчас нельзя.
                {tenant.dataKeptUntil ? ` Данные не удалены и хранятся до ${formatDate(tenant.dataKeptUntil)}.` : " Данные не удалены."}
            </p>
            <Facts rows={rows} />
            <OwnerInvoice />
            <SignOut label="Выйти из учётной записи" />
        </TenantScreen>
    );
}

/** X4: the address names no company (404 TENANT_NOT_FOUND); a removed company looks the same. */
export function TenantNotFound() {
    return (
        <TenantScreen tone="neutral" icon={<MapPinOff className="size-[22px]" aria-hidden />} title="Такого адреса нет" code="TENANT_NOT_FOUND">
            <p className="leading-relaxed text-foreground/85">
                По адресу <span className="font-mono text-[13px]">{window.location.host}</span> нет компании в LeaseCore. Проверьте адрес в ссылке или в письме
                с приглашением.
            </p>
            <div className="flex flex-wrap gap-2">
                <Button asChild>
                    <a href="mailto:support@leasecore.by?subject=Не%20могу%20найти%20адрес%20своей%20компании">Найти мою компанию по почте</a>
                </Button>
                <Button variant="outline" asChild>
                    <a href="https://leasecore.by">leasecore.by</a>
                </Button>
            </div>
        </TenantScreen>
    );
}

/** X5: the company is being prepared (503 TENANT_PROVISIONING); the gate asks again on its own. */
export function TenantProvisioning({ tenant }: { tenant: TenantInfo }) {
    return (
        <TenantScreen
            company={tenant.name}
            tone="neutral"
            icon={<Loader2 className="size-[22px] animate-spin motion-reduce:animate-none" aria-hidden />}
            title="Готовим ваш LeaseCore"
            code="TENANT_PROVISIONING"
        >
            <p role="status" className="leading-relaxed text-foreground/85">
                Создаём базу, справочники и права для «{tenant.name}». Обычно это занимает несколько минут. Страница обновится сама, а администратору придёт
                письмо.
            </p>
            <SignOut label="Выйти" />
        </TenantScreen>
    );
}

/** The API cannot be reached: not a status of the company, so no code. */
export function TenantUnreachable({ onRetry }: { onRetry: () => void }) {
    return (
        <div className="flex h-full flex-col items-center justify-center gap-3 text-sm text-muted-foreground">
            <p>Не удалось связаться с LeaseCore.</p>
            <Button onClick={onRetry}>Повторить</Button>
        </div>
    );
}
