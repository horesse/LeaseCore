import { Table, TableBody, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EditDrawer, Modal } from "@/components/common/modal";
import * as React from "react";
import { Link, useParams } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import { useAccountAdminGet } from "@/api/generated/access/access";
import type { AccountCardDto, AssignmentRow } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Dropdown } from "antd";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { EMPTY, formatDate, formatMoment } from "@/lib/format";
import { initials, kindLabels, roleLabel } from "@/features/parties/api";
import { TemporaryPasswordDialog } from "./account-field";
import { daysUntil, inDays, untilLabel, useAccessMutations, useEmployeeAccess } from "./api";
import { AssignDialog } from "./assign-dialog";
import { LinkDialog } from "./link-dialog";
import { Badge, Card, ChoiceCard, StatusPill } from "@/components/common/detail-ui";

/** «08.10 09:14»: a line of a short journal. */
const shortMoment = (iso: string) => formatMoment(iso).replace(/\.\d{4}/, "");

/**
 * Design A2: an account. Whom it is linked to and the roles the employee holds, how they sign in, the open sessions and
 * the journal of the account; the administrator resets the password, ends sessions and blocks the account from here.
 */
/** Sessions shown before «Показать все»: an account signed in from many places would push the journal off the page. */
const SESSIONS = 5;

