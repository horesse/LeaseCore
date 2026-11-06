# LeaseCore: правила для агентов

LeaseCore — back-office лизинговой компании, который строится за 14 дней как эксперимент «один разработчик и ИИ».
ТЗ лежит в `docs/spec.pdf`, чеклист требований с ID в `docs/requirements.md`. Скоуп заморожен: всё новое помечай `(вне ТЗ)`.

## Задача = один ID требования

- Бери одно требование (`ORG-4`, `PAY-3`…) и доводи до зелёных тестов.
- ID пиши в начале коммита: `feat(PAY-3): разнесение по курсу НБ РБ`. Переделку кода ИИ помечай `fix(ai): …`.
- Сделанное отмечай в `docs/requirements.md`.
- Фича готова, когда её можно прокликать в UI, данные лежат в БД, есть валидация и авторизация, а e2e-сценарий проходит.

## Архитектура (модульный монолит)

- `src/Modules/<Module>/LeaseCore.<Module>`: реализация. `LeaseCore.<Module>.Contracts`: публичные запросы и события.
- Модуль ссылается только на `*.Contracts` других модулей, `LeaseCore.SharedKernel` и `LeaseCore.Infrastructure`.
- У модуля своя схема PostgreSQL и свой `DbContext` (`AddModuleDbContext`). Внешних ключей между схемами нет.
- Синхронные вызовы идут через Wolverine mediator; обработчик запроса только читает и помечен `[NonTransactional]` (`HandlerConventionTests`). Интеграционные события (`IIntegrationEvent`) только через Kafka с outbox и inbox в PostgreSQL, каждый модуль сам объявляет свои топики и ключи в `AddXModule` (`AddIntegrationTopic`), база в `LeaseCore.Infrastructure/Messaging`, детали в `docs/kafka.md`. Топики создаёт API при старте (`AddResourceSetupOnStartup` со спецификацией из объявления), без `AutoProvision`.
- Фоновые задачи только как cron-расписания Wolverine: модуль объявляет джобу в `AddXModule` (`AddRecurringJob<TMessage>`), работу делает `*Handler` сообщения, `BackgroundService` с таймером не пишем. Смотрим и запускаем в CritterWatch, детали в `docs/jobs.md`.
- HTTP-эндпоинты только Wolverine.HTTP: публичный статический метод с `[WolverineGet]` и `[Authorize(Policy = ...)]` в публичном классе `*Endpoints`; чтение с `[NonTransactional]`, запись в транзакции Wolverine, события возвращаются каскадом (`OutgoingMessages`), без `IDbContextOutbox`. `MapGet` и `MapGroup` не пишем, правила проверяет `EndpointConventionTests`, детали в `docs/endpoints.md`.
- Состав модулей задаёт только `src/LeaseCore.Api/Modules.cs`.
- Платформа арендаторов (`docs/platform.md`) это отдельный сервис `src/Platform/LeaseCore.Platform.Api` со своей базой, realm `platform`, сагой подготовки и админкой `src/clients/platform` (свой `openapi.json` и orval, как у `src/clients/web`); LeaseCore знает о ней только каталог (`PlatformCatalog`) и события `LeaseCore.Platform.Contracts` через Kafka. Новая компания не требует рестарта: базы регистрирует `TenantDatabases`, новое место данных компании реализует `ITenantResource` (`CopySchemaAsync` и `CopyDataAsync` для переноса между кластерами, `CleanUpSiteAsync` и `DeleteAsync` для уборки); файлы и индекс компании лежат на местах данных её кластера (`LeaseCoreTenant.Storage`, `.Search`, `docs/operations.md`).
- Docker Compose и Helm-чарт для Kubernetes не пишем руками: их генерирует Aspire из AppHost (`docs/compose.md`, `docs/kubernetes.md`, площадку выбирает `Deploy:Target`), отличия стенда от `dotnet run` описываются под `ExecutionContext.IsPublishMode`. Bind mount в стенде не используем: в Kubernetes их нет.
- Эксплуатация (`docs/operations.md`): один образ API в ролях `Host:Role` (`api`, `worker`, `migrator`; `all` локально). Схемы баз компаний в стенде обновляет только мигратор волнами с канарейкой. Миграция в одном релизе только расширяет схему; удаление или сужение идёт следующим релизом с `[ContractMigration("почему")]` (`MigrationSafetyTests`). Код, который держит базу компании, переживает её перенос на другой кластер только перезапуском процесса (`Tenancy:RestartOnMove`). PostgreSQL в чарте это кластер CloudNativePG с копиями в S3 (`CloudNativePg.cs`); база компании восстанавливается на момент времени сагой платформы `TenantRestore` копией рядом или с заменой, проверка на kind (`deploy/kind/backups.sh`).
- Мультиарендность (`docs/multitenancy.md`): база PostgreSQL на компанию, `tenant_id` в таблицы не добавляем. Данные компании трогаем только через `CurrentTenant` (строка подключения, сессия Marten с `tenant.Required.Id`, store OpenFGA, бакет, индекс, ключ кэша); код вне запроса и сообщения задаёт компанию через `CurrentTenant.Use`, а джоба работает по тику на каждую компанию. Служебное Wolverine лежит в базе `system`. Компания платформы входит в свою базу своей ролью `lc_<код>`, пароль которой платформа кладёт в OpenBao, а LeaseCore читает (`TenantSecrets`, `docs/multitenancy.md`, «Роль на компанию»); объект, который миграция или код создаёт в базе компании, должен принадлежать этой роли, поэтому DDL под учётными данными кластера в базу компании не пишем. Лимиты тарифа: модуль считает свой ресурс счётчиком `IUsageMeter` (`AddUsageMeter`), а запись, которая берёт ресурс с квотой, сначала зовёт `TenantUsage.EnsureRoomAsync` (`docs/platform.md`, «Квоты»).
- Границы проверяет `tests/LeaseCore.ArchitectureTests`. Правило не ослабляй, чтобы тест позеленел.

