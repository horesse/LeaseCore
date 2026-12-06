import { useEffect, type ReactNode } from "react";
import { kcSanitize } from "keycloakify/lib/kcSanitize";
import type { TemplateProps } from "keycloakify/login/TemplateProps";
import { getKcClsx } from "keycloakify/login/lib/kcClsx";
import { useSetClassName } from "keycloakify/tools/useSetClassName";
import { useInitialize } from "keycloakify/login/Template.useInitialize";
import type { I18n } from "./i18n";
import type { KcContext } from "./KcContext";
import { AlertCircleIcon, ClockIcon, InfoIcon, Logo } from "./icons";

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
            <header className="lc-brand">
                <div className="lc-brand-logo">
                    <Logo />
                    <span>{realm.displayName || "LeaseCore"}</span>
                </div>
            </header>
            <div className="lc-main">
                <main className="lc-card">
                    <header className="lc-header">
                        <h1 id="kc-page-title">{kcContext.pageId === "select-authenticator.ftl" ? msg("leasecoreChooseAuthenticator") : headerNode}</h1>
                        {subtitleNode !== undefined && <p className="lc-subtitle">{subtitleNode}</p>}
                        {auth !== undefined && auth.showUsername && !auth.showResetCredentials && (
                            <div id="kc-username" className="lc-attempted-username">
                                <span id="kc-attempted-username">{auth.attemptedUsername}</span>
                                <a id="reset-login" href={url.loginRestartFlowUrl}>
                                    {msg("leasecoreRestartLogin")}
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
                                {msg("leasecoreTryAnotherWay")}
                            </button>
                        </form>
                    )}
                    {socialProvidersNode}
                    {displayInfo && (
                        <div id="kc-info" className="lc-info">
                            {infoNode}
                        </div>
                    )}
                </main>
                <LoginFooter kcContext={kcContext} i18n={i18n} />
            </div>
        </div>
    );
}

function LoginFooter({ kcContext, i18n }: { kcContext: KcContext; i18n: I18n }) {
    const { properties, url } = kcContext;
    const privacy = `${url.resourcesPath}/dist/privacy.html`;
    const supportEmail = properties.LEASECORE_SUPPORT_EMAIL?.trim();
    const [version, build] = (properties.LEASECORE_APP_VERSION ?? "").split("+", 2);

    return (
        <footer className="lc-footer" aria-label={i18n.msgStr("leasecoreFooterLabel")}>
            <div className="lc-footer-links">
                <a href={privacy} target="_blank" rel="noopener noreferrer">{i18n.msg("leasecorePrivacy")}</a>
                <a href={`${privacy}#operator`} target="_blank" rel="noopener noreferrer">{i18n.msg("leasecoreOperator")}</a>
                {supportEmail ? <a href={`mailto:${supportEmail}`}>{i18n.msg("leasecoreSupport")}</a> : (
                    <details className="lc-footer-support">
                        <summary>{i18n.msg("leasecoreSupport")}</summary>
                        <p>{i18n.msg("leasecoreSupportHint")}</p>
                    </details>
                )}
            </div>
            {version && (
                <div className="lc-footer-version">
                    <span>{i18n.msg("leasecoreVersion", version)}</span>
                    {build && <span title={build}>{i18n.msg("leasecoreBuild", build.slice(0, 7))}</span>}
                </div>
            )}
        </footer>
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
