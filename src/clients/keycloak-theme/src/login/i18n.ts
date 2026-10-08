import { i18nBuilder } from "keycloakify/login";
import type { ThemeName } from "../kc.gen";

/** The realm is Russian only (deploy/keycloak/leasecore-realm.json), so only `ru` gets custom texts. */
const { useI18n, ofTypeI18n } = i18nBuilder
    .withThemeName<ThemeName>()
    .withCustomTranslations({
        ru: {
            loginTitle: "Вход в {0}",
            loginAccountTitle: "Вход в систему",
            leasecoreLoginSubtitle: "Используйте рабочую учётную запись",
            usernameOrEmail: "Имя пользователя или e-mail",
            doLogIn: "Войти",
            leasecoreLoggingIn: "Входим…",
            leasecoreInvalidCredentialsTitle: "Неверное имя пользователя или пароль",
            leasecoreInvalidCredentialsHint: "Проверьте раскладку клавиатуры и Caps Lock.",
            leasecoreTimeoutTitle: "Время ожидания входа истекло",
            leasecoreTimeoutHint: "Страница была открыта слишком долго. Введите данные ещё раз.",
            leasecoreNoAccessHint: "Забыли пароль или нет доступа? Обратитесь к администратору системы.",
            leasecoreTagline: "Заявки, договоры, графики платежей и разнесение в одном окне.",
            leasecoreTaglineSub: "Back-office лизинговой компании"
        },
        en: {
            loginTitle: "Sign in to {0}",
            loginAccountTitle: "Sign in",
            usernameOrEmail: "Username or email",
            doLogIn: "Sign in",
            leasecoreLoginSubtitle: "Use your work account",
            leasecoreLoggingIn: "Signing in…",
            leasecoreInvalidCredentialsTitle: "Invalid username or password",
            leasecoreInvalidCredentialsHint: "Check the keyboard layout and Caps Lock.",
            leasecoreTimeoutTitle: "The sign-in page has expired",
            leasecoreTimeoutHint: "The page was open for too long. Enter your credentials again.",
            leasecoreNoAccessHint: "Forgot your password or have no access? Contact your system administrator.",
            leasecoreTagline: "Applications, contracts, payment schedules and allocation in one place.",
            leasecoreTaglineSub: "Leasing company back-office"
        }
    })
    .build();

type I18n = typeof ofTypeI18n;

export { useI18n, type I18n };
