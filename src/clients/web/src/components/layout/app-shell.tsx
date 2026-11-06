import { HomePage } from "@/features/home/home-page";
import { Link, Navigate, Outlet, useRouterState } from "@tanstack/react-router";
import { ErrorBanner } from "@/components/common/error-banner";
import { useSession } from "@/lib/session";
import { QuotaBanner, QuotaExceededToast, ReadOnlyDialog, TenantBanner } from "@/features/tenant/tenant-banner";
import { OnboardingForm, usePendingOnboarding } from "@/features/tenant/onboarding";
import { Sidebar } from "./sidebar";
import { Topbar } from "./topbar";

/** Design I4: full-width editors open without the menu and the header; they carry their own bar with the way back. */
const fullWidth = [/^\/informing\/templates\/(new|\d+)$/];

export function AppShell() {
    const { isStaff, isPartner, isLoading, error } = useSession();
    const path = useRouterState({ select: (s) => s.location.pathname });
    if (fullWidth.some((p) => p.test(path)) && !error && !isLoading && (isStaff || isPartner)) {
        return (
            <div className="flex h-full flex-col">
                <main className="flex min-h-0 grow flex-col overflow-auto">
                    <Outlet />
                </main>
                <ReadOnlyDialog />
            </div>
        );
    }

    return (
        <div className="flex h-full">
            <Sidebar />
            <div className="flex min-w-0 grow flex-col">
                <Topbar />
                <TenantBanner />
                <QuotaBanner />
                {/* The page scrolls under the header, so sticky table heads and action bars keep working. */}
                <main className="flex min-h-0 grow flex-col overflow-auto">
                    {error ? (
                        <div className="p-6">
                            <ErrorBanner error={error} />
                        </div>
                    ) : isLoading ? null : isStaff || isPartner ? (
                        <Outlet />
                    ) : (
                        <NoRole />
                    )}
                </main>
            </div>
            <ReadOnlyDialog />
            <QuotaExceededToast />
        </div>
    );
}

/** Neither staff nor partner: the first administrator of a new company completes their card, anyone else has no access. */
function NoRole() {
    const pending = usePendingOnboarding(true);
    if (pending.isLoading) return null;
    return pending.data ? <OnboardingForm pending={pending.data} /> : <NoAccess />;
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


/** The start page: partners work with applications, staff start from their day (design H1). */
export function Home() {
    const { isPartner, isLoading } = useSession();
    if (isLoading) return null;
    return isPartner ? <Navigate to="/applications" replace /> : <HomePage />;
}