export function AccountPage() {
    const toast = useToast();
    const { subject } = useParams({ from: "/admin/accounts/$subject" });
    const card = useAccountAdminGet(subject);
    const account = card.data;
    const [linking, setLinking] = React.useState(false);
    const [resetting, setResetting] = React.useState(false);
    const [editing, setEditing] = React.useState(false);
    const [allSessions, setAllSessions] = React.useState(false);
    const [assigning, setAssigning] = React.useState(false);
    const [password, setPassword] = React.useState<string | null>(null);
    const m = useAccessMutations();
    const can = (action: AccountCardDto["actions"][number]) => account?.actions.includes(action) ?? false;
    const busy = m.block.isPending || m.unblock.isPending || m.endSessions.isPending || m.unlink.isPending;

    if (card.isLoading) return <Skeleton className="m-8 h-96" />;
    if (!account) return <ErrorBanner error={card.error} />;

    const kind = account.kind === "Employee" ? "Сотрудник" : "Партнёр";
    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Учётные записи", to: "/admin/accounts" }, { label: account.login }]}
                title={
                    <span className="flex items-center gap-2.5">
                        <span className="font-mono">{account.login}</span>
                        <StatusPill status={account.status} />
                    </span>
                }
                actions={
                    <>
                        {can("ResetPassword") && (
                            <Button variant="outline" onClick={() => setResetting(true)}>
                                Сбросить пароль
                            </Button>
                        )}
                        {can("EndSessions") && (
                            <Button
                                variant="outline"
                                disabled={busy}
                                onClick={() => m.endSessions.mutate({ subject, data: { sessionId: null } }, { onSuccess: () => toast.success("Сеансы завершены") })}
                            >
                                Завершить сеансы
                            </Button>
                        )}
                        {can("Block") && (
                            <Button
                                variant="outline"
                                className="text-red-700 hover:text-red-800"
                                disabled={busy}
                                onClick={() => m.block.mutate({ subject }, { onSuccess: () => toast.success(`${account.login} заблокирована`) })}
                            >
                                Заблокировать
                            </Button>
                        )}
                        {can("Unblock") && (
                            <Button variant="outline" disabled={busy} onClick={() => m.unblock.mutate({ subject }, { onSuccess: () => toast.success(`${account.login} разблокирована`) })}>
                                Разблокировать
                            </Button>
                        )}
                    </>
                }
            >
                <span className="text-[13px] text-muted-foreground">
                    {kind}
                    {account.createdAt && ` · создана ${formatDate(account.createdAt)}`}
                    {account.createdByName && ` администратором ${account.createdByName}`}
                </span>
            </PageHeader>
            <ErrorBanner error={m.block.error ?? m.unblock.error ?? m.endSessions.error ?? m.unlink.error} />
            <div className="grid grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)] items-start gap-5">
                <div className="flex min-w-0 flex-col gap-5">
                    <PersonCard
                        account={account}
                        onLink={() => setLinking(true)}
                        onUnlink={() => m.unlink.mutate({ subject }, { onSuccess: () => toast.success("Связь с лицом снята") })}
                        canUnlink={can("Unlink")}
                    />
                    {account.person?.employeeId && <AssignmentsCard employeeId={account.person.employeeId} canAssign={can("AssignRole")} onAssign={() => setAssigning(true)} />}
                </div>
                <div className="flex min-w-0 flex-col gap-5">
                    <Card
                        title="Вход"
                        actions={
                            can("EditLogin") && (
                                <Button variant="outline" size="sm" onClick={() => setEditing(true)}>
                                    Изменить
                                </Button>
                            )
                        }
                    >
                        <dl className="grid grid-cols-[150px_minmax(0,1fr)] gap-x-3 gap-y-2.5 px-4 py-3.5 text-[13px]">
                            <dt className="text-muted-foreground">Логин</dt>
                            <dd className="font-mono">{account.login}{account.federated && <span className="ml-2 font-sans text-muted-foreground">· Active Directory</span>}</dd>
                            <dt className="text-muted-foreground">E-mail</dt>
                            <dd>
                                {account.email ?? EMPTY}{" "}
                                {account.email && (
                                    <span className={account.emailVerified ? "text-green-700" : "text-muted-foreground"}>
                                        {account.emailVerified ? "подтверждён" : "не подтверждён"}
                                    </span>
                                )}
                            </dd>
                            <dt className="text-muted-foreground">Двухфакторный вход</dt>
                            <dd>{account.twoFactor ? "Включён · приложение" : account.twoFactorRequired ? "Обязателен, ещё не настроен" : "Не включён"}</dd>
                            <dt className="text-muted-foreground">Пароль изменён</dt>
                            <dd>{account.passwordChangedAt ? formatDate(account.passwordChangedAt) : EMPTY}</dd>
                            <dt className="text-muted-foreground">Последний вход</dt>
                            <dd className="tabular-nums">{account.lastSignIn ? formatMoment(account.lastSignIn) : "не входил"}</dd>
                        </dl>
                    </Card>
                    <Card title={`Активные сеансы · ${account.sessions.length}`}>
                        {account.sessions.length === 0 ? (
                            <p className="px-4 py-3.5 text-[13px] text-muted-foreground">Открытых сеансов нет.</p>
                        ) : (
                            <>
                            {account.sessions.slice(0, allSessions ? undefined : SESSIONS).map((s, i) => (
                                <div key={s.id} className={i > 0 ? "flex items-center justify-between gap-3 border-t px-4 py-2.5" : "flex items-center justify-between gap-3 px-4 py-2.5"}>
                                    <span className="flex flex-col text-[13px]">
                                        <b className="font-medium">{s.browser}</b>
                                        <span className="text-muted-foreground">
                                            с {formatMoment(s.started)}
                                            {s.ipAddress && ` · ${s.ipAddress}`}
                                        </span>
                                    </span>
                                    {Date.now() - Date.parse(s.lastAccess) < 5 * 60_000 ? (
                                        <span className="text-xs text-muted-foreground">сейчас</span>
                                    ) : (
                                        <Button
                                            variant="outline"
                                            size="sm"
                                            disabled={busy}
                                            onClick={() => m.endSessions.mutate({ subject, data: { sessionId: s.id } }, { onSuccess: () => toast.success("Сеанс завершён") })}
                                        >
                                            Завершить
                                        </Button>
                                    )}
                                </div>
                            ))}
                            {account.sessions.length > SESSIONS && (
                                <button type="button" className="border-t px-4 py-2.5 text-left text-[13px] underline underline-offset-4" onClick={() => setAllSessions((v) => !v)}>
                                    {allSessions ? "Свернуть" : `Показать все ${account.sessions.length}`}
                                </button>
                            )}
                            </>
                        )}
                    </Card>
                    <Card
                        title="Журнал"
                        actions={
                            <Link to="/admin/audit" search={{ q: account.login } as never} className="text-[13px] underline underline-offset-4">
                                Весь журнал
                            </Link>
                        }
                    >
                        {account.journal.length === 0 ? (
                            <p className="px-4 py-3.5 text-[13px] text-muted-foreground">Записей пока нет.</p>
                        ) : (
                            account.journal.map((line, i) => (
                                <div key={i} className={i > 0 ? "grid grid-cols-[84px_minmax(0,1fr)] gap-3 border-t px-4 py-2.5 text-[13px]" : "grid grid-cols-[84px_minmax(0,1fr)] gap-3 px-4 py-2.5 text-[13px]"}>
                                    <span className="font-mono text-xs leading-5 text-muted-foreground">{shortMoment(line.at)}</span>
                                    <span>{line.text}</span>
                                </div>
                            ))
                        )}
                    </Card>
                </div>
            </div>
            <LinkDialog account={linking ? { subject, login: account.login, email: account.email, kind: account.kind } : null} onClose={() => setLinking(false)} />
            <ResetPasswordDialog open={resetting} account={account} onClose={() => setResetting(false)} onPassword={setPassword} />
            <ChangeLoginDialog open={editing} account={account} onClose={() => setEditing(false)} />
            <TemporaryPasswordDialog login={account.login} password={password} onClose={() => setPassword(null)} />
            {account.person?.employeeId && (
                <AssignDialog
                    open={assigning}
                    onClose={() => setAssigning(false)}
                    employee={{ id: account.person.employeeId, name: account.person.name }}
                />
            )}
        </PageBody>
    );
}

