import { StyleProvider } from "@ant-design/cssinjs";
import { StrictMode, useCallback, useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { AuthProvider, useAuth } from "react-oidc-context";
import type { UserManager } from "oidc-client-ts";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { RouterProvider } from "@tanstack/react-router";
import { App as AntApp, ConfigProvider } from "antd";
import { Button } from "@/components/ui/button";
import { ApiError } from "@/api/client";
import { createUserManager, securityPath, signIn } from "@/lib/auth";
import { loadConfig } from "@/lib/config";
import { createAppRouter } from "@/router";
import ruRU from "antd/locale/ru_RU";
import { aegisTheme } from "@/lib/aegis-theme";
import "./index.css";

// Old client versions left full registration forms on this browser profile.
try {
    for (let i = window.localStorage.length - 1; i >= 0; i--) {
        const key = window.localStorage.key(i);
        if (key === "leasecore:hire-draft" || key?.startsWith("leasecore:party-draft:")) window.localStorage.removeItem(key);
    }
} catch {
    // Browsers may disable persistent storage entirely.
}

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

    // The way to the login page starts with Keycloak's discovery document: when Keycloak does not answer (still starting,
    // another address, a CORS refusal), say so and try again instead of waiting on the splash for good.
    const [redirectError, setRedirectError] = useState<string | null>(null);
    const startSignIn = useCallback(() => {
        setRedirectError(null);
        signIn().catch((error: unknown) => setRedirectError(error instanceof Error ? error.message : String(error)));
    }, []);

    useEffect(() => {
        if (!auth.isLoading && !auth.isAuthenticated && !auth.error && !auth.activeNavigator && !redirectError) {
            startSignIn();
        }
    }, [auth.isLoading, auth.isAuthenticated, auth.error, auth.activeNavigator, redirectError, startSignIn]);

    useEffect(() => {
        if (!redirectError) return;
        const retry = window.setTimeout(startSignIn, 5_000);
        return () => window.clearTimeout(retry);
    }, [redirectError, startSignIn]);

    if (redirectError) {
        return (
            <Splash
                text={`Страница входа не открывается: ${auth.settings.authority} не отвечает (${redirectError}). Повторим через несколько секунд.`}
                action={<Button onClick={startSignIn}>Повторить сейчас</Button>}
            />
        );
    }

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
                const target = typeof user?.state === "string" && user.state.startsWith("/") && !/^[/\\]{2}/.test(user.state) ? user.state : "/";
                const status = new URLSearchParams(window.location.search).get("kc_action_status");
                const result = target === securityPath && (status === "success" || status === "cancelled" || status === "error") ? `?result=${status}` : "";
                window.history.replaceState(null, "", target + result);
            }}
        >
            <QueryClientProvider client={queryClient}>
                <AuthGate />
            </QueryClientProvider>
        </AuthProvider>
    );
}

const root = createRoot(document.getElementById("root")!);
loadConfig()
    .then((config) =>
        root.render(
            <StrictMode>
                <StyleProvider layer>
                <ConfigProvider theme={aegisTheme} locale={ruRU} wave={{ disabled: true }}>
                    <AntApp className="h-full" notification={{ placement: "bottomRight", bottom: 76 }}>
                        <App userManager={createUserManager(config)} />
                    </AntApp>
                </ConfigProvider>
                </StyleProvider>
            </StrictMode>,
        ),
    )
    .catch((error: unknown) => root.render(<Splash text={`Приложение не настроено: ${String(error)}`} />));
