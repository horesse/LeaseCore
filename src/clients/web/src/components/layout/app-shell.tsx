import { Link, Navigate, Outlet } from "@tanstack/react-router";
import { ErrorBanner } from "@/components/common/error-banner";
import { useSession } from "@/lib/session";
import { ReadOnlyDialog, TenantBanner } from "@/features/tenant/tenant-banner";
import { Sidebar } from "./sidebar";
import { Topbar } from "./topbar";

export function AppShell() {
    const { isStaff, isPartner, isLoading, error } = useSession();

    return (
        <div className="flex h-full">
            <Sidebar />
            <div className="flex min-w-0 grow flex-col">
                <Topbar />
                <TenantBanner />
                {/* The page scrolls under the header, so sticky table heads and action bars keep working. */}
                <main className="flex min-h-0 grow flex-col overflow-auto">
                    {error ? (
                        <div className="p-6">
                            <ErrorBanner error={error} />
                        </div>
                    ) : isLoading ? null : isStaff || isPartner ? (
                        <Outlet />
                    ) : (
                        <NoAccess />
                    )}
                </main>
            </div>
            <ReadOnlyDialog />
        </div>
    );
}

function NoAccess() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex max-w-md flex-col gap-2">
                <h1 className="text-lg font-semibold">Нет доступа к разделам LeaseCore</h1>
                <p className="text-sm text-muted-foreground">У вашей учётной записи нет роли сотрудника или партнёра. Если вам нужен доступ, обратитесь к администратору.</p>
            </div>
        </div>
    );
}

export function NotFound() {
    return (
        <div className="flex grow items-center justify-center p-6 text-center">
            <div className="flex flex-col gap-2">
                <h1 className="text-lg font-semibold">Страница не найдена</h1>
                <p className="text-sm text-muted-foreground">Её нет или она вам недоступна.</p>
                <Link to="/" className="text-sm underline">
                    На главную
                </Link>
            </div>
        </div>
    );
}


/** The start page: partners work with applications, staff start from the catalog. */
export function Home() {
    const { isPartner, isLoading } = useSession();
    if (isLoading) return null;
    return <Navigate to={isPartner ? "/applications" : "/catalog/asset-types"} replace />;
}
