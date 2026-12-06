import * as React from "react";
import { Link, Navigate } from "@tanstack/react-router";
import { cn } from "@/lib/utils";
import { Permissions, useSession } from "@/lib/session";
import { useAdminSummary } from "./api";

export type AdminPage = "accounts" | "roles" | "assignments" | "requests" | "audit" | "directory" | "privacy" | "data-rights";

interface SideLink {
    key: AdminPage;
    label: string;
    to: string;
    count?: number;
}

/**
 * Design AdmSide: the panel of Администрирование. On top what needs the administrator (only what has something), then
 * the lists of the section with their sizes. An employee who is not an administrator of access sees the pages they work
 * in: the requests for access and, with audit.read, the journal.
 */
function AdminSide({ active }: { active: AdminPage }) {
    const { has } = useSession();
    const admin = has(Permissions.AccessAdmin);
    const summary = useAdminSummary(admin).data;

    const attention = admin && summary
        ? [
              { label: "Сотрудники без учётной записи", to: "/admin/accounts", search: { create: true }, count: summary.employeesWithoutAccount, tone: "warn" },
              { label: "Учётные записи без лица", to: "/admin/accounts", search: { linked: false }, count: summary.accountsWithoutParty, tone: "warn" },
              { label: "Заблокированы", to: "/admin/accounts", search: { status: "Blocked" }, count: summary.blocked, tone: "warn" },
              { label: "Запросы доступа", to: "/admin/access-requests", search: {}, count: summary.pendingRequests, tone: "warn" },
              { label: "Назначения истекают", to: "/admin/assignments", search: { tab: "Expiring" }, count: summary.expiringAssignments, tone: "muted" },
          ].filter((a) => a.count > 0)
        : [];

    const links: SideLink[] = [
        ...(admin
            ? [
                  { key: "accounts" as const, label: "Учётные записи", to: "/admin/accounts", count: summary?.accounts },
                  { key: "roles" as const, label: "Роли", to: "/admin/roles", count: summary?.roles },
                  { key: "assignments" as const, label: "Назначения", to: "/admin/assignments", count: summary?.assignments },
                  { key: "directory" as const, label: "Active Directory", to: "/admin/directory" },
                  { key: "privacy" as const, label: "Политика конфиденциальности", to: "/admin/privacy-policy" },
                  { key: "data-rights" as const, label: "Обращения и согласия", to: "/admin/privacy-requests" },
              ]
            : []),
        { key: "requests", label: "Доступ к подразделениям", to: "/admin/access-requests" },
        ...(has(Permissions.AuditRead) ? [{ key: "audit" as const, label: "Журнал изменений", to: "/admin/audit" }] : []),
    ];

    return (
        <aside aria-label="Администрирование" className="flex w-60 shrink-0 flex-col gap-5 border-r bg-zinc-50 px-3 pt-5 pb-6">
            <h2 className="px-1.5 text-[15px] font-semibold">Администрирование</h2>
            {attention.length > 0 && (
                <SideGroup title="Требует внимания">
                    {attention.map((a) => (
                        <Link
                            key={a.label}
                            to={a.to}
                            search={a.search as never}
                            className="flex min-h-8 items-center justify-between gap-2 px-2.5 py-1 text-[13px] text-zinc-700 hover:bg-zinc-100"
                        >
                            <span>{a.label}</span>
                            <span
                                className={cn(
                                    "inline-flex h-5 min-w-5 shrink-0 items-center justify-center px-1.5 text-xs font-medium tabular-nums",
                                    a.tone === "warn" ? "bg-amber-100 text-amber-800" : "bg-zinc-200 text-zinc-700",
                                )}
                            >
                                {a.count}
                            </span>
                        </Link>
                    ))}
                </SideGroup>
            )}
            <SideGroup title="Управление">
                {links.map((l) => (
                    <Link
                        key={l.key}
                        to={l.to}
                        search={{} as never}
                        aria-current={l.key === active ? "page" : undefined}
                        className={cn(
                            "flex min-h-8 items-center justify-between gap-2 px-2.5 py-1 text-[13px] text-zinc-700 hover:bg-zinc-100",
                            l.key === active && "bg-card font-medium text-foreground hover:bg-card",
                        )}
                    >
                        <span>{l.label}</span>
                        {l.count !== undefined && <span className="text-xs text-muted-foreground tabular-nums">{l.count}</span>}
                    </Link>
                ))}
            </SideGroup>
        </aside>
    );
}

function SideGroup({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <div className="flex flex-col gap-0.5">
            <span className="px-2.5 pb-1 text-xs text-muted-foreground">{title}</span>
            {children}
        </div>
    );
}

/** A page of Администрирование: the panel on the left, the page on the right. */
export function AdminLayout({ active, children }: { active: AdminPage; children: React.ReactNode }) {
    // Fills the page and never shrinks: squeezed to the window height, the column clipped the table and hid the pager.
    return (
        <div className="flex shrink-0 grow">
            <AdminSide active={active} />
            <div className="flex min-w-0 grow flex-col gap-4 px-8 pt-6 pb-8">{children}</div>
        </div>
    );
}

/** «Администрирование» in the menu: the first page the caller works in. */
export function AdminHome() {
    const { has } = useSession();
    return <Navigate to={has(Permissions.AccessAdmin) ? "/admin/accounts" : "/admin/access-requests"} search={{} as never} replace />;
}
