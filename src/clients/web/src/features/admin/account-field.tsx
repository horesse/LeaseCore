import * as React from "react";
import { Check, Copy } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Input } from "@/components/ui/input";
import { Field } from "@/components/common/field";
import type { NewAccountRequest } from "@/api/generated/model";
import { useDebounced } from "@/lib/use-debounced";
import { cn } from "@/lib/utils";
import { useAccount } from "./api";

/** A Keycloak account created with the employee: how the password reaches them and whether a second factor is due. */
type NewAccount = Required<NewAccountRequest>;

/** The account part of the employee form: an existing Keycloak user found by login, or a new one. */
export interface AccountChoice {
    mode: "existing" | "new";
    /** Existing: what the administrator typed. */
    login: string;
    /** Existing: the subject of the found, free account; null until one is found. */
    subject: string | null;
    account: NewAccount;
}

export const newAccountChoice = (subject: string | null = null): AccountChoice => ({
    mode: "existing",
    login: "",
    subject,
    account: { login: "", email: null, sendLink: false, requireTwoFactor: false },
});

/** What goes to the API: the subject of an existing account or the account to create. */
export const accountBody = (choice: AccountChoice) =>
    choice.mode === "new"
        ? { accountSubject: null, newAccount: { ...choice.account, login: choice.account.login.trim(), email: choice.account.email?.trim() || null } }
        : { accountSubject: choice.subject, newAccount: null };

export const accountReady = (choice: AccountChoice) =>
    choice.mode === "new" ? choice.account.login.trim().length >= 3 && (!choice.account.sendLink || !!choice.account.email?.trim()) : choice.subject !== null;

export function AccountField({
    value,
    onChange,
    employeeId,
    errors,
}: {
    value: AccountChoice;
    onChange: (value: AccountChoice) => void;
    /** The employee being edited: their own account is not «taken». */
    employeeId?: number;
    errors: Record<string, string[]>;
}) {
    const login = useDebounced(value.login.trim());
    const found = useAccount({ login: value.mode === "existing" && login.length >= 3 ? login : undefined });
    const account = found.data;
    const taken = account && account.employeeId !== null && account.employeeId !== employeeId;
    const usable = account && account.enabled && !taken ? account.subject : null;

    // The subject follows the lookup: only a found, enabled, free account can be chosen.
    React.useEffect(() => {
        if (value.mode === "existing" && login.length >= 3 && login === value.login.trim() && !found.isFetching && value.subject !== usable)
            onChange({ ...value, subject: usable });
    }, [usable, found.isFetching, login, value.mode]);

    const set = (patch: Partial<NewAccount>) => onChange({ ...value, account: { ...value.account, ...patch } });

    return (
        <div className="col-span-2 flex flex-col gap-3 rounded-lg border p-3">
            <div className="flex items-center justify-between">
                <span className="text-sm font-medium">Учётная запись Keycloak</span>
                <div role="radiogroup" aria-label="Учётная запись" className="flex gap-1 rounded-lg bg-zinc-100 p-1">
                    {(["existing", "new"] as const).map((m) => (
                        <button
                            key={m}
                            type="button"
                            role="radio"
                            aria-checked={value.mode === m}
                            onClick={() => onChange({ ...value, mode: m })}
                            className={value.mode === m ? "h-7 rounded-md bg-background px-3 text-[13px] font-medium shadow-sm" : "h-7 rounded-md px-3 text-[13px] text-muted-foreground"}
                        >
                            {m === "existing" ? "Существующая" : "Создать новую"}
                        </button>
                    ))}
                </div>
            </div>
            {value.mode === "existing" ? (
                <Field label="Логин" htmlFor="account-login" error={errors.accountSubject}>
                    <Input
                        id="account-login"
                        className="font-mono"
                        placeholder="например, minsk1.manager"
                        autoComplete="off"
                        value={value.login}
                        onChange={(e) => onChange({ ...value, login: e.target.value, subject: null })}
                    />
                    <AccountStatus login={login} typed={value.login.trim()} loading={found.isFetching} account={account} taken={!!taken} />
                </Field>
            ) : (
                <>
                    <div className="grid grid-cols-2 gap-4">
                        <Field label="Логин" htmlFor="new-login" error={errors["newAccount.Login"] ?? errors.accountSubject} hint="Латиница, цифры, точка">
                            <Input id="new-login" className="font-mono" autoComplete="off" value={value.account.login} onChange={(e) => set({ login: e.target.value })} />
                        </Field>
                        <Field label="Эл. почта" htmlFor="new-email" error={errors["newAccount.Email"]}>
                            <Input id="new-email" type="email" autoComplete="off" value={value.account.email ?? ""} onChange={(e) => set({ email: e.target.value || null })} />
                        </Field>
                    </div>
                    <fieldset className="flex flex-col gap-2">
                        <legend className="mb-2 text-[13px] text-muted-foreground">Как передать доступ</legend>
                        {([true, false] as const).map((link) => (
                            <label
                                key={String(link)}
                                className={cn(
                                    "flex cursor-pointer items-center gap-3 rounded-[10px] border px-3.5 py-2.5 text-[13px]",
                                    value.account.sendLink === link && "border-foreground ring-1 ring-foreground",
                                )}
                            >
                                <input type="radio" name="account-delivery" checked={value.account.sendLink === link} onChange={() => set({ sendLink: link })} />
                                {link ? (
                                    <span>
                                        Письмо со ссылкой для установки пароля <span className="text-muted-foreground">· ссылка действует 30 минут</span>
                                    </span>
                                ) : (
                                    "Временный пароль — показать один раз"
                                )}
                            </label>
                        ))}
                    </fieldset>
                    <label className="flex items-center gap-2 text-[13px]">
                        <Checkbox checked={value.account.requireTwoFactor} onCheckedChange={(v) => set({ requireTwoFactor: v === true })} />
                        Требовать двухфакторный вход при первом входе
                    </label>
                    <p className="text-xs text-muted-foreground">Сразу будет «Базовый доступ» к своему подразделению. Другие роли назначает администратор в карточке учётной записи.</p>
                </>
            )}
        </div>
    );
}

