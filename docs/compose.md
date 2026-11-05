# Docker Compose из AppHost

Стенд в виде Docker Compose генерирует сам Aspire из той же модели, по которой работает `dotnet run --project src/LeaseCore.AppHost`. Руками compose-файл не пишем: всё, что меняется в `AppHost.cs` (новый контейнер, переменная, тег образа), попадает в него при следующей генерации.

## Как сгенерировать

```bash
dotnet run --project src/LeaseCore.AppHost -- --operation publish --step publish --output-path "$PWD/artifacts/compose"
```

Относительный `--output-path` Aspire считает от папки AppHost, поэтому путь абсолютный. Или Aspire CLI, если он установлен: `aspire publish -o artifacts/compose` (AppHost он находит по `aspire.config.json` в корне).

В папке появляются:

- `docker-compose.yaml`: все сервисы стенда, сеть `aspire`, тома с данными;
- `.env`: параметры (пароли, ключи, образы, порты, компания по умолчанию), значения пустые, их заполняет тот, кто поднимает стенд;
- `web.Dockerfile`: сборка SPA (`src/clients/web`) в образ YARP, который отдаёт статику и проксирует `/api` в API; `platform-web.Dockerfile` то же для админки платформы (`src/clients/platform`) с `/api` в платформу.

CI генерирует compose на каждом прогоне, проверяет его через `docker compose config` и сохраняет артефактом `docker-compose` (`.github/workflows/ci.yml`).

## Что за это отвечает в AppHost

- `builder.AddDockerComposeEnvironment("compose")` (пакет `Aspire.Hosting.Docker`) включает публикацию в Compose, если `Deploy:Target` не `kubernetes` (тогда выходит Helm-чарт, `docs/kubernetes.md`). В режиме `dotnet run` он ничего не делает.
- Keycloak в стенде собирается из `deploy/keycloak/Dockerfile`: realm и тема входа лежат в образе, путей в checkout не нужно.
- Базы: `leasecore_system` (Wolverine) и по базе на компанию (`leasecore` у demo, `leasecore_neman`), см. `docs/multitenancy.md`.
- Код под `builder.ExecutionContext.IsPublishMode` описывает отличия стенда от локального запуска: API ходит в Kafka по внутренним адресам `kafka-N:9092`, Keycloak стартует в production-режиме (`start`) с `KC_HTTP_ENABLED`, `KC_HOSTNAME=http://localhost:8080` и `KC_HOSTNAME_BACKCHANNEL_DYNAMIC`, чтобы браузер видел issuer `localhost:8080`, а API ходил за ключами по сети compose.
- `PublishAsStaticWebsite("/api", api)` у веб-приложения (экспериментальный API Aspire, `ASPIREJAVASCRIPT001`) превращает Vite-приложение в контейнер YARP. `WithConfigRoute()` добавляет ему второй маршрут: `/config.json` уходит в API (у админки в платформу), а те отвечают адресом Keycloak для браузера из `Web:Authority` (`http://localhost:8080/realms/...` на compose). Поэтому один образ SPA годится для любого стенда.
- `WithExternalHttpEndpoints()` публикует наружу порты API, веб-приложения (`5173`), админки платформы (`5174`), Keycloak (`8080`), pgweb (`8081`) и веб-интерфейса Mailpit (`8025`); остальные сервисы доступны только внутри сети.
- pgweb (браузер по базе, в дашборде это `WithPgWeb`) в compose отдельный контейнер `postgres-ui`: http://localhost:8081.
- RustFS и Mailpit заданы интеграциями Community Toolkit (`AddRustFs`, `AddMailPit`): у обоих есть проверка здоровья, и API ждёт, пока они ответят. У RustFS кроме S3 API (`9000`) есть своя консоль (`9001`, в дашборде ссылка `console`), в ней видны бакеты компаний.
- `demo-seed` в compose не попадает: стенд наполняют отдельно (`docs/demo-script.md`).
- API в стенде это три сервиса одного образа (`docs/operations.md`): `migrator` обновляет базы компаний и выходит, `api` и `worker` стартуют после его успешного завершения (`WaitForCompletion`). У `api` и `worker` политика `restart: unless-stopped`: после переноса базы компании на другой кластер они останавливаются сами и поднимаются на новой строке каталога.
- Перед PostgreSQL стоит PgBouncer `postgres-pooler` в режиме транзакций: через него API ходит в базы компаний (`ConnectionStrings:cluster-shared-pooler`), остальное напрямую (`docs/operations.md`, «Пул подключений»).
- PostgreSQL пишет логический WAL (`wal_level=logical`), чтобы с него можно было перенести компанию на другой кластер.

## Как поднять

1. Соберите образы и впишите их в `.env`:
   - `API_IMAGE`, `MIGRATOR_IMAGE` и `WORKER_IMAGE` (один и тот же образ API), `CRITTERWATCH_IMAGE` и `PLATFORM_IMAGE`: `dotnet publish src/LeaseCore.Api -t:PublishContainer`, `dotnet publish src/LeaseCore.CritterWatch -t:PublishContainer` и `dotnet publish src/Platform/LeaseCore.Platform.Api -t:PublishContainer` (образы .NET SDK, без Dockerfile);
   - `WEB_IMAGE`: `docker build -f artifacts/compose/web.Dockerfile -t leasecore-web src/clients/web`;
   - `PLATFORM_WEB_IMAGE`: `docker build -f artifacts/compose/platform-web.Dockerfile -t leasecore-platform-web src/clients/platform`;
   - `KEYCLOAK_IMAGE`: `docker build -t leasecore-keycloak deploy/keycloak`.
2. Заполните порты (`API_PORT`, `MIGRATOR_PORT`, `WORKER_PORT`, `CRITTERWATCH_PORT`, `PLATFORM_PORT`, например `8080`), пароли и ключи.
3. `DEFAULT_TENANT`: компания, которую открывает http://localhost:5173 (например `demo`); вторая открывается по http://neman.localhost:5173.
4. `docker compose --file artifacts/compose/docker-compose.yaml up -d`.

## Ограничения

- Realm из `deploy/keycloak` рассчитан на разработку: redirect только на `http://localhost:5173` и `http://<компания>.localhost:5173`, пароль `dev` у всех пользователей, секрет клиента `leasecore-api-admin` из realm. Для настоящего окружения нужен свой realm и свои секреты.
- Письма уходят в Mailpit, как и локально: и письма клиентам, и ссылки «Забыли пароль?» из Keycloak. Их видно на http://localhost:8025. Keycloak берёт адрес SMTP из `LEASECORE_SMTP_HOST` и `LEASECORE_SMTP_PORT` (по умолчанию `mailpit:1025`, это `smtpServer` в realm).
- Образы в compose не собираются: генерация только описывает стенд, сборка и публикация образов в реестр отдельный шаг.
