import type { ReactNode } from "react";
import { Check } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Features, useSession, type Feature } from "@/lib/session";
import { NotFound } from "@/components/layout/app-shell";
import { cn } from "@/lib/utils";

interface Offer {
    section: string;
    title: string;
    text: string;
    points: [string, string][];
    price: string;
}

// Design X7 «Приложение · функция не в тарифе»; prices from «Фича-флаги и платные функции».
const offers: Record<Feature, Offer> = {
    [Features.OrgStructure]: {
        section: "Структура",
        title: "Оргструктура не подключена",
        text: "Сейчас сотрудники работают в подразделениях, которые уже есть, и новых не создать. Подключите оргструктуру, когда появятся филиалы или отделы.",
        points: [
            ["Филиалы и отделы", "дерево подразделений с руководителями и сотрудниками"],
            ["Видимость по подразделениям", "сотрудник видит договоры и клиентов своего подразделения и ниже"],
            ["Роли в подразделении", "менеджер филиала одобряет только свои сделки"],
        ],
        price: "Подключить за 190 BYN в месяц",
    },
    [Features.Informing]: {
        section: "Информирование",
        title: "Информирование не подключено",
        text: "Письма клиентам по событиям договора сейчас не уходят. Подключите информирование, чтобы клиенты узнавали о платежах и изменениях сами.",
        points: [
            ["Подписки на события", "договор заключён, платёж получен, просрочка, скорый платёж"],
            ["Шаблоны писем", "теги договора и клиента, вложения и печатные формы"],
            ["Журнал писем", "что ушло, кому и когда, повторная отправка"],
        ],
        price: "Подключить в тарифе",
    },
};

/** X7: a paid function the company has not bought. The administrators see the offer, the rest of staff no section. */
function FeatureOff({ feature }: { feature: Feature }) {
    const offer = offers[feature];
    const subject = encodeURIComponent(`Подключить: ${offer.title.replace(" не подключена", "").replace(" не подключено", "")}`);
    return (
        <div className="flex grow items-start justify-center px-6 py-12">
            <section aria-labelledby="feature-title" className="flex w-[620px] max-w-full flex-col gap-5 rounded-xl border bg-card p-8">
                <span className="w-fit rounded-full border border-orange-200 bg-orange-50 px-2.5 py-0.5 text-xs font-medium text-orange-800 dark:border-orange-900 dark:bg-orange-950 dark:text-orange-200">
                    Платная функция
                </span>
                <div className="flex flex-col gap-2">
                    <h1 id="feature-title" className="text-[22px] font-semibold tracking-tight">
                        {offer.title}
                    </h1>
                    <p className="leading-relaxed text-foreground/85">{offer.text}</p>
                </div>
                <ul className="flex flex-col gap-3">
                    {offer.points.map(([name, what]) => (
                        <li key={name} className="flex items-start gap-2.5 text-sm">
                            <Check className="mt-0.5 size-4 shrink-0 text-emerald-600" aria-hidden />
                            <span>
                                <span className="font-medium">{name}</span>: {what}
                            </span>
                        </li>
                    ))}
                </ul>
                <div className="flex flex-wrap gap-2">
                    <Button asChild>
                        <a href={`mailto:support@leasecore.by?subject=${subject}`}>{offer.price}</a>
                    </Button>
                    <Button variant="outline" asChild>
                        <a href="https://leasecore.by">Сравнить тарифы</a>
                    </Button>
                </div>
                <p className="text-xs text-muted-foreground">
                    Подключается сразу, данные переносить не нужно. Эту страницу видят администраторы, у остальных сотрудников раздела в меню нет.
                </p>
            </section>
        </div>
    );
}

/** The page of a paid function: itself when the plan has it, the offer for an administrator, «not found» otherwise. */
export function FeaturePage({ feature, children }: { feature: Feature; children: ReactNode }) {
    const { hasFeature, isAdmin, isLoading } = useSession();
    if (isLoading) return null;
    if (hasFeature(feature)) return children;
    return isAdmin ? <FeatureOff feature={feature} /> : <NotFound />;
}

/** X7 inside a page that works without the function: a strip with the offer over what the company can do now. */
export function FeatureOffBanner({ feature, className }: { feature: Feature; className?: string }) {
    const offer = offers[feature];
    const subject = encodeURIComponent(`Подключить: ${offer.title.replace(" не подключена", "").replace(" не подключено", "")}`);
    return (
        <section
            aria-labelledby="feature-banner-title"
            className={cn(
                "flex flex-wrap items-center justify-between gap-4 rounded-xl border border-orange-200 bg-orange-50 px-5 py-4 dark:border-orange-900 dark:bg-orange-950",
                className,
            )}
        >
            <div className="flex min-w-0 flex-col gap-1">
                <h2 id="feature-banner-title" className="text-[15px] font-semibold">
                    {offer.title}
                </h2>
                <p className="max-w-[720px] text-[13px] leading-relaxed text-foreground/85">{offer.text}</p>
            </div>
            <Button asChild variant="outline">
                <a href={`mailto:support@leasecore.by?subject=${subject}`}>{offer.price}</a>
            </Button>
        </section>
    );
}
