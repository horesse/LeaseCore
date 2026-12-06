import { useSeasonalAppearance } from "@/lib/seasonal-appearance";
import { useState } from "react";
import { Layout, Result } from "antd";
import { FileQuestion, ShieldOff } from "lucide-react";
import { HomePage } from "@/features/home/home-page";
import { Link, Navigate, Outlet, useRouterState } from "@tanstack/react-router";
import { ErrorBanner } from "@/components/common/error-banner";
import { Skeleton } from "@/components/ui/skeleton";
import { useSession } from "@/lib/session";
import { Sidebar } from "./sidebar";
import { Topbar } from "./topbar";
import { securityPath } from "@/lib/auth";

/** Full-width editors carry their own bar with the way back. */
const fullWidth = [/^\/informing\/templates\/(new|\d+)$/];

export function AppShell() {
    const { isStaff, isPartner, isLoading, error } = useSession();
    const path = useRouterState({ select: (state) => state.location.pathname });
    const [menuOpen, setMenuOpen] = useState(true);
    const winter = useSeasonalAppearance();

    if (fullWidth.some((pattern) => pattern.test(path)) && !error && !isLoading && (isStaff || isPartner)) {
        return <Layout.Content className="flex h-full flex-col overflow-auto"><Outlet /></Layout.Content>;
    }

    return (
        <Layout className="h-full" data-season={winter.active ? "winter" : undefined}>
            <Topbar winter={winter} menuOpen={menuOpen} onToggleMenu={() => setMenuOpen((open) => !open)} />
            <Layout hasSider className="min-h-0">
                {menuOpen && <Sidebar />}
                <Layout.Content className="flex min-w-0 flex-col overflow-auto">
                    {error ? <div className="p-6"><ErrorBanner error={error} /></div>
                        : isLoading ? <Skeleton className="m-6 h-24" />
                        : isStaff || isPartner || path === securityPath ? <Outlet />
                        : <Result icon={<ShieldOff size={28} className="mx-auto text-zinc-400" />}
                            title="Нет доступа к разделам LeaseCore"
                            subTitle="У вашей учётной записи нет роли сотрудника или партнёра. Если вам нужен доступ, обратитесь к администратору." />}
                </Layout.Content>
            </Layout>
        </Layout>
    );
}

export function NotFound() {
    return (
        <Result icon={<FileQuestion size={28} className="mx-auto text-zinc-400" />}
            title="Страница не найдена" subTitle="Её нет или она вам недоступна."
            extra={<Link to="/" className="text-primary">На главную</Link>} />
    );
}

export function Home() {
    const { isPartner, isLoading } = useSession();
    if (isLoading) return null;
    return isPartner ? <Navigate to="/applications" replace /> : <HomePage />;
}
