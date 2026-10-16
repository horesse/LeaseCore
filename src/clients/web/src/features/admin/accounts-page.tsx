import * as React from "react";
import { Link } from "@tanstack/react-router";
import { toast } from "sonner";
import { ApiError } from "@/api/client";
import type { EmployeeDto as Employee } from "@/api/generated/model";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { Box, PageBody, PageHeader } from "@/components/common/page-header";
import { isWorking, shortName, unitLabel, useEmployees } from "@/features/structure/api";
import { AccountField, TemporaryPasswordDialog, accountBody, accountReady, newAccountChoice, type AccountChoice } from "./account-field";
import { useAccount, useEmployeeMutations, useOrgUnits } from "./api";
import { UnitAccessSection } from "./unit-access-section";
import { UnitRolesSection } from "./unit-roles-section";

/**
 * Who of the staff signs in and with what: the Keycloak account bound to an employee, the roles in units (ORG-19) and
 * access to other units (ORG-18). Hiring in «Структура» makes no account; an administrator binds one here.
 */
export function AccountsPage() {
    const employees = useEmployees();
    const units = useOrgUnits();
    const [withoutOnly, setWithoutOnly] = React.useState(false);
    const [selected, setSelected] = React.useState<Employee | null>(null);
    const [created, setCreated] = React.useState<{ login: string; password: string } | null>(null);

    const working = (employees.data ?? []).filter(isWorking).sort((a, b) => a.fullName.localeCompare(b.fullName, "ru"));
    const without = working.filter((e) => !e.accountSubject).length;
    const rows = withoutOnly ? working.filter((e) => !e.accountSubject) : working;
    const unitOf = (e: Employee) => {
        const u = units.data?.find((x) => x.id === e.unitId);
        return u ? unitLabel(u, units.data ?? []) || u.name : "";
    };

    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Администрирование" }]} title="Учётные записи">
                <p className="text-[13px] text-zinc-600 dark:text-zinc-400">Вход в систему, роли в подразделениях и доступ к чужим подразделениям. Кадровые данные ведутся в «Структуре».</p>
            </PageHeader>
            <ErrorBanner error={employees.error ?? units.error} />
            <label className="flex items-center gap-2 text-[13px]">
                <Checkbox checked={withoutOnly} onCheckedChange={(v) => setWithoutOnly(v === true)} />
                Без учётной записи{without > 0 && <span className="text-muted-foreground">({without})</span>}
            </label>
            {!employees.data ? (
                <Skeleton className="h-60" />
            ) : rows.length === 0 ? (
                <EmptyState title={withoutOnly ? "У всех сотрудников есть учётная запись" : "Сотрудников нет"} />
            ) : (
                <Box>
                    <Table aria-label="Учётные записи сотрудников">
                        <TableHeader>
                            <TableRow>
                                <TableHead className="w-28">Таб. №</TableHead>
                                <TableHead>Сотрудник</TableHead>
                                <TableHead>Подразделение</TableHead>
                                <TableHead>Учётная запись</TableHead>
                                <TableHead className="w-32" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {rows.map((e) => (
                                <TableRow key={e.id}>
                                    <TableCell className="font-mono text-xs">{e.personnelNumber}</TableCell>
                                    <TableCell>
                                        <Link to="/structure/employees/$employeeId" params={{ employeeId: String(e.id) }} className="font-medium hover:underline">
                                            {e.fullName}
                                        </Link>
                                        <div className="text-xs text-muted-foreground">{e.position}</div>
                                    </TableCell>
                                    <TableCell className="text-[13px]">{unitOf(e)}</TableCell>
                                    <TableCell>
                                        <AccountLogin subject={e.accountSubject} />
                                    </TableCell>
                                    <TableCell className="text-right">
                                        <Button variant="outline" size="sm" onClick={() => setSelected(e)}>
                                            {e.accountSubject ? "Открыть" : "Привязать"}
                                        </Button>
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </Box>
            )}
            <AccountModal
                employee={selected ? (employees.data?.find((e) => e.id === selected.id) ?? selected) : null}
                onClose={() => setSelected(null)}
                onCreated={(login, password) => setCreated({ login, password })}
            />
            <TemporaryPasswordDialog login={created?.login ?? ""} password={created?.password ?? null} onClose={() => setCreated(null)} />
        </PageBody>
    );
}

function AccountLogin({ subject }: { subject: string | null }) {
    const account = useAccount({ subject: subject ?? undefined });
    if (!subject) return <span className="text-[13px] text-orange-700 dark:text-orange-400">Нет</span>;
    if (account.isLoading) return <Skeleton className="h-4 w-28" />;
    if (!account.data) return <span className="text-[13px] text-destructive">Не найдена в Keycloak</span>;
    return (
        <span className="font-mono text-xs">
            {account.data.login}
            {!account.data.enabled && <span className="ml-2 font-sans text-destructive">отключена</span>}
        </span>
    );
}

function AccountModal({ employee, onClose, onCreated }: { employee: Employee | null; onClose: () => void; onCreated: (login: string, password: string) => void }) {
    const { bindAccount } = useEmployeeMutations();
    const units = useOrgUnits();
    const current = useAccount({ subject: employee?.accountSubject ?? undefined });
    const [account, setAccount] = React.useState<AccountChoice>(newAccountChoice());
    const errors = bindAccount.error instanceof ApiError ? bindAccount.error.fieldErrors : {};
    const id = employee?.id;

    React.useEffect(() => {
        if (!employee) return;
        setAccount({ ...newAccountChoice(employee.accountSubject), login: current.data?.login ?? "" });
        bindAccount.reset();
    }, [id, current.data]);

    const unchanged = account.mode === "existing" && account.subject === (employee?.accountSubject ?? null);
    const submit = () => {
        if (!employee || !accountReady(account) || unchanged) return;
        const login = account.mode === "new" ? account.account.login.trim() : account.login.trim();
        bindAccount.mutate(
            { id: employee.id, data: accountBody(account) },
            {
                onSuccess: (x) => {
                    toast.success(`Учётная запись ${login} привязана к ${shortName(x.fullName)}`);
                    if (x.temporaryPassword) onCreated(login, x.temporaryPassword);
                },
            },
        );
    };

    return (
        <Modal
            open={employee !== null}
            onClose={onClose}
            size="card"
            title={employee?.fullName ?? ""}
            description={employee ? `Табельный ${employee.personnelNumber} · ${employee.position}` : undefined}
            footer={
                <>
                    <Button variant="outline" onClick={onClose}>
                        Закрыть
                    </Button>
                    <Button onClick={submit} pending={bindAccount.isPending} disabled={!accountReady(account) || unchanged}>
                        Привязать учётную запись
                    </Button>
                </>
            }
        >
            <ErrorBanner error={bindAccount.error instanceof ApiError && bindAccount.error.status === 400 ? null : bindAccount.error} />
            <div className="grid grid-cols-2 gap-4">
                <AccountField value={account} onChange={setAccount} employeeId={employee?.id} errors={errors} />
            </div>
            {employee?.accountSubject && units.data && (
                <>
                    <UnitRolesSection employee={employee} units={units.data} />
                    <UnitAccessSection employee={employee} units={units.data} />
                </>
            )}
        </Modal>
    );
}
