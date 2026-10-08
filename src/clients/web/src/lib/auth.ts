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
        // organization:* puts the user's Keycloak organizations in the token; the API admits a member of the
        // company whose address this is (docs/multitenancy.md).
        scope: "openid profile email organization:*",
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
