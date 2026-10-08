import { Suspense, lazy } from "react";
import type { ClassKey } from "keycloakify/login";
import DefaultPage from "keycloakify/login/DefaultPage";
import type { KcContext } from "./KcContext";
import { useI18n } from "./i18n";
import Template from "./Template";
import "@fontsource-variable/geist";
import "./main.css";

const UserProfileFormFields = lazy(() => import("keycloakify/login/UserProfileFormFields"));
const Login = lazy(() => import("./pages/Login"));
const LoginResetPassword = lazy(() => import("./pages/LoginResetPassword"));

export default function KcPage(props: { kcContext: KcContext }) {
    const { kcContext } = props;
    const { i18n } = useI18n({ kcContext });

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
                    default:
                        // Keycloak's other pages (the new password after a reset link, errors, logout) keep their markup
                        // and pick up the design through the class names below instead of PatternFly.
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
    kcFormOptionsWrapperClass: "lc-form-options",
    kcFormButtonsClass: "lc-form-buttons",
    kcButtonClass: "lc-button",
    kcButtonPrimaryClass: "lc-button-primary",
    kcButtonDefaultClass: "lc-button-secondary",
    kcButtonSecondaryClass: "lc-button-secondary",
    kcButtonBlockClass: "lc-button-block",
    kcSrOnlyClass: "lc-sr-only"
} satisfies { [key in ClassKey]?: string };
