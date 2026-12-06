import { useState } from "react";
import { kcSanitize } from "keycloakify/lib/kcSanitize";
import type { PageProps } from "keycloakify/login/pages/PageProps";
import type { KcContext } from "../KcContext";
import type { I18n } from "../i18n";
import Template from "../Template";

type Props<Page extends KcContext["pageId"]> = PageProps<Extract<KcContext, { pageId: Page }>, I18n>;

export function LoginOtp(props: Props<"login-otp.ftl">) {
    const { kcContext, i18n } = props;
    const { otpLogin, messagesPerField, url } = kcContext;
    const { msg } = i18n;
    const invalid = messagesPerField.existsError("totp");
    return (
        <Template {...props} headerNode={msg("leasecoreOtpTitle")} subtitleNode={msg("leasecoreOtpHint")} displayMessage={!invalid}>
            <form id="kc-otp-login-form" action={url.loginAction} method="post" className="lc-form">
                {otpLogin.userOtpCredentials.length > 1 && (
                    <fieldset className="lc-authenticator-list">
                        <legend>{msg("loginTotpDeviceName")}</legend>
                        {otpLogin.userOtpCredentials.map(device => (
                            <label className="lc-checkbox" key={device.id}>
                                <input name="selectedCredentialId" type="radio" value={device.id} defaultChecked={device.id === otpLogin.selectedCredentialId} />
                                {device.userLabel}
                            </label>
                        ))}
                    </fieldset>
                )}
                <CodeField id="otp" invalid={invalid} error={messagesPerField.get("totp")} label={msg("loginOtpOneTime")} />
                <button id="kc-login" className="lc-button lc-button-primary" type="submit">{msg("doLogIn")}</button>
            </form>
        </Template>
    );
}

export function LoginConfigTotp(props: Props<"login-config-totp.ftl">) {
    const { kcContext, i18n } = props;
    const { totp, mode, url, messagesPerField, isAppInitiatedAction } = kcContext;
    const { msg, advancedMsg } = i18n;
    const manual = mode === "manual";
    const codeError = messagesPerField.existsError("totp");
    const labelError = messagesPerField.existsError("userLabel");

    return (
        <Template {...props} headerNode={msg("leasecoreTotpTitle")} subtitleNode={msg("leasecoreTotpHint")} displayMessage={!codeError && !labelError}>
            <div className="lc-totp-guide">
                {manual ? (
                    <div className="lc-field">
                        <span className="lc-label">{msg("leasecoreTotpManualKey")}</span>
                        <code id="kc-totp-secret-key" className="lc-secret">{totp.totpSecretEncoded}</code>
                        <p className="lc-hint">
                            {msg(`loginTotp.${totp.policy.type}`)} · {totp.policy.getAlgorithmKey()} · {msg("loginTotpDigits")} {totp.policy.digits}
                            {totp.policy.type === "totp" ? <> · {msg("loginTotpInterval")} {totp.policy.period}</> : <> · {msg("loginTotpCounter")} {totp.policy.initialCounter}</>}
                        </p>
                        <a id="mode-barcode" href={totp.qrUrl}>{msg("loginTotpScanBarcode")}</a>
                    </div>
                ) : (
                    <>
                        <img id="kc-totp-secret-qr-code" src={`data:image/png;base64,${totp.totpSecretQrCode}`} width={140} height={140} alt={i18n.msgStr("leasecoreTotpQr")} />
                        <div className="lc-field">
                            <p className="lc-hint">{msg("loginTotpStep2")}</p>
                            <ul>{totp.supportedApplications.map(app => <li key={app}>{advancedMsg(app)}</li>)}</ul>
                            <a id="mode-manual" href={totp.manualUrl}>{msg("loginTotpUnableToScan")}</a>
                        </div>
                    </>
                )}
            </div>
            <form id="kc-totp-settings-form" action={url.loginAction} method="post" className="lc-form">
                <input type="hidden" name="totpSecret" value={totp.totpSecret} />
                {mode && <input type="hidden" name="mode" value={mode} />}
                <CodeField id="totp" invalid={codeError} error={messagesPerField.get("totp")} label={msg("authenticatorCode")} digits={totp.policy.digits} />
                <div className="lc-field">
                    <label className="lc-label" htmlFor="userLabel">{msg("loginTotpDeviceName")}</label>
                    <input className="lc-input" id="userLabel" name="userLabel" autoComplete="off" required={totp.otpCredentials.length > 0}
                        aria-invalid={labelError} aria-describedby={labelError ? "userLabel-error" : undefined} />
                    {labelError && <FieldError id="userLabel" value={messagesPerField.get("userLabel")} />}
                </div>
                <CredentialActions i18n={i18n} cancel={isAppInitiatedAction} />
            </form>
        </Template>
    );
}

