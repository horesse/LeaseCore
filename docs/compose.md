# Docker Compose из AppHost

Aspire генерирует Compose из той же модели, которая используется при локальном запуске AppHost.

```bash
dotnet dnx --yes aspire.cli@17.0.1 -- do prepare-compose --non-interactive --environment demo --output-path "$PWD/artifacts/compose"
```

Aspire собирает образы, записывает `docker-compose.yaml` и заполняет `.env.demo`. API, worker и мигратор используют один образ из `API_IMAGE`. Для режима наблюдения в CritterWatch можно оставить `JASPERFX_LICENSE` пустым.

```bash
docker compose --env-file artifacts/compose/.env.demo --file artifacts/compose/docker-compose.yaml up -d
```

Веб-приложение доступно на http://localhost:5173, Keycloak на http://localhost:8080, письма демостенда в Mailpit на http://localhost:8025. Keycloak импортирует realm `leasecore` с демонстрационными пользователями при первом запуске. Учётные записи, настройки LDAP и факторы входа сохраняются в базе `keycloak`, а мигратор обновляет базу приложения `leasecore` перед запуском API и worker. Настройки хранилищ описаны в [документации по эксплуатации](operations.md).