function AccountStatus({
    login,
    typed,
    loading,
    account,
    taken,
}: {
    login: string;
    typed: string;
    loading: boolean;
    account: ReturnType<typeof useAccount>["data"];
    taken: boolean;
}) {
    if (typed.length < 3) return <p className="text-xs text-muted-foreground">Введите логин пользователя в Keycloak.</p>;
    if (loading || login !== typed) return <p className="text-xs text-muted-foreground">Ищем в Keycloak…</p>;
    if (!account)
        return (
            <p role="status" className="text-xs text-destructive">
                В Keycloak нет пользователя «{typed}». Проверьте логин или создайте новую учётную запись.
            </p>
        );
    if (taken)
        return (
            <p role="status" className="text-xs text-destructive">
                Уже привязана к сотруднику {account.boundTo}.
            </p>
        );
    if (!account.enabled)
        return (
            <p role="status" className="text-xs text-destructive">
                Учётная запись отключена в Keycloak.
            </p>
        );
    return (
        <p role="status" className="flex items-center gap-1 text-xs text-emerald-700">
            <Check className="size-3.5" />
            Найдена: {[account.fullName, account.email].filter(Boolean).join(" · ") || account.login}
        </p>
    );
}

/** Shown once after an account was created: the administrator hands the password over. */
export function TemporaryPasswordDialog({ login, password, onClose }: { login: string; password: string | null; onClose: () => void }) {
    return (
        <Dialog open={password !== null} onOpenChange={(o) => !o && onClose()}>
            <DialogContent>
                <DialogHeader>
                    <DialogTitle>Учётная запись создана</DialogTitle>
                    <DialogDescription>
                        Передайте сотруднику логин и временный пароль. Пароль показывается один раз, при первом входе Keycloak попросит задать свой.
                    </DialogDescription>
                </DialogHeader>
                <dl className="grid grid-cols-[120px_minmax(0,1fr)] items-center gap-x-4 gap-y-2 text-[13px]">
                    <dt className="text-muted-foreground">Логин</dt>
                    <dd className="font-mono">{login}</dd>
                    <dt className="text-muted-foreground">Пароль</dt>
                    <dd className="flex items-center gap-2">
                        <span data-testid="temporary-password" className="font-mono text-base">
                            {password}
                        </span>
                        <Button
                            variant="ghost"
                            size="icon"
                            aria-label="Скопировать пароль"
                            onClick={() => password && void navigator.clipboard?.writeText(password).then(() => toast.success("Пароль скопирован"))}
                        >
                            <Copy />
                        </Button>
                    </dd>
                </dl>
                <DialogFooter>
                    <Button onClick={onClose}>Готово</Button>
                </DialogFooter>
            </DialogContent>
        </Dialog>
    );
}
