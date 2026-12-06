# Тема страницы входа Keycloak

`leasecore-keycloak-theme.jar` — собранная тема `leasecore` (Keycloakify, React) из [`src/clients/keycloak-theme`](../../../src/clients/keycloak-theme). Jar лежит в git, поэтому AppHost, интеграционные тесты и CI его не собирают: AppHost копирует файл в `/opt/keycloak/providers` при создании контейнера (`WithContainerFiles`, без bind mount; новый jar пересоздаёт контейнер при следующем запуске), тесты берут его отсюда же, а realm (`../leasecore-realm.json`) выбирает тему через `"loginTheme": "leasecore"` и `"emailTheme": "leasecore"`.

## Что в теме

- Страницы входа (`src/login`): своя разметка у входа, восстановления и смены пароля, настройки и ввода TOTP. Резервные коды и служебные страницы используют формы Keycloak и стили темы. Ссылка на опубликованную редакцию политики берётся из `LEASECORE_PRIVACY_URL`. Без этой переменной ссылка открывает базовый проект политики, включённый в JAR при сборке.
- Переключатель RU/EN использует языки, разрешённые в настройках интернационализации realm. AppHost включает метку «Тест» для демонстрационного стенда через `LEASECORE_TEST_ENVIRONMENT=true`.
- Под формой входа показаны версия, ревизия сборки, политика, сведения об операторе и ссылка на поддержку. AppHost задаёт `LEASECORE_APP_VERSION` из информационной версии своей сборки. При отдельном развёртывании Keycloak задайте эту переменную в том же формате, что у API (`версия+ревизия`). Без неё тема показывает версию разработки, считанную из `Directory.Build.props` при сборке JAR. Адрес поддержки задаётся через `Auth:SupportEmail` в AppHost или `LEASECORE_SUPPORT_EMAIL` при отдельном развёртывании.
- Письма (`src/email`, FreeMarker): общий макет `html/template.ftl` для всех писем Keycloak, свои тексты у восстановления пароля (`password-reset.ftl`) и у действий, которые назначил администратор (`executeActions.ftl`). Остальные письма берутся из базовой темы Keycloak в том же макете.

## Восстановление пароля

В realm включено `resetPasswordAllowed`: на странице входа есть «Забыли пароль?», Keycloak отправляет одноразовую ссылку на почту учётной записи (действует 30 минут, `actionTokenGeneratedByUserLifespan`). Почтовый сервер задаёт `smtpServer` в realm: `${LEASECORE_SMTP_HOST:mailpit}:${LEASECORE_SMTP_PORT:1025}`, Keycloak подставляет переменные окружения при импорте. AppHost и тесты передают адрес Mailpit, письма видны в его интерфейсе (ссылка «mailpit» в дашборде Aspire). Сценарий целиком проверяет `PasswordResetScenario`.

## Когда пересобирать

После любой правки в `src/clients/keycloak-theme` (страницы, стили, тексты, `vite.config.ts`) и после обновления `keycloakify`. Сам по себе jar не обновится: изменения темы без пересобранного jar Keycloak не увидит.

## Как пересобрать

Нужны Node 22+, pnpm (версия задана в `src/clients/package.json`, проще всего `corepack enable` или `npm i -g pnpm`), JDK 17+ и Maven: Keycloakify упаковывает тему через Maven.

```bash
cd src/clients
pnpm install
pnpm --filter leasecore-keycloak-theme build-keycloak-theme
```

Скрипт собирает тему в `src/clients/keycloak-theme/dist_keycloak` и копирует jar сюда. Закоммитьте новый `leasecore-keycloak-theme.jar` вместе с правкой темы.

## Как посмотреть

- Без Keycloak: `pnpm --filter leasecore-keycloak-theme dev` запускает страницы темы в Vite с тестовыми данными.
- В Keycloak: перезапустите AppHost (`dotnet run --project src/LeaseCore.AppHost`), Keycloak подхватит jar при старте. Проверку, что Keycloak отдаёт тему, делает `LoginThemeTests`.
