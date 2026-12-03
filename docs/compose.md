# Docker Compose из AppHost

Aspire генерирует Compose из той же модели, которая используется при локальном запуске AppHost.

```bash
dotnet dnx --yes aspire.cli@17.0.1 -- publish --non-interactive --output-path "$PWD/artifacts/compose"
```

В каталоге публикации появляются `docker-compose.yaml`, `.env` и Dockerfile веб-приложения. Заполните значения в `.env` и подготовьте образы.

- `API_IMAGE`, `MIGRATOR_IMAGE` и `WORKER_IMAGE` указывают на один образ, собранный командой `dotnet publish src/LeaseCore.Api -t:PublishContainer`.
- `CRITTERWATCH_IMAGE` собирает команда `dotnet publish src/LeaseCore.CritterWatch -t:PublishContainer`.
- `WEB_IMAGE` собирается командой `docker build -f artifacts/compose/web.Dockerfile -t leasecore-web src/clients/web`.
- `KEYCLOAK_IMAGE` собирается командой `docker build -t leasecore-keycloak deploy/keycloak`.

```bash
docker compose --file artifacts/compose/docker-compose.yaml up -d
```

Веб-приложение доступно на http://localhost:5173, Keycloak на http://localhost:8080, письма демостенда в Mailpit на http://localhost:8025. Keycloak импортирует realm `leasecore` с демонстрационными пользователями, API использует одну базу приложения `leasecore`. Мигратор обновляет её перед запуском API и worker. Настройки хранилищ описаны в [документации по эксплуатации](operations.md).
