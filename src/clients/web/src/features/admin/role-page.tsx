import { useUnsavedForm } from "@/lib/use-unsaved-form";
import { FormActions } from "@/components/common/form-page";
import { EditDrawer } from "@/components/common/modal";
import * as React from "react";
import { useNavigate, useParams, useSearch } from "@tanstack/react-router";
import { useToast } from "@/components/ui/notification";
import { useAccessRoleGet, useAccessRoleHistory } from "@/api/generated/access/access";
import type { PermissionDto } from "@/api/generated/model";
import { ApiError } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { AuditTable } from "@/features/audit/audit-table";
import { plural } from "@/features/structure/api";
import { useAccessMutations, usePermissionCatalog } from "./api";
import { Badge } from "@/components/common/detail-ui";

/**
 * Design A6: the editor of a role. The permissions of the constructor by group, each with where it holds (a unit or the
 * whole company) and its code; a permission that implies another takes it along. Two permissions that separate duties
 * are refused together, here as on the server (ORG-21). A new role starts empty or as a copy of another.
 */
export function RolePage() {
    const toast = useToast();
    const params = useParams({ strict: false }) as { roleId?: string };
    const search = useSearch({ strict: false }) as { from?: number };
    const id = params.roleId ? Number(params.roleId) : null;
    const source = id ?? search.from ?? null;
    const role = useAccessRoleGet(source ?? 0, { query: { enabled: source !== null } });
    const catalog = usePermissionCatalog();
    const navigate = useNavigate();
    const { createRole, updateRole } = useAccessMutations();
    const [name, setName] = React.useState("");
    const [description, setDescription] = React.useState("");
    const [held, setHeld] = React.useState<Set<string>>(new Set());
    const [history, setHistory] = React.useState(false);

    React.useEffect(() => {
        if (source === null) {
            setName("");
            setDescription("");
            setHeld(new Set());
        } else if (role.data) {
            setName(id === null ? `${role.data.name} (копия)` : role.data.name);
            setDescription(role.data.description);
            setHeld(new Set(role.data.permissions));
        }
    }, [role.data, source, id]);

    const initialName = id === null && role.data ? `${role.data.name} (копия)` : role.data?.name ?? "";
    const initialDescription = role.data?.description ?? "";
    const initialPermissions = role.data?.permissions ?? [];
    const dirty = !role.isLoading && (name !== initialName || description !== initialDescription ||
        held.size !== initialPermissions.length || initialPermissions.some((permission) => !held.has(permission)));
    const allowNavigation = useUnsavedForm(dirty);

    const permissions = catalog.data?.permissions ?? [];
    const groups = [...new Set(permissions.map((p) => p.group))];
    const conflict = (catalog.data?.conflicts ?? []).find((c) => held.has(c.a) && held.has(c.b));
    const companyOnly = permissions.some((p) => p.scope === "Company" && held.has(p.code));
    const save = id === null ? createRole : updateRole;
    const errors = save.error instanceof ApiError ? save.error.fieldErrors : {};

    const toggle = (p: PermissionDto, on: boolean) =>
        setHeld((current) => {
            const next = new Set(current);
            if (on) {
                next.add(p.code);
                if (p.implies) next.add(p.implies);
            } else {
                next.delete(p.code);
                // What a held permission implies stays: «Подготовка договора» keeps «Просмотр договоров».
                for (const other of permissions) if (other.implies === p.code && next.has(other.code)) next.add(p.code);
            }
            return next;
        });

    const submit = () => {
        const data = { name: name.trim(), description: description.trim() || null, permissions: [...held] };
        if (id === null)
            createRole.mutate(
                { data },
                { onSuccess: (r) => (allowNavigation(), toast.success(`Роль «${r.name}» создана`), void navigate({ to: "/admin/roles/$roleId", params: { roleId: String(r.id) }, replace: true })) },
            );
        else updateRole.mutate({ id, data }, { onSuccess: (r) => toast.success(`Роль «${r.name}» сохранена: изменения уже действуют`) });
    };

    if ((source !== null && role.isLoading) || catalog.isLoading) return <Skeleton className="m-8 h-96" />;
    const title = id === null ? "Новая роль" : (role.data?.name ?? "Роль");

    return (
        <PageBody>
            <PageHeader
                crumbs={[{ label: "Администрирование" }, { label: "Роли", to: "/admin/roles" }, { label: title }]}
                title={title}
                actions={
                    <>
                        {id !== null && (
                            <>
                                <Button variant="outline" onClick={() => void navigate({ to: "/admin/roles/new", search: { from: id } as never })}>
                                    Копировать
                                </Button>
                                <Button variant="outline" onClick={() => setHistory(true)}>
                                    История
                                </Button>
                            </>
                        )}

                    </>
                }
            />
            <ErrorBanner error={role.error ?? (save.error instanceof ApiError && save.error.status === 400 ? null : save.error)} />
            <div className="grid grid-cols-[minmax(0,1fr)_320px] items-start gap-5">
                <div className="flex min-w-0 flex-col gap-4">
                    <section className="grid grid-cols-[minmax(0,0.75fr)_minmax(0,1.25fr)] gap-3.5 border bg-card p-4">
                        <Field label="Название" htmlFor="role-name" error={errors.name}>
                            <Input id="role-name" value={name} onChange={(e) => setName(e.target.value)} />
                        </Field>
                        <Field label="Описание" htmlFor="role-description" error={errors.description}>
                            <Input id="role-description" value={description} onChange={(e) => setDescription(e.target.value)} />
                        </Field>
                    </section>
                    {groups.map((group) => {
                        const items = permissions.filter((p) => p.group === group);
                        return (
                            <section key={group} aria-label={group} className="overflow-hidden border bg-card">
                                <div className="flex h-[43px] items-center justify-between border-b px-4">
                                    <h2 className="text-sm font-semibold">{group}</h2>
                                    <span className="text-xs text-muted-foreground tabular-nums">
                                        {items.filter((p) => held.has(p.code)).length} из {items.length}
                                    </span>
                                </div>
                                {items.map((p) => (
                                    <label key={p.code} className="flex cursor-pointer items-start gap-3 border-b px-4 py-2.5 last:border-b-0 hover:bg-zinc-50">
                                        <Checkbox className="mt-0.5" checked={held.has(p.code)} onCheckedChange={(v) => toggle(p, v === true)} aria-label={p.label} />
                                        <span className="flex min-w-0 grow flex-col">
                                            <span className="text-[13px]">{p.label}</span>
                                            {p.hint && <span className="text-xs text-muted-foreground">{p.hint}</span>}
                                        </span>
                                        <Badge className={p.scope === "Company" ? "bg-zinc-100" : undefined}>{p.scope === "Company" ? "компания" : "подразделение"}</Badge>
                                        <code className="w-[140px] shrink-0 pt-0.5 text-right font-mono text-[11px] text-muted-foreground">{p.code}</code>
                                    </label>
                                ))}
                            </section>
                        );
                    })}
                </div>
                <aside className="sticky top-4 flex flex-col gap-4">
                    <section className="flex flex-col gap-2 border bg-card p-4">
                        <span className="text-xs text-muted-foreground">Разрешений в роли</span>
                        <span className="text-2xl font-semibold tabular-nums">{held.size}</span>
                        <p className="text-[13px] leading-[1.45] text-zinc-700">
                            {role.data && id !== null
                                ? role.data.holders > 0
                                    ? `Назначена ${role.data.holders} ${plural(role.data.holders, "сотруднику", "сотрудникам", "сотрудникам")} в ${role.data.units} ${plural(role.data.units, "подразделении", "подразделениях", "подразделениях")}. Изменения применятся сразу после сохранения.`
                                    : "Пока не назначена. Изменения применятся сразу после сохранения."
                                : "Роль появится в списке и в окне «Назначить роль»."}
                        </p>
                        {companyOnly && <p className="text-[13px] text-zinc-700">С разрешением всей компании роль назначается только на всю компанию.</p>}
                    </section>
                    <section className={conflict ? "flex flex-col gap-2  border border-red-200 bg-red-50 p-4" : "flex flex-col gap-2  border bg-card p-4"}>
                        <h2 className="text-[13px] font-semibold">Разделение обязанностей</h2>
                        {conflict ? (
                            <p role="alert" className="text-[13px] leading-[1.45] text-red-800">
                                «{permissions.find((p) => p.code === conflict.a)?.label}» и «{permissions.find((p) => p.code === conflict.b)?.label}» в одной роли нельзя: {conflict.why}
                            </p>
                        ) : (
                            <ul className="flex flex-col gap-1.5 text-[13px] leading-[1.45] text-zinc-700">
                                {(catalog.data?.conflicts ?? []).map((c) => (
                                    <li key={`${c.a}-${c.b}`}>
                                        «{permissions.find((p) => p.code === c.a)?.label}» и «{permissions.find((p) => p.code === c.b)?.label}» вместе — нельзя: {c.why}
                                    </li>
                                ))}
                            </ul>
                        )}
                    </section>
                    <p className="px-1 text-xs leading-[1.45] text-muted-foreground">Разрешения с меткой «компания» делают роль назначаемой только на всю компанию.</p>
                </aside>
            </div>
            {id !== null && <RoleHistory id={id} open={history} onClose={() => setHistory(false)} />}
            <FormActions>
                <Button variant="outline" onClick={() => void navigate({ to: "/admin/roles" })}>Отмена</Button>
                <Button onClick={submit} pending={save.isPending} disabled={!name.trim() || held.size === 0 || !!conflict}>
                    {id === null ? "Создать роль" : "Сохранить изменения"}
                </Button>
            </FormActions>
        </PageBody>
    );
}

function RoleHistory({ id, open, onClose }: { id: number; open: boolean; onClose: () => void }) {
    const history = useAccessRoleHistory(id, { query: { enabled: open } });
    return (
        <EditDrawer
            open={open}
            onClose={onClose}
            size="card"
            title="История роли"
            footer={
                <Button variant="outline" onClick={onClose}>
                    Закрыть
                </Button>
            }
        >
            {history.isLoading ? <Skeleton className="h-40" /> : history.data && <AuditTable entries={history.data} showObject={false} />}
        </EditDrawer>
    );
}
