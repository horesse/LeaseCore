import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { toast } from "sonner";
import { usePlanList } from "@/api/generated/plans/plans";
import { useTenantCreate } from "@/api/generated/tenants/tenants";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Breadcrumbs, PageTitle } from "@/components/common/page";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { formatMoney } from "@/lib/format";
import { useSession } from "@/lib/session";
import { cn } from "@/lib/utils";

const latin: Record<string, string> = {
    а: "a", б: "b", в: "v", г: "g", д: "d", е: "e", ё: "e", ж: "zh", з: "z", и: "i", й: "i", к: "k", л: "l", м: "m", н: "n",
    о: "o", п: "p", р: "r", с: "s", т: "t", у: "u", ў: "u", ф: "f", х: "h", ц: "c", ч: "ch", ш: "sh", щ: "sch", ы: "y", э: "e",
    ю: "yu", я: "ya", і: "i",
};

/** «Двина Лизинг» → «dvina»: the first word of the name in latin letters, a suggestion the user may change. */
function suggestCode(name: string) {
    const words = name
        .toLowerCase()
        .replace(/[«»"']/g, "")
        .split(/\s+/)
        .filter((w) => w && !["ооо", "оао", "зао", "уп", "чуп", "ип", "лизинг", "leasing"].includes(w));
    const word = (words[0] ?? "")
        .split("")
        .map((c) => latin[c] ?? c)
        .join("")
        .replace(/[^a-z0-9-]/g, "");
    return word.slice(0, 30);
}

const codePattern = /^[a-z][a-z0-9-]{1,29}$/;

function Block({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
    return (
        <section className="grid grid-cols-[240px_1fr] gap-8 border-b py-6 last:border-0">
            <div className="flex flex-col gap-1">
                <h2 className="text-sm font-semibold">{title}</h2>
                {hint && <p className="text-[13px] text-muted-foreground">{hint}</p>}
            </div>
            <div className="flex max-w-[640px] flex-col gap-4">{children}</div>
        </section>
    );
}

/**
 * T9: a new company. The platform writes it in «Подготовка» and the saga prepares it (its database, its organization in
 * Keycloak, LeaseCore's migrations); the first administrator gets the letter to set a password.
 */
export function NewTenantPage() {
    const navigate = useNavigate();
    const invalidate = useInvalidate();
    const { manageTenants } = useSession();
    const plans = usePlanList();
    const create = useTenantCreate({ mutation: { onSuccess: () => invalidate("/api/tenants", "/api/overview", "/api/journal", "/api/plans") } });
    const [name, setName] = React.useState("");
    const [code, setCode] = React.useState("");
    const [codeTouched, setCodeTouched] = React.useState(false);
    const [plan, setPlan] = React.useState("trial");
    const [admin, setAdmin] = React.useState({ lastName: "", firstName: "", middleName: "", email: "", personnelNumber: "" });
    const errors = create.error?.fieldErrors ?? {};
    const id = codeTouched ? code : suggestCode(name);
    const codeError = id && !codePattern.test(id) ? "Латинские строчные буквы, цифры и дефис, от 2 до 30 знаков, первая буква." : errors.id;

    if (!manageTenants) {
        return (
            <div className="p-6">
                <ErrorBanner error="Создавать арендаторов могут владелец платформы и менеджер арендаторов." />
            </div>
        );
    }

    const set = (field: keyof typeof admin) => (e: React.ChangeEvent<HTMLInputElement>) => setAdmin((a) => ({ ...a, [field]: e.target.value }));

    return (
        <div className="flex flex-col pb-8">
            <Breadcrumbs items={[{ label: "Арендаторы", to: "/tenants" }, { label: "Новый арендатор" }]} />
            <PageTitle title="Новый арендатор" />
            <form
                className="flex flex-col px-6"
                onSubmit={(e) => {
                    e.preventDefault();
                    create.mutate(
                        {
                            data: {
                                id,
                                name: name.trim(),
                                plan,
                                administrator: {
                                    email: admin.email.trim(),
                                    lastName: admin.lastName.trim(),
                                    firstName: admin.firstName.trim(),
                                    middleName: admin.middleName.trim() || null,
                                    personnelNumber: admin.personnelNumber.trim() || null,
                                },
                            },
                        },
                        {
                            onSuccess: () => {
                                toast.success(`${name.trim()}: готовим к работе`);
                                void navigate({ to: "/tenants/$id", params: { id }, search: { tab: "provisioning" } });
                            },
                        },
                    );
                }}
            >
                <Block title="Компания" hint="Название видят её сотрудники в приложении и в письмах.">
                    <Field label="Название" htmlFor="name" error={errors.name}>
                        <Input id="name" value={name} onChange={(e) => setName(e.target.value)} required maxLength={200} placeholder="Двина Лизинг" />
                    </Field>
                </Block>
                <Block title="Адрес и вход" hint="Код становится адресом компании и её организацией в Keycloak. После создания не меняется.">
                    <Field label="Код арендатора" htmlFor="code" error={codeError} hint="Латиница, цифры и дефис.">
                        <div className="flex items-center gap-2">
                            <Input
                                id="code"
                                className="w-64 font-mono"
                                value={id}
                                onChange={(e) => {
                                    setCodeTouched(true);
                                    setCode(e.target.value.toLowerCase());
                                }}
                                required
                                maxLength={30}
                                aria-invalid={Boolean(codeError)}
                            />
                            <span className="font-mono text-[13px] text-muted-foreground">.leasecore.by</span>
                        </div>
                    </Field>
                </Block>
                <Block title="Тариф" hint="Пробный период даёт всё, что есть в «Бизнесе», на 14 дней после подготовки.">
                    <div className="grid grid-cols-2 gap-3" role="radiogroup" aria-label="Тариф">
                        {(plans.data ?? [])
                            .filter((p) => !p.archived)
                            .map((p) => (
                                <button
                                    key={p.code}
                                    type="button"
                                    role="radio"
                                    aria-checked={plan === p.code}
                                    onClick={() => setPlan(p.code)}
                                    className={cn(
                                        "flex flex-col gap-1 rounded-lg border bg-card px-4 py-3 text-left outline-none hover:border-zinc-400 focus-visible:ring-[3px] focus-visible:ring-ring/50",
                                        plan === p.code && "border-orange-600 ring-1 ring-orange-600",
                                    )}
                                >
                                    <span className="text-sm font-semibold">{p.name}</span>
                                    <span className="text-[13px] text-muted-foreground">
                                        {p.trial ? "0 BYN · 14 дней" : `${p.priceFrom ? "от " : ""}${formatMoney(p.monthlyPrice)} BYN/мес`}
                                    </span>
                                    <span className="text-xs text-muted-foreground">
                                        {p.features
                                            .filter((f) => f.availability === "Included")
                                            .map((f) => f.name)
                                            .join(", ") || "только ядро"}
                                    </span>
                                </button>
                            ))}
                    </div>
                </Block>
                <Block
                    title="Первый администратор"
                    hint="Получит письмо со ссылкой на установку пароля и при первом входе заполнит свою карточку сотрудника головного подразделения."
                >
                    <div className="grid grid-cols-3 gap-4">
                        <Field label="Фамилия" htmlFor="last-name" error={errors["administrator.lastName"]}>
                            <Input id="last-name" value={admin.lastName} onChange={set("lastName")} required maxLength={100} />
                        </Field>
                        <Field label="Имя" htmlFor="first-name" error={errors["administrator.firstName"]}>
                            <Input id="first-name" value={admin.firstName} onChange={set("firstName")} required maxLength={100} />
                        </Field>
                        <Field label="Отчество" htmlFor="middle-name" error={errors["administrator.middleName"]}>
                            <Input id="middle-name" value={admin.middleName} onChange={set("middleName")} maxLength={100} />
                        </Field>
                    </div>
                    <div className="grid grid-cols-3 gap-4">
                        <Field label="Почта для приглашения" htmlFor="email" className="col-span-2" error={errors["administrator.email"]}>
                            <Input id="email" type="email" value={admin.email} onChange={set("email")} required maxLength={200} />
                        </Field>
                        <Field label="Табельный номер" htmlFor="personnel" hint="По умолчанию 000001" error={errors["administrator.personnelNumber"]}>
                            <Input id="personnel" value={admin.personnelNumber} onChange={set("personnelNumber")} maxLength={20} />
                        </Field>
                    </div>
                </Block>
                <div className="flex flex-col gap-4 pt-2">
                    <ErrorBanner error={create.error} />
                    <div className="flex gap-2">
                        <Button type="submit" pending={create.isPending} disabled={Boolean(codeError)}>
                            Создать и подготовить
                        </Button>
                        <Button type="button" variant="outline" onClick={() => void navigate({ to: "/tenants" })}>
                            Отмена
                        </Button>
                    </div>
                </div>
            </form>
        </div>
    );
}
