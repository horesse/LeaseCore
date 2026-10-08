import { StrictMode, useEffect, useRef } from "react";
import { createRoot } from "react-dom/client";
import { AuthProvider, useAuth } from "react-oidc-context";
import type { UserManager } from "oidc-client-ts";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { Toaster } from "@/components/ui/sonner";
import { Button } from "@/components/ui/button";
import { ApiError } from "@/api/client";
import { createUserManager, signIn } from "@/lib/auth";
import { loadConfig } from "@/lib/config";
import { createAppRouter } from "@/router";
import { TenantGate } from "@/features/tenant/tenant-gate";
import "./index.css";

const queryClient = new QueryClient({
    defaultOptions: {
        queries: {
            staleTime: 30_000,
            refetchOnWindowFocus: false,
            retry: (count, error) => !(error instanceof ApiError && error.status < 500) && count < 2,
        },
    },
});

function Splash({ text, action }: { text: string; action?: React.ReactNode }) {
    return (
        <div className="flex h-full flex-col items-center justify-center gap-3 text-sm text-muted-foreground">
            <p>{text}</p>
            {action}
        </div>
    );
}

/** The whole app needs a signed-in user: without one it goes straight to the Keycloak login page. */
function AuthGate() {
    const auth = useAuth();
    // Created once the user is known, so the router reads the address restored after the login page.
    const router = useRef<ReturnType<typeof createAppRouter> | null>(null);

    useEffect(() => {
        if (!auth.isLoading && !auth.isAuthenticated && !auth.error && !auth.activeNavigator) {
            void signIn();
        }
    }, [auth.isLoading, auth.isAuthenticated, auth.error, auth.activeNavigator]);

    if (auth.error) {
        return <Splash text={`Не удалось войти: ${auth.error.message}`} action={<Button onClick={() => void signIn()}>Войти снова</Button>} />;
    }

    if (!auth.isAuthenticated) {
        return <Splash text="Переход на страницу входа…" />;
    }

    router.current ??= createAppRouter();
    return <RouterProvider router={router.current} />;
}

function App({ userManager }: { userManager: UserManager }) {
    return (
        <AuthProvider
            userManager={userManager}
            onSigninCallback={(user) => {
                // Back to where the user was before the login page, without ?code=… in the address.
                const target = typeof user?.state === "string" && user.state.startsWith("/") ? user.state : "/";
                window.history.replaceState(null, "", target);
            }}
        >
            <QueryClientProvider client={queryClient}>
                {/* The company of the address first: a closed or unknown one has no login page to go to. */}
                <TenantGate>
                    <AuthGate />
                </TenantGate>
                <Toaster />
            </QueryClientProvider>
        </AuthProvider>
    );
}

const root = createRoot(document.getElementById("root")!);
loadConfig()
    .then((config) =>
        root.render(
            <StrictMode>
                <App userManager={createUserManager(config)} />
            </StrictMode>,
        ),
    )
    .catch((error: unknown) => root.render(<Splash text={`Приложение не настроено: ${String(error)}`} />));
