import { useState } from "react";
import { kcSanitize } from "keycloakify/lib/kcSanitize";
import type { PageProps } from "keycloakify/login/pages/PageProps";
import type { KcContext } from "../KcContext";
import type { I18n } from "../i18n";
import Template from "../Template";
import { ArrowLeftIcon } from "../icons";

/**
 * login-reset-password.ftl: the user names the account and Keycloak mails a one-time link to its address. The letter
 * goes through the realm's SMTP server (Mailpit locally) and is laid out by the email theme in src/email.
 */
export default function LoginResetPassword(props: PageProps<Extract<KcContext, { pageId: "login-reset-password.ftl" }>, I18n>) {
    const { kcContext, i18n, doUseDefaultCss, classes } = props;
    const { url, realm, auth, messagesPerField } = kcContext;
    const { msg } = i18n;

    const [isSubmitting, setIsSubmitting] = useState(false);

    const hasUsernameError = messagesPerField.existsError("username");

    return (
        <Template
            kcContext={kcContext}
            i18n={i18n}
            doUseDefaultCss={doUseDefaultCss}
            classes={classes}
            displayMessage={!hasUsernameError}
            headerNode={msg("leasecoreResetTitle")}
            subtitleNode={realm.duplicateEmailsAllowed ? msg("emailInstructionUsername") : msg("emailInstruction")}
        >
            <form
                id="kc-reset-password-form"
                className="lc-form"
                action={url.loginAction}
                method="post"
                onSubmit={() => {
                    setIsSubmitting(true);
                    return true;
                }}
            >
                <div className="lc-fields">
                    <div className="lc-field">
                        <label htmlFor="username" className="lc-label">
                            {!realm.loginWithEmailAllowed
                                ? msg("username")
                                : !realm.registrationEmailAsUsername
                                  ? msg("usernameOrEmail")
                                  : msg("email")}
                        </label>
                        <input
                            id="username"
                            name="username"
                            className="lc-input"
                            type="text"
                            defaultValue={auth.attemptedUsername ?? ""}
                            placeholder="i.petrova"
                            autoFocus
                            autoComplete="username"
                            aria-invalid={hasUsernameError}
                        />
                        {hasUsernameError && (
                            <span
                                id="input-error-username"
                                className="lc-field-error"
                                aria-live="polite"
                                dangerouslySetInnerHTML={{ __html: kcSanitize(messagesPerField.get("username")) }}
                            />
                        )}
                    </div>
                </div>
                <button id="kc-reset-password" type="submit" className="lc-button lc-button-primary" disabled={isSubmitting} aria-busy={isSubmitting}>
                    {isSubmitting ? msg("leasecoreSendingLink") : msg("leasecoreSendLink")}
                </button>
                <p className="lc-hint">{msg("leasecoreDomainResetHint")}</p>
                <a id="kc-back-to-login" className="lc-muted-link lc-back-link" href={url.loginUrl}>
                    <ArrowLeftIcon />
                    {msg("backToLogin")}
                </a>
            </form>
        </Template>
    );
}