function PersonCard({ account, onLink, onUnlink, canUnlink }: { account: AccountCardDto; onLink: () => void; onUnlink: () => void; canUnlink: boolean }) {
    const person = account.person;
    return (
        <Card
            title="Лицо"
            actions={
                <>
                    <Button variant="outline" size="sm" onClick={onLink}>
                        {person ? "Изменить связь" : "Связать"}
                    </Button>
                    {person && canUnlink && (
                        <Button variant="outline" size="sm" onClick={onUnlink}>
                            Отвязать
                        </Button>
                    )}
                </>
            }
        >
            {person ? (
                <div className="flex gap-3.5 px-4 pt-4 pb-2">
                    <span aria-hidden className="flex size-11 shrink-0 items-center justify-center bg-zinc-100 text-sm font-semibold text-zinc-700">
                        {initials(person.name)}
                    </span>
                    <div className="flex min-w-0 flex-col gap-1 text-[13px]">
                        <Link to="/parties/$partyId" params={{ partyId: String(person.partyId) }} className="text-sm font-semibold hover:underline">
                            {person.name}
                        </Link>
                        <span className="flex flex-wrap items-center gap-1.5 text-zinc-600">
                            {kindLabels[person.partyKind]}
                            {person.roles.length > 0 && " · роли:"}
                            {person.roles.map((r) => (
                                <Badge key={r}>{roleLabel({ kind: r, partnerKind: null } as never)}</Badge>
                            ))}
                        </span>
                        {person.details && <span className="text-zinc-600">{person.details}</span>}
                    </div>
                </div>
            ) : (
                <div className="flex items-center gap-2 px-4 pt-4 pb-2 text-[13px]">
                    <Badge className="border-amber-200 bg-amber-50 text-amber-800">Не связана</Badge>
                    <span className="text-muted-foreground">Пока запись не связана с лицом, у неё нет доступа к данным.</span>
                </div>
            )}
            <p className="px-4 pt-1 pb-4 text-xs leading-[1.45] text-muted-foreground">
                {account.kind === "Employee"
                    ? "Учётная запись сотрудника связывается только с физлицом, у которого есть роль «Работник». При увольнении запись блокируется, назначения закрываются."
                    : "Партнёрская учётная запись видит только заявления и договоры, в которых партнёр участвует."}
            </p>
        </Card>
    );
}

/** Design A2 «Назначения доступа»: the base role first, then what is in force or to come. */
function AssignmentsCard({ employeeId, canAssign, onAssign }: { employeeId: number; canAssign: boolean; onAssign: () => void }) {
    const toast = useToast();
    const access = useEmployeeAccess(employeeId);
    const { close } = useAccessMutations();
    const rows = (access.data?.assignments ?? []).filter((a) => a.state === "Active" || a.state === "Upcoming");
    return (
        <Card
            title="Назначения доступа"
            actions={
                canAssign && (
                    <Button size="sm" onClick={onAssign}>
                        Назначить роль
                    </Button>
                )
            }
        >
            {access.isLoading ? (
                <Skeleton className="m-4 h-24" />
            ) : (
                <Table className="w-full text-[13px]">
                    <TableHeader>
                        <TableRow className="h-[34px] border-b bg-zinc-50 text-left text-muted-foreground">
                            <TableHead className="px-4 font-medium">Роль</TableHead>
                            <TableHead className="px-4 font-medium">Где</TableHead>
                            <TableHead className="px-4 font-medium">До</TableHead>
                            <TableHead className="px-4 font-medium">Основание</TableHead>
                            <TableHead className="w-12" />
                        </TableRow>
                    </TableHeader>
                    <TableBody>
                        {rows.map((a) => (
                            <AssignmentLine key={a.id ?? "base"} row={a} onClose={() => a.id && close.mutate({ id: a.id }, { onSuccess: () => toast.success(`Роль «${a.roleName}» закрыта`) })} />
                        ))}
                    </TableBody>
                </Table>
            )}
        </Card>
    );
}

