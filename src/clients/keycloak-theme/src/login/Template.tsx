import { useEffect, type ReactNode } from "react";
import { kcSanitize } from "keycloakify/lib/kcSanitize";
import type { TemplateProps } from "keycloakify/login/TemplateProps";
import { getKcClsx } from "keycloakify/login/lib/kcClsx";
import { useSetClassName } from "keycloakify/tools/useSetClassName";
import { useInitialize } from "keycloakify/login/Template.useInitialize";
import type { I18n } from "./i18n";
import type { KcContext } from "./KcContext";
import { AlertCircleIcon, ClockIcon, InfoIcon, Logo, ScheduleChart } from "./icons";

/**
 * Split layout from the design: a dark brand panel on the left and a 380px form column on the right.
 * Every Keycloak page renders inside it, so first-login password change, errors and logout look the same.
 */
export default function Template(props: TemplateProps<KcContext, I18n> & { subtitleNode?: ReactNode }) {
    const {
        displayInfo = false,
        displayMessage = true,
        headerNode,
        subtitleNode,
        socialProvidersNode = null,
        infoNode = null,
        documentTitle,
        bodyClassName,
        kcContext,
        i18n,
        doUseDefaultCss,
        classes,
        children
    } = props;

    const { kcClsx } = getKcClsx({ doUseDefaultCss, classes });
    const { msg, msgStr } = i18n;
    const { realm, auth, url, message, isAppInitiatedAction } = kcContext;

    useEffect(() => {
        document.title = documentTitle ?? msgStr("loginTitle", realm.displayName || realm.name);
    }, []);

    useSetClassName({ qualifiedName: "html", className: kcClsx("kcHtmlClass") });
    useSetClassName({ qualifiedName: "body", className: bodyClassName ?? kcClsx("kcBodyClass") });

    const { isReadyToRender } = useInitialize({ kcContext, doUseDefaultCss });

    if (!isReadyToRender) {
        return null;
    }

    // App-initiated actions should not see warnings about the action they are completing.
    const showMessage = displayMessage && message !== undefined && (message.type !== "warning" || !isAppInitiatedAction);

    return (
        <div className="lc-page">
            <aside className="lc-brand">
                <div className="lc-brand-logo">
                    <Logo />
                    <span>{realm.displayName || "LeaseCore"}</span>
                </div>
                <div className="lc-brand-body">
                    <ScheduleChart />
                    <div className="lc-brand-tagline">
                        <p className="lc-brand-title">{msg("leasecoreTagline")}</p>
                        <p className="lc-brand-subtitle">{msg("leasecoreTaglineSub")}</p>
                    </div>
                </div>
                <div className="lc-brand-footer">© {realm.displayName || "LeaseCore"}</div>
            </aside>
            <main className="lc-main">
                <div className="lc-card">
                    <header className="lc-header">
                        <h1 id="kc-page-title">{headerNode}</h1>
                        {subtitleNode !== undefined && <p className="lc-subtitle">{subtitleNode}</p>}
                        {auth !== undefined && auth.showUsername && !auth.showResetCredentials && (
                            <div id="kc-username" className="lc-attempted-username">
                                <span id="kc-attempted-username">{auth.attemptedUsername}</span>
                                <a id="reset-login" href={url.loginRestartFlowUrl}>
                                    {msg("restartLoginTooltip")}
                                </a>
                            </div>
                        )}
                    </header>
                    {showMessage && <MessageAlert message={message} i18n={i18n} />}
                    {children}
                    {auth !== undefined && auth.showTryAnotherWayLink && (
                        <form id="kc-select-try-another-way-form" action={url.loginAction} method="post">
                            <input type="hidden" name="tryAnotherWay" value="on" />
                            <button type="submit" id="try-another-way" className="lc-link-button">
                                {msg("doTryAnotherWay")}
                            </button>
                        </form>
                    )}
                    {socialProvidersNode}
                    {displayInfo && (
                        <div id="kc-info" className="lc-info">
                            {infoNode}
                        </div>
                    )}
                </div>
            </main>
        </div>
    );
}

/** Keycloak's own texts for an expired login; the design shows them as a neutral notice, not an error. */
const timeoutMessageKeys = ["loginTimeout", "expiredCodeMessage", "expiredActionMessage"] as const;

const newPasswordMessageKeys = ["resetPasswordMessage", "updatePasswordMessage"] as const;

function MessageAlert(props: { message: NonNullable<KcContext["message"]>; i18n: I18n }) {
    const { message, i18n } = props;
    const { msg, msgStr } = i18n;

    if (timeoutMessageKeys.some(key => msgStr(key) === message.summary)) {
        return (
            <Alert variant="neutral" icon={<ClockIcon />} title={msg("leasecoreTimeoutTitle")} hint={msg("leasecoreTimeoutHint")} />
        );
    }

    const summary = <span dangerouslySetInnerHTML={{ __html: kcSanitize(message.summary) }} />;

    // Keycloak sends the prompt on the new-password page (after a reset link or a temporary password) as a warning;
    // it is an instruction, not a problem.
    if (newPasswordMessageKeys.some(key => msgStr(key) === message.summary)) {
        return <Alert variant="neutral" icon={<InfoIcon />} title={summary} />;
    }

    return message.type === "error" ? (
        <Alert variant="error" icon={<AlertCircleIcon />} title={summary} />
    ) : (
        <Alert variant={message.type === "warning" ? "warning" : "neutral"} icon={<InfoIcon />} title={summary} />
    );
}

export function Alert(props: { variant: "error" | "warning" | "neutral"; icon: ReactNode; title: ReactNode; hint?: ReactNode }) {
    const { variant, icon, title, hint } = props;

    return (
        <div className={`lc-alert lc-alert-${variant}`} role={variant === "error" ? "alert" : "status"}>
            {icon}
            <div className="lc-alert-text">
                <div className="lc-alert-title">{title}</div>
                {hint !== undefined && <div className="lc-alert-hint">{hint}</div>}
            </div>
        </div>
    );
}