export function LoginUpdatePassword(props: Props<"login-update-password.ftl">) {
    const { kcContext, i18n } = props;
    const { url, messagesPerField, isAppInitiatedAction } = kcContext;
    const { msg } = i18n;
    const passwordError = messagesPerField.existsError("password");
    const confirmationError = messagesPerField.existsError("password-confirm");
    return (
        <Template {...props} displayMessage={!passwordError && !confirmationError} headerNode={msg("updatePasswordTitle")}>
            <form id="kc-passwd-update-form" action={url.loginAction} method="post" className="lc-form">
                <PasswordField id="password-new" label={msg("passwordNew")} invalid={passwordError} error={messagesPerField.get("password")} i18n={i18n} autoFocus />
                <PasswordField id="password-confirm" label={msg("passwordConfirm")} invalid={confirmationError} error={messagesPerField.get("password-confirm")} i18n={i18n} />
                <label className="lc-checkbox" htmlFor="logout-sessions">
                    <input type="checkbox" id="logout-sessions" name="logout-sessions" value="on" defaultChecked />
                    {msg("logoutOtherSessions")}
                </label>
                <CredentialActions i18n={i18n} cancel={isAppInitiatedAction} />
            </form>
        </Template>
    );
}

function FieldError({ id, value }: { id: string; value: string }) {
    return <span id={`${id}-error`} className="lc-field-error" role="alert" dangerouslySetInnerHTML={{ __html: kcSanitize(value) }} />;
}

type CredentialField = { id: string; invalid: boolean; error: string; label: React.ReactNode };

function CodeField({ id, invalid, error, label, digits }: CredentialField & { digits?: number }) {
    return (
        <div className="lc-field">
            <label htmlFor={id} className="lc-label">{label}</label>
            <input id={id} name={id} className="lc-input lc-code" type="text" inputMode="numeric" autoComplete="one-time-code" autoFocus required
                pattern={digits === undefined ? "[0-9]+" : `[0-9]{${digits}}`} maxLength={digits} aria-invalid={invalid} aria-describedby={invalid ? `${id}-error` : undefined} />
            {invalid && <FieldError id={id} value={error} />}
        </div>
    );
}

function PasswordField({ id, invalid, error, label, i18n, autoFocus }: CredentialField & { i18n: I18n; autoFocus?: boolean }) {
    const [revealed, setRevealed] = useState(false);
    return (
        <div className="lc-field">
            <label htmlFor={id} className="lc-label">{label}</label>
            <div className="lc-input-group">
                <input id={id} name={id} className="lc-input" type={revealed ? "text" : "password"} autoComplete="new-password" required autoFocus={autoFocus}
                    aria-invalid={invalid} aria-describedby={invalid ? `${id}-error` : undefined} />
                <button type="button" className="lc-password-toggle" aria-label={i18n.msgStr(revealed ? "hidePassword" : "showPassword")}
                    aria-controls={id} onClick={() => setRevealed(!revealed)}>
                    <span className={`lc-icon ${revealed ? "lc-icon-eye-off" : "lc-icon-eye"}`} aria-hidden />
                </button>
            </div>
            {invalid && <FieldError id={id} value={error} />}
        </div>
    );
}

function CredentialActions({ i18n, cancel }: { i18n: I18n; cancel?: boolean }) {
    return (
        <div className="lc-form-buttons">
            <button type="submit" className="lc-button lc-button-primary">{i18n.msg("doSubmit")}</button>
            {cancel && <button type="submit" name="cancel-aia" value="true" formNoValidate className="lc-button lc-button-secondary">{i18n.msg("doCancel")}</button>}
        </div>
    );
}