function AssignmentLine({ row, onClose }: { row: AssignmentRow; onClose: () => void }) {
    const left = row.endsOn ? daysUntil(row.endsOn) : null;
    return (
        <tr className="h-[42px] border-b last:border-b-0">
            <td className="px-4 font-medium">{row.roleName}</td>
            <td className="px-4">{row.where}</td>
            <td className="px-4 whitespace-nowrap tabular-nums">
                {row.state === "Upcoming" ? `с ${formatDate(row.startsOn)}, ` : ""}
                {untilLabel(row)}
                {row.expiresSoon && left !== null && <Badge className="ml-2 border-amber-200 bg-amber-50 text-amber-800">{inDays(left)}</Badge>}
            </td>
            <td className="px-4 text-muted-foreground">{row.id === null ? "автоматически" : row.basis}</td>
            <td className="pr-2">
                {row.actions.includes("Close") && (
                    <Dropdown trigger={["click"]} placement="bottomRight" menu={{ items: [
                        { key: "1", label: "Закрыть назначение", onClick: onClose },
                    ] }}>
                        <Button variant="ghost" size="icon" aria-label={`Действия с ролью «${row.roleName}»`}>
                                <MoreHorizontal />
                            </Button>
                    </Dropdown>
                )}
            </td>
        </tr>
    );
}

function ResetPasswordDialog({
    open,
    account,
    onClose,
    onPassword,
}: {
    open: boolean;
    account: AccountCardDto;
    onClose: () => void;
    onPassword: (password: string) => void;
}) {
    const toast = useToast();
    const { resetPassword } = useAccessMutations();
    const [link, setLink] = React.useState(true);
    React.useEffect(() => {
        if (open) {
            setLink(!!account.email);
            resetPassword.reset();
        }
    }, [open]);
    return (
        <Modal
            open={open}
            onClose={onClose}
            size="confirm"
            title="Сбросить пароль?"
            description={<span className="font-mono">{account.login}</span>}
            onSubmit={() =>
                resetPassword.mutate(
                    { subject: account.subject, data: { sendLink: link } },
                    {
                        onSuccess: (r) => {
                            onClose();
                            if (r.temporaryPassword) onPassword(r.temporaryPassword);
                            else toast.success(`Письмо отправлено на ${account.email}`);
                        },
                    },
                )
            }
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={resetPassword.isPending}>
                        Сбросить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={resetPassword.error} />
            <ChoiceCard name="reset-delivery" checked={link} onSelect={() => setLink(true)} className={account.email ? undefined : "pointer-events-none opacity-50"}>
                Письмо со ссылкой на {account.email ?? "e-mail (не указан)"}
            </ChoiceCard>
            <ChoiceCard name="reset-delivery" checked={!link} onSelect={() => setLink(false)}>
                Временный пароль — показать один раз
            </ChoiceCard>
            <p className="text-[13px] text-muted-foreground">Открытые сеансы завершатся, при входе Keycloak попросит задать новый пароль.</p>
        </Modal>
    );
}

function ChangeLoginDialog({ open, account, onClose }: { open: boolean; account: AccountCardDto; onClose: () => void }) {
    const toast = useToast();
    const { changeLogin } = useAccessMutations();
    const [email, setEmail] = React.useState("");
    const [twoFactor, setTwoFactor] = React.useState(false);
    React.useEffect(() => {
        if (open) {
            setEmail(account.email ?? "");
            setTwoFactor(account.twoFactorRequired || account.twoFactor);
            changeLogin.reset();
        }
    }, [open]);
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            title="Вход"
            description={<span className="font-mono">{account.login}</span>}
            onSubmit={() =>
                changeLogin.mutate({ subject: account.subject, data: { email: account.federated ? null : email.trim(), requireTwoFactor: twoFactor } }, { onSuccess: () => (toast.success("Сохранено"), onClose()) })
            }
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Отмена
                    </Button>
                    <Button type="submit" pending={changeLogin.isPending} disabled={!account.federated && !email.trim()}>
                        Сохранить
                    </Button>
                </>
            }
        >
            <ErrorBanner error={changeLogin.error} />
            <Field label="E-mail" htmlFor="login-email" hint={account.federated ? "Адрес из корпоративного каталога" : "Новый адрес нужно будет подтвердить"}>
                <Input id="login-email" type="email" value={email} readOnly={account.federated} onChange={(e) => setEmail(e.target.value)} />
            </Field>
            <label className="flex items-center gap-2 text-[13px]">
                <Checkbox checked={twoFactor} disabled={account.twoFactor} onCheckedChange={(v) => setTwoFactor(v === true)} />
                {account.twoFactor ? "Двухфакторный вход подключён" : "Запросить настройку 2FA при следующем входе"}
            </label>
        </EditDrawer>
    );
}
