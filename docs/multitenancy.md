# Мультиарендность

LeaseCore обслуживает несколько лизинговых компаний (арендаторов). У каждой своя база PostgreSQL, внутри неё те же схемы модулей, что и раньше; колонок `tenant_id` нет. Общей базы с данными компаний нет. Код арендатора (`demo`, `neman`) это латиница, цифры и дефис, 2–30 символов.

## Откуда берётся арендатор

| где выполняется код | кто задаёт арендатора |
|---|---|
| HTTP-запрос | хост `neman.leasecore.by` (Finbuckle, `__tenant__.*`); за прокси SPA или ingress хост приходит в `X-Forwarded-Host` (`Tenancy:TrustForwardedHost`) |
| хост без компании (`localhost`, IP) | `Tenancy:DefaultTenant`; в кластере пусто, и такой запрос к `/api` получает 404 `TENANT_NOT_FOUND` |
| тесты и локальные инструменты | заголовок `X-Tenant` при `Tenancy:TenantHeader=true` (членство в организации проверяется всё равно) |
| сообщение Wolverine | заголовок конверта `tenant-id`: Wolverine ставит его на всё, что отправлено в запросе или обработчике, и он переживает Kafka |
| джоба по расписанию | расписание одно, его тик (`RecurringJobTick`) рассылает сообщение джобы каждому арендатору отдельно |
| старт, миграции, сиды | `DatabaseInitializer` проходит по всем арендаторам через `CurrentTenant.Use` |

Всё, что трогает данные компании, спрашивает `CurrentTenant` (`LeaseCore.Infrastructure/Tenancy`):

- `DbContext` модулей: строка подключения арендатора (`CurrentTenant.Of(sp)`: сначала арендатор сообщения из Wolverine, потом арендатор потока);
- Marten: `MultiTenantedDatabases`, код арендатора это `TenantId` Marten; сессии в эндпоинтах и обработчиках открывает Wolverine, свои сессии открываем с `tenant.Required.Id`;
- outbox и inbox Wolverine: в базе арендатора (`RegisterStaticTenants`), служебное (узлы, расписания) в базе `system`;
- OpenFGA: отдельный store `leasecore-<tenant>`;
- RustFS: бакет арендатора (`Tenancy:Tenants:N:Bucket`, по умолчанию `lc-<tenant>`);
- Elasticsearch: индекс `<tenant>-contracts-v2`;
- HybridCache: ключи и теги с префиксом `<tenant>:` (декоратор, код модулей не меняется);
- блокировки редактирования: advisory-локи в базе арендатора.

Код без арендатора, которому нужны данные компании, падает с `TenantRequiredException`, а не угадывает компанию.

## Доступ

Компания это организация Keycloak в общем realm `leasecore`, её alias совпадает с кодом арендатора. SPA, Scalar и DemoSeed просят scope `organization:*`, и в токене приходит claim `organization` со списком компаний пользователя. Пользователь, которого нет в организации, получает 403 `TENANT_FORBIDDEN` и строку в `LeaseCore.Security`. В потоке входа realm шаг «Organization» (вход сначала по логину, identity-first) выключен: компанию выбирает адрес, а не форма входа, поэтому realm несёт свои `authenticationFlows`. Учётная запись, которую API создаёт или привязывает к сотруднику, вступает в организацию текущей компании (`IAccountDirectory.JoinCompanyAsync`, сервисному клиенту для этого нужна роль `manage-realm`).

## Настройка

```
ConnectionStrings:system            база Wolverine: узлы, расписания, сообщения вне компании
ConnectionStrings:tenant-<id>       база каждой компании
Tenancy:Tenants:N:Id|Name|Bucket    список компаний (пока из конфигурации, позже из каталога платформы)
Tenancy:DefaultTenant               компания для хоста без компании
Tenancy:TenantHeader                разрешить X-Tenant
Tenancy:TrustForwardedHost          брать хост из X-Forwarded-Host
```

AppHost объявляет `demo` (старая база `leasecore` и бакет `leasecore`, локальные данные сохраняются) и `neman` (база `leasecore_neman`). Обе компании проходят миграции и сиды. Локально: http://localhost:5173 это demo, http://neman.localhost:5173 это neman (Vite проксирует `/api` с `X-Forwarded-Host`).

## Тесты

`ApiFixture` поднимает обе базы, по умолчанию тесты работают в demo. `api.CreateClientAsync(user, ApiFixture.NemanTenant)` ходит в neman заголовком, `using var tenant = api.InTenant();` нужен тесту, который сам берёт сервисы из контейнера (хранилища, шину, джобы). `TenancyTests` и сценарий сделки в `DealsTests` для neman проверяют изоляцию.
