import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { MoreHorizontal } from "lucide-react";
import { useToast } from "@/components/ui/notification";
import type { AccessRoleRow } from "@/api/generated/model";
import { Button, LinkButton } from "@/components/ui/button";
import { Dropdown } from "antd";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { ErrorBanner } from "@/components/common/error-banner";
import { Modal } from "@/components/common/modal";
import { PageHeader } from "@/components/common/page-header";
import { formatDate } from "@/lib/format";
import { AdminLayout } from "./admin-layout";
import { useAccessMutations, useRoles } from "./api";
import { Badge } from "@/components/common/detail-ui";

/** Where a role is given: a unit (with the units below) or only the whole company. */
export const scopeLabel = (companyOnly: boolean) => (companyOnly ? "вся компания" : "подразделение");

/**
 * Design A5 «Роли»: the roles of the company, each a named set of permissions. The base role every employee holds in
 * their unit comes first; an edit of a role holds for everyone with it at once.
 */
export function RolesPage() {
    const toast = useToast();
    const roles = useRoles();
    const navigate = useNavigate();
    const { deleteRole } = useAccessMutations();
    const [deleting, setDeleting] = React.useState<AccessRoleRow | null>(null);

    return (
        <AdminLayout active="roles">
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Роли" }]}
                title="Роли"
                actions={
                    <LinkButton to="/admin/roles/new" search={{} as never}>
                            Новая роль
                        </LinkButton>
                }
            >
                <p className="max-w-[760px] text-[13px] leading-[1.45] text-zinc-600">
                    Роль — набор разрешений. Назначается сотруднику на подразделение (с дочерними) или на всю компанию. Изменение роли сразу действует для всех, у кого она
                    есть.
                </p>
            </PageHeader>
            <ErrorBanner error={roles.error} />
            {roles.isLoading ? (
                <Skeleton className="h-80" />
            ) : (
                <div className="overflow-hidden border bg-card">
                    <Table>
                        <TableHeader>
                            <TableRow>
                                <TableHead>Роль</TableHead>
                                <TableHead className="text-right">Разрешений</TableHead>
                                <TableHead>Где назначается</TableHead>
                                <TableHead className="text-right">Назначена</TableHead>
                                <TableHead>Изменена</TableHead>
                                <TableHead className="w-12" />
                            </TableRow>
                        </TableHeader>
                        <TableBody>
                            {(roles.data ?? []).map((r) => (
                                <TableRow key={r.id}>
                                    <TableCell className="py-2">
                                        <Link to="/admin/roles/$roleId" params={{ roleId: String(r.id) }} className="font-medium hover:underline">
                                            {r.name}
                                        </Link>
                                        {r.isSystem && <Badge className="ml-2 bg-zinc-100 text-zinc-600">автоматически</Badge>}
                                        <div className="max-w-[420px] truncate text-xs text-muted-foreground">{r.description}</div>
                                    </TableCell>
                                    <TableCell className="text-right tabular-nums">{r.permissions}</TableCell>
                                    <TableCell>
                                        <Badge className={r.companyOnly ? "bg-zinc-100" : undefined}>{scopeLabel(r.companyOnly)}</Badge>
                                    </TableCell>
                                    <TableCell className="text-right tabular-nums">{r.holders}</TableCell>
                                    <TableCell className="text-muted-foreground tabular-nums">{formatDate(r.changedAt)}</TableCell>
                                    <TableCell>
                                        <Dropdown trigger={["click"]} placement="bottomRight" menu={{ items: [
                                            { key: "1", label: <Link to="/admin/roles/$roleId" params={{ roleId: String(r.id) }}>
                                                        Открыть
                                                    </Link> },
                                            { key: "2", label: "Копировать", onClick: () => void navigate({ to: "/admin/roles/new", search: { from: r.id } as never }) },
                                            { key: "3", label: <Link to="/admin/assignments" search={{ role: r.id } as never}>
                                                        Назначения
                                                    </Link> },
                                            ...(!r.isSystem ? [{ key: "4", label: "Удалить", onClick: () => setDeleting(r), danger: true }] : []),
                                        ] }}>
                                            <Button variant="ghost" size="icon" aria-label={`Действия с ролью «${r.name}»`}>
                                                    <MoreHorizontal />
                                                </Button>
                                        </Dropdown>
                                    </TableCell>
                                </TableRow>
                            ))}
                        </TableBody>
                    </Table>
                </div>
            )}
            <Modal
                open={deleting !== null}
                onClose={() => setDeleting(null)}
                size="confirm"
                title="Удалить роль?"
                description={deleting?.name}
                onSubmit={() =>
                    deleting &&
                    deleteRole.mutate({ id: deleting.id }, { onSuccess: () => (toast.success(`Роль «${deleting.name}» удалена`), setDeleting(null)) })
                }
                footer={
                    <>
                        <Button variant="outline" onClick={() => setDeleting(null)}>
                            Отмена
                        </Button>
                        <Button type="submit" variant="destructive" pending={deleteRole.isPending}>
                            Удалить
                        </Button>
                    </>
                }
            >
                <ErrorBanner error={deleteRole.error} />
                <p className="text-[13px] text-zinc-600">Роль без назначений удаляется сразу; её история остаётся в журнале.</p>
            </Modal>
        </AdminLayout>
    );
}
