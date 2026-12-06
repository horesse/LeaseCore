import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useNavigate } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { useAccountAdminAccountlessEmployees } from "@/api/generated/access/access";
import type { AccountKind } from "@/api/generated/model";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { TemporaryPasswordDialog } from "./account-field";
import { useAccessMutations } from "./api";
import { EmployeePicker, PartnerPicker, emptyPartnerChoice, partnerReady, type PartnerChoice } from "./link-dialog";
import { ChoiceCard, Note, Segmented } from "@/components/common/detail-ui";

/** Russian names in Latin letters for a suggested login: «Ковальчук Анна» → «a.kovalchuk». */
const latin: Record<string, string> = {
    а: "a", б: "b", в: "v", г: "g", д: "d", е: "e", ё: "e", ж: "zh", з: "z", и: "i", й: "y", к: "k", л: "l", м: "m", н: "n", о: "o", п: "p", р: "r",
    с: "s", т: "t", у: "u", ф: "f", х: "kh", ц: "ts", ч: "ch", ш: "sh", щ: "shch", ъ: "", ы: "y", ь: "", э: "e", ю: "yu", я: "ya", і: "i", ў: "u",
};
const translit = (word: string) => [...word.toLowerCase()].map((c) => latin[c] ?? (/[a-z0-9]/.test(c) ? c : "")).join("");

export function suggestLogin(fullName: string, email: string | null) {
    if (email) return email.split("@")[0].toLowerCase();
    const [last, first] = fullName.split(/\s+/);
    return first ? `${translit(first)[0]}.${translit(last)}` : translit(last ?? "");
}

/**
 * Design A4 «Новая учётная запись»: for an employee without one (it gets the base role in their unit at once) or for a
 * partner and who of it signs in. The password comes by a link in an e-mail or as a temporary one shown once.
 */
