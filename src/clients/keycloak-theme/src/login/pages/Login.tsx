import { useState } from "react";
import { useIsPasswordRevealed } from "keycloakify/tools/useIsPasswordRevealed";
import type { PageProps } from "keycloakify/login/pages/PageProps";
import type { KcContext } from "../KcContext";
import type { I18n } from "../i18n";
import Template, { Alert } from "../Template";
import { AlertCircleIcon, EyeIcon, EyeOffIcon, SpinnerIcon } from "../icons";

/**
 * login.ftl as drawn in the design. The realm has no registration or "remember me"; «Забыли пароль?» leads to
 * login-reset-password.ftl (a link by email), and a realm without password reset shows a hint to contact the administrator.
 */
export default function Login(props: PageProps<Extract<KcContext, { pageId: "login.ftl" }>, I18n>) {
    const { kcContext, i18n, doUseDefaultCss, classes } = props;
    const { realm, url, usernameHidden, login, auth, registrationDisabled, messagesPerField } = kcContext;
    const { msg } = i18n;

    const [isSubmitting, setIsSubmitting] = useState(false);

    const hasCredentialsError = messagesPerField.existsError("username", "password");

    return (
        <Template
            kcContext={kcContext}
            i18n={i18n}
            doUseDefaultCss={doUseDefaultCss}
            classes={classes}
            displayMessage={!hasCredentialsError}
            headerNode={msg("loginAccountTitle")}
            subtitleNode={msg("leasecoreLoginSubtitle")}
            displayInfo={realm.password && realm.registrationAllowed && !registrationDisabled}
            infoNode={
                <span>
                    {msg("noAccount")} <a href={url.registrationUrl}>{msg("doRegister")}</a>
                </span>
            }
        >
            {hasCredentialsError && (
                <Alert
                    variant="error"
                    icon={<AlertCircleIcon />}
                    title={msg("leasecoreInvalidCredentialsTitle")}
                    hint={msg("leasecoreInvalidCredentialsHint")}
                />
            )}
            {realm.password && (
                <form
                    id="kc-form-login"
                    className="lc-form"
                    action={url.loginAction}
                    method="post"
                    onSubmit={() => {
                        setIsSubmitting(true);
                        return true;
                    }}
                >
                    <div className="lc-fields">
                        {!usernameHidden && (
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
                                    defaultValue={login.username ?? ""}
                                    placeholder="i.petrova"
                                    autoFocus
                                    autoComplete="username"
                                />
                            </div>
                        )}
                        <div className="lc-field">
                            <label htmlFor="password" className="lc-label">
                                {msg("password")}
                            </label>
                            <PasswordInput i18n={i18n} autoFocus={!!usernameHidden} invalid={hasCredentialsError} />
                        </div>
                        {realm.rememberMe && !usernameHidden && (
                            <label className="lc-checkbox">
                                <input id="rememberMe" name="rememberMe" type="checkbox" defaultChecked={!!login.rememberMe} />
                                {msg("rememberMe")}
                            </label>
                        )}
                    </div>
                    <input type="hidden" id="id-hidden-input" name="credentialId" value={auth.selectedCredential} />
                    <button id="kc-login" name="login" type="submit" className="lc-button lc-button-primary" disabled={isSubmitting}>
                        {isSubmitting && <SpinnerIcon />}
                        {isSubmitting ? msg("leasecoreLoggingIn") : msg("doLogIn")}
                    </button>
                    {realm.resetPasswordAllowed ? (
                        <a className="lc-muted-link" href={url.loginResetCredentialsUrl}>
                            {msg("doForgotPassword")}
                        </a>
                    ) : (
                        <p className="lc-hint">{msg("leasecoreNoAccessHint")}</p>
                    )}
                </form>
            )}
        </Template>
    );
}

/** A child component because the reveal hook looks the input up by id, and Template renders children only once ready. */
function PasswordInput(props: { i18n: I18n; autoFocus: boolean; invalid: boolean }) {
    const { i18n, autoFocus, invalid } = props;
    const { isPasswordRevealed, toggleIsPasswordRevealed } = useIsPasswordRevealed({ passwordInputId: "password" });

    return (
        <div className="lc-input-group">
            <input
                id="password"
                name="password"
                className="lc-input"
                type="password"
                autoFocus={autoFocus}
                autoComplete="current-password"
                aria-invalid={invalid}
            />
            <button
                type="button"
                className="lc-password-toggle"
                aria-label={i18n.msgStr(isPasswordRevealed ? "hidePassword" : "showPassword")}
                aria-controls="password"
                onClick={toggleIsPasswordRevealed}
            >
                {isPasswordRevealed ? <EyeOffIcon /> : <EyeIcon />}
            </button>
        </div>
    );
}