## Инварианты, которые нельзя нарушать

- Деньги: только `decimal` и `Money`. Округление до 0,01 AwayFromZero и только в итоговых строках, остаток уходит в последний платёж.
- Авторизация (ORG-17): политики, `pii.read` и видимые подразделения решает OpenFGA (`docs/authorization.md`, модель в `deploy/openfga`). Права из ролей токена напрямую не читаем, только через `CallerAccess`; кортежи пишет Parties каскадом `Sync*Access`, после правки модели гоняем `AuthorizationModelTests`. Роль в подразделении (ORG-19) ограничивает запись: новое место записи потока Marten под политикой роли зовёт `scope.EnsureWritable`, EF проверяет сам. Кнопки действий с записью интерфейс берёт из её `actions` (ORG-20, `RecordActions`), а не из ролей `/api/me`; новый шаг записи добавляется в её список действий.
- Видимость (ORG-4, ORG-5): скоупленные сущности реализуют `IUnitScoped`. `IgnoreQueryFilters` можно звать только в типах с `[SystemHandler]`.
- Маскирование чувствительных данных только на бэкенде (ORG-9).
- Каждый эндпоинт требует именованную политику из `Policies`. Анонимны только `/health`, `/alive` и `/api/tenant` (компания адреса, её статус и тариф для экранов до входа).
- Бизнес-даты хранятся в `DateOnly`, моменты в `DateTimeOffset`, идентификаторы в `long`. «Сегодня» это `clock.GetLocalNow()` у `TimeProvider` из DI: его локальный пояс это пояс компании `Business:TimeZone` (`BusinessTimeProvider`, по умолчанию `Europe/Minsk`), а не пояс сервера. `DateTime.Today` и `DateTime.Now` не используем, в тестах «сегодня» берём из `api.Clock.Today`.
- Расчёт графика и разнесения делается чистыми функциями без ввода-вывода и покрывается проперти-тестами (CsCheck).
- Разнесения append-only: отмена оформляется сторнирующей записью.
- Логи по `docs/logging.md`: ошибки, security (`LeaseCore.Security`) и бизнес-события через `<Module>Log`, без персональных данных; SQL и HTTP смотрим в трейсах.

## Команды

```bash
dotnet build LeaseCore.slnx                                # сборка, предупреждения = ошибки
pnpm --dir src/clients install && pnpm --dir src/clients build   # фронт (workspace pnpm), его dist нужен e2e
dotnet test --solution LeaseCore.slnx                      # юнит, архтесты, интеграционные (нужен Docker)
dotnet run --project src/LeaseCore.AppHost                 # всё окружение + дашборд Aspire и консоль CritterWatch
```

Интеграционные тесты поднимают PostgreSQL 17, Kafka, OpenFGA и Keycloak с realm и собранной темой из `deploy/keycloak` через Testcontainers. Тема входа лежит в git готовым jar (`deploy/keycloak/providers`): после правки `src/clients/keycloak-theme` пересобери его по README рядом.

## Стек

.NET 10, Wolverine (сообщения и HTTP-эндпоинты, `docs/endpoints.md`), EF Core 10 и Npgsql, PostgreSQL 17 (`ltree`, `jsonb`), Kafka (KRaft, 3 брокера), Redis (HybridCache), Elasticsearch 8, RustFS (S3), Keycloak, OpenFGA (ReBAC), NCalc (`LeaseCore.Formulas`), DocumentFormat.OpenXml, Hindsight (история лиц и НСИ, https://github.com/horesse/hindsight-efcore), CritterWatch (консоль Wolverine).
Фронтенд (с дня 5): React, TypeScript, Vite, TanStack Query и Router, shadcn/ui. API-клиент, типы, Zod-схемы и хуки генерирует orval из `src/clients/web/openapi.json`, руками типы ответов не пишем (`docs/web-api-client.md`).
Тесты: xunit.v3, Testcontainers, CsCheck, Playwright.