export function NewAccountDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
    const toast = useToast();
    const navigate = useNavigate();
    const { createAccount } = useAccessMutations();
    const employees = useAccountAdminAccountlessEmployees({ query: { enabled: open } });
    const [kind, setKind] = React.useState<AccountKind>("Employee");
    const [employeeId, setEmployeeId] = React.useState<number | null>(null);
    const [partner, setPartner] = React.useState<PartnerChoice>(emptyPartnerChoice);
    const [login, setLogin] = React.useState("");
    const [email, setEmail] = React.useState("");
    const [sendLink, setSendLink] = React.useState(true);
    const [twoFactor, setTwoFactor] = React.useState(true);
    const [created, setCreated] = React.useState<{ login: string; password: string; subject: string } | null>(null);

    React.useEffect(() => {
        if (!open) return;
        setKind("Employee");
        setEmployeeId(null);
        setPartner(emptyPartnerChoice);
        setLogin("");
        setEmail("");
        setSendLink(true);
        setTwoFactor(true);
        createAccount.reset();
    }, [open]);

    // The first employee is the likely one, as in the design.
    React.useEffect(() => {
        const first = employees.data?.[0];
        if (open && kind === "Employee" && employeeId === null && first) chooseEmployee(first.employeeId, first.workEmail);
    }, [employees.data, open, kind]);

    function chooseEmployee(id: number, workEmail: string | null) {
        const employee = employees.data?.find((e) => e.employeeId === id);
        setEmployeeId(id);
        setEmail(workEmail ?? "");
        if (employee) setLogin(suggestLogin(employee.fullName, workEmail));
    }

    const choosePartner = (choice: PartnerChoice) => {
        setPartner(choice);
        const person = choice.partner?.people.find((p) => p.orgEmployeeId === choice.orgEmployeeId);
        if (!login && person?.workEmail) {
            setLogin(person.workEmail);
            setEmail(person.workEmail);
        }
    };

    const employee = employees.data?.find((e) => e.employeeId === employeeId);
    const errors = createAccount.error instanceof ApiError ? createAccount.error.fieldErrors : {};
    const ready = login.trim().length >= 3 && (!sendLink || email.trim().length > 0) && (kind === "Employee" ? employeeId !== null : partnerReady(partner));

    const submit = () => {
        if (!ready) return;
        createAccount.mutate(
            {
                data: {
                    kind,
                    login: login.trim(),
                    email: email.trim() || null,
                    sendLink,
                    requireTwoFactor: twoFactor,
                    employeeId: kind === "Employee" ? employeeId : null,
                    partnerId: kind === "Partner" ? (partner.partner?.partyId ?? null) : null,
                    orgEmployeeId: kind === "Partner" ? partner.orgEmployeeId : null,
                },
            },
            {
                onSuccess: (result) => {
                    onClose();
                    if (result.temporaryPassword) setCreated({ login: login.trim(), password: result.temporaryPassword, subject: result.subject });
                    else {
                        toast.success(`Учётная запись ${login.trim()} создана, письмо отправлено`);
                        void navigate({ to: "/admin/accounts/$subject", params: { subject: result.subject } });
                    }
                },
            },
        );
    };

    return (
        <>
            <EditDrawer
                open={open}
                onClose={onClose}
                size="card"
                title="Новая учётная запись"
                onSubmit={submit}
                footer={
                    <>
                        <Button variant="outline" onClick={onClose}>
                            Отмена
                        </Button>
                        <Button type="submit" pending={createAccount.isPending} disabled={!ready}>
                            {sendLink ? "Создать и отправить письмо" : "Создать"}
                        </Button>
                    </>
                }
            >
                <div className="[&>div]:w-full [&>div>button]:flex-1">
                    <Segmented
                        label="Для кого"
                        items={[
                            { key: "Employee" as const, label: "Для сотрудника" },
                            { key: "Partner" as const, label: "Для партнёра" },
                        ]}
                        current={kind}
                        onSelect={setKind}
                    />
                </div>
                <ErrorBanner error={createAccount.error instanceof ApiError && createAccount.error.status === 400 ? null : createAccount.error} />
                {kind === "Employee" ? (
                    <EmployeePicker value={employeeId} onChange={chooseEmployee} />
                ) : (
                    <PartnerPicker email={email || null} value={partner} onChange={choosePartner} />
                )}
                <div className="grid grid-cols-2 gap-3.5">
                    <Field label="Логин" htmlFor="new-account-login" error={errors.login}>
                        <Input id="new-account-login" className="font-mono" autoComplete="off" value={login} onChange={(e) => setLogin(e.target.value)} />
                    </Field>
                    <Field label="E-mail" htmlFor="new-account-email" error={errors.email}>
                        <Input id="new-account-email" type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} />
                    </Field>
                </div>
                <fieldset className="flex flex-col gap-2">
                    <legend className="mb-2 text-[13px] text-muted-foreground">Как передать доступ</legend>
                    <ChoiceCard name="new-account-delivery" checked={sendLink} onSelect={() => setSendLink(true)}>
                        <span>
                            Письмо со ссылкой для установки пароля <span className="text-muted-foreground">· ссылка действует 30 минут</span>
                        </span>
                    </ChoiceCard>
                    <ChoiceCard name="new-account-delivery" checked={!sendLink} onSelect={() => setSendLink(false)}>
                        Временный пароль — показать один раз
                    </ChoiceCard>
                </fieldset>
                <label className="flex items-center gap-2 text-[13px]">
                    <Checkbox checked={twoFactor} onCheckedChange={(v) => setTwoFactor(v === true)} />
                    Требовать двухфакторный вход при первом входе
                </label>
                <Note>
                    {kind === "Employee"
                        ? `Сразу будет «Базовый доступ»${employee ? ` к подразделению «${employee.unitName}»` : ""}. Другие роли — кнопкой «Назначить роль» в карточке записи.`
                        : "Партнёр увидит только заявления и договоры, в которых участвует. Ролей у партнёрской записи нет."}
                </Note>
            </EditDrawer>
            <TemporaryPasswordDialog
                login={created?.login ?? ""}
                password={created?.password ?? null}
                onClose={() => {
                    const subject = created?.subject;
                    setCreated(null);
                    if (subject) void navigate({ to: "/admin/accounts/$subject", params: { subject } });
                }}
            />
        </>
    );
}
