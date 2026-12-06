import { Suspense, lazy, useMemo } from "react";
import type { ClassKey } from "keycloakify/login";
import DefaultPage from "keycloakify/login/DefaultPage";
import type { KcContext } from "./KcContext";
import { useI18n } from "./i18n";
import Template from "./Template";
import "./main.css";

const UserProfileFormFields = lazy(() => import("keycloakify/login/UserProfileFormFields"));
const Login = lazy(() => import("./pages/Login"));
const LoginResetPassword = lazy(() => import("./pages/LoginResetPassword"));
const LoginOtp = lazy(() => import("./pages/Credentials").then(module => ({ default: module.LoginOtp })));
const LoginConfigTotp = lazy(() => import("./pages/Credentials").then(module => ({ default: module.LoginConfigTotp })));
const LoginUpdatePassword = lazy(() => import("./pages/Credentials").then(module => ({ default: module.LoginUpdatePassword })));

export default function KcPage(props: { kcContext: KcContext }) {
    const { kcContext } = props;
    // Older server bundles can supply English strings for these keys even when the realm uses Russian.
    const translatedContext = useMemo(() => {
        const keycloakify = kcContext["x-keycloakify"];
        const messages = Object.fromEntries(Object.entries(keycloakify.messages).filter(([key]) => !/^(auth-recovery-|recovery-)/.test(key)));
        return { ...kcContext, "x-keycloakify": { ...keycloakify, messages } };
    }, [kcContext]);
    const { i18n } = useI18n({ kcContext: translatedContext });

    return (
        <Suspense>
            {(() => {
                switch (kcContext.pageId) {
                    case "login.ftl":
                        return <Login kcContext={kcContext} i18n={i18n} classes={classes} Template={Template} doUseDefaultCss={false} />;
                    case "login-reset-password.ftl":
                        return (
                            <LoginResetPassword kcContext={kcContext} i18n={i18n} classes={classes} Template={Template} doUseDefaultCss={false} />
                        );
                    case "login-otp.ftl":
                        return <LoginOtp kcContext={kcContext} i18n={i18n} classes={classes} Template={Template} doUseDefaultCss={false} />;
                    case "login-config-totp.ftl":
                        return <LoginConfigTotp kcContext={kcContext} i18n={i18n} classes={classes} Template={Template} doUseDefaultCss={false} />;
                    case "login-update-password.ftl":
                        return <LoginUpdatePassword kcContext={kcContext} i18n={i18n} classes={classes} Template={Template} doUseDefaultCss={false} />;
                    default:
                        // The remaining Keycloak pages keep their forms and use the LeaseCore classes instead of PatternFly.
                        return (
                            <DefaultPage
                                kcContext={kcContext}
                                i18n={i18n}
                                classes={classes}
                                Template={Template}
                                doUseDefaultCss={false}
                                UserProfileFormFields={UserProfileFormFields}
                                doMakeUserConfirmPassword={true}
                            />
                        );
                }
            })()}
        </Suspense>
    );
}

const classes = {
    kcHtmlClass: "lc-html",
    kcBodyClass: "lc-body",
    kcFormClass: "lc-form",
    kcFormGroupClass: "lc-field",
    kcFormGroupErrorClass: "lc-field-invalid",
    kcLabelClass: "lc-label",
    kcInputClass: "lc-input",
    kcTextareaClass: "lc-input lc-textarea",
    kcInputErrorMessageClass: "lc-field-error",
    kcInputHelperTextBeforeClass: "lc-hint",
    kcInputHelperTextAfterClass: "lc-hint",
    kcInputGroup: "lc-input-group",
    kcFormPasswordVisibilityButtonClass: "lc-password-toggle",
    kcFormPasswordVisibilityIconShow: "lc-icon lc-icon-eye",
    kcFormPasswordVisibilityIconHide: "lc-icon lc-icon-eye-off",
    kcCheckboxInputClass: "lc-checkbox-input",
    kcCheckLabelClass: "lc-checkbox",
    kcFormSettingClass: "lc-form-options",
    kcFormOptionsClass: "lc-form-options",
    kcFormOptionsWrapperClass: "lc-form-options",
    kcFormButtonsClass: "lc-form-buttons",
    kcRecoveryCodesList: "lc-recovery-codes",
    kcRecoveryCodesActions: "lc-recovery-actions",
    kcRecoveryCodesWarning: "lc-recovery-warning",
    kcSelectAuthListClass: "lc-auth-options",
    kcSelectAuthListItemClass: "lc-auth-option",
    kcSelectAuthListItemHeadingClass: "lc-label",
    kcSelectAuthListItemDescriptionClass: "lc-hint",
    kcButtonClass: "lc-button",
    kcButtonPrimaryClass: "lc-button-primary",
    kcButtonDefaultClass: "lc-button-secondary",
    kcButtonSecondaryClass: "lc-button-secondary",
    kcButtonBlockClass: "lc-button-block",
    kcSrOnlyClass: "lc-sr-only"
} satisfies { [key in ClassKey]?: string };
