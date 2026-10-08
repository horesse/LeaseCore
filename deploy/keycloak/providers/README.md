# Тема страницы входа Keycloak

`leasecore-keycloak-theme.jar` — собранная тема `leasecore` (Keycloakify, React) из [`src/clients/keycloak-theme`](../../../src/clients/keycloak-theme). Jar лежит в git, поэтому AppHost, интеграционные тесты и CI его не собирают: AppHost монтирует файл в `/opt/keycloak/providers`, тесты берут его отсюда же, а realm (`../leasecore-realm.json`) выбирает тему через `"loginTheme": "leasecore"`.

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
