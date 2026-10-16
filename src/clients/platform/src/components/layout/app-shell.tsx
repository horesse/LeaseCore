import { Link, Outlet } from "@tanstack/react-router";
import { ErrorBanner } from "@/components/common/error-banner";
import { useSession } from "@/lib/session";
import { Sidebar } from "./sidebar";
import { Topbar } from "./topbar";

export function AppShell() {
    const { me, isLoading, error } = useSession();

    return (
        <div className="flex h-full">
            <div className="contents print:hidden">
                <Sidebar />
            </div>
            <div className="flex min-w-0 grow flex-col">
                <div className="contents print:hidden">
                    <Topbar />
                </div>
                <main className="flex min-h-0 grow flex-col overflow-auto">
                    {error ? (
                        <div className="p-6">
                            <ErrorBanner error={error} />
                        </div>
                    ) : isLoading ? null : me && me.roles.length > 0 ? (
                        <Outlet />
                    ) : (
                        <NoRole />
                    )}
                </main>
            </div>
        </div>
    );
}

function NoRole() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex max-w-md flex-col gap-2">
                <h1 className="text-lg font-semibold">Нет доступа к платформе</h1>
                <p className="text-sm text-muted-foreground">У вашей учётной записи нет роли администратора платформы. Роли выдаёт владелец платформы.</p>
            </div>
        </div>
    );
}

export function NotFound() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex flex-col gap-2">
                <h1 className="text-lg font-semibold">Страница не найдена</h1>
                <Link to="/" className="text-sm underline">
                    На обзор
                </Link>
            </div>
        </div>
    );
}
