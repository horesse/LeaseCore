import { UserManager, WebStorageStateStore } from "oidc-client-ts";
import type { AppConfig } from "./config";

let manager: UserManager | null = null;

/** OIDC authorization code + PKCE against Keycloak; the login page is the Keycloakify theme. */
export function createUserManager(config: AppConfig): UserManager {
    manager = new UserManager({
        authority: config.authority,
        client_id: config.clientId,
        redirect_uri: `${window.location.origin}/`,
        post_logout_redirect_uri: `${window.location.origin}/`,
        response_type: "code",
        scope: "openid profile email",
        automaticSilentRenew: true,
        userStore: new WebStorageStateStore({ store: window.sessionStorage }),
    });
    return manager;
}

export async function accessToken(): Promise<string | null> {
    const user = await manager?.getUser();
    return user && !user.expired ? user.access_token : null;
}

export function signIn(): Promise<void> {
    return manager?.signinRedirect({ state: window.location.pathname + window.location.search }) ?? Promise.resolve();
}

export const securityPath = "/account/security";

export function manageCredential(action: "UPDATE_PASSWORD" | "CONFIGURE_TOTP" | "CONFIGURE_RECOVERY_AUTHN_CODES", login?: string): Promise<void> {
    if (!manager) return Promise.reject(new Error("Вход не настроен."));
    return manager.signinRedirect({
        state: securityPath,
        prompt: "login",
        max_age: 0,
        login_hint: login,
        extraQueryParams: { kc_action: action },
    });
}
