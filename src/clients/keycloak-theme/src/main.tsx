import { createRoot } from "react-dom/client";
import { StrictMode } from "react";
import { KcPage } from "./kc.gen";

function render() {
    createRoot(document.getElementById("root")!).render(
        <StrictMode>{!window.kcContext ? <h1>No Keycloak Context</h1> : <KcPage kcContext={window.kcContext} />}</StrictMode>
    );
}

if (import.meta.env.DEV && !window.kcContext) {
    // `pnpm dev` renders a mock: /?page=login.ftl&state=error|timeout|sent, /?page=login-reset-password.ftl. Tree-shaken out of the Keycloak bundle.
    import("./login/KcPageStory").then(({ getKcContextMock }) => {
        const params = new URLSearchParams(location.search);
        const state = params.get("state");
        window.kcContext = getKcContextMock({
            pageId: (params.get("page") ?? "login.ftl") as "login.ftl" | "login-reset-password.ftl",
            overrides: {
                locale: { currentLanguageTag: "ru" },
                realm: { displayName: "LeaseCore", resetPasswordAllowed: true, rememberMe: false, registrationAllowed: false },
                ...(state === "error" && { login: { username: "i.petrova" } }),
                ...(state === "sent" && { message: { type: "success", summary: "Если такая учётная запись есть, на её почту ушло письмо со ссылкой." } }),
                ...(state === "timeout" && {
                    message: { type: "error", summary: "Вы слишком долго бездействовали. Процесс аутентификации начнется с начала." }
                })
            }
        });
        if (state === "error") {
            window.kcContext.messagesPerField.existsError = () => true;
        }
        render();
    });
} else {
    render();
}
