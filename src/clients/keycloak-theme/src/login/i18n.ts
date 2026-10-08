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
            leasecoreResetTitle: "Восстановление пароля",
            emailInstruction: "Укажите имя пользователя или рабочую почту: пришлём ссылку, по которой можно задать новый пароль.",
            emailInstructionUsername: "Укажите имя пользователя: пришлём на его почту ссылку, по которой можно задать новый пароль.",
            leasecoreSendLink: "Отправить ссылку",
            leasecoreSendingLink: "Отправляем…",
            backToLogin: "Вернуться ко входу",
            emailSentMessage: "Если такая учётная запись есть, на её почту ушло письмо со ссылкой.",
            emailSendErrorMessage: "Не удалось отправить письмо. Попробуйте ещё раз позже или обратитесь к администратору.",
            updatePasswordTitle: "Новый пароль",
            resetPasswordMessage: "Придумайте новый пароль для входа.",
            updatePasswordMessage: "Придумайте свой пароль для входа вместо временного.",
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
            leasecoreResetTitle: "Reset your password",
            emailInstruction: "Enter your username or work email and we will send you a link to set a new password.",
            emailInstructionUsername: "Enter your username and we will email you a link to set a new password.",
            leasecoreSendLink: "Send link",
            leasecoreSendingLink: "Sending…",
            backToLogin: "Back to sign in",
            emailSentMessage: "If the account exists, a letter with a link is on its way to its email.",
            emailSendErrorMessage: "The letter could not be sent. Try again later or contact your administrator.",
            updatePasswordTitle: "New password",
            resetPasswordMessage: "Choose a new password to sign in.",
            updatePasswordMessage: "Choose your own password instead of the temporary one.",
            leasecoreTagline: "Applications, contracts, payment schedules and allocation in one place.",
            leasecoreTaglineSub: "Leasing company back-office"
        }
    })
    .build();

type I18n = typeof ofTypeI18n;

export { useI18n, type I18n };
