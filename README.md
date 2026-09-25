# LeaseCore

Back-office лизинговой компании: от настройки продукта до разнесения платежей по действующим договорам.
Проект собирается за 14 дней одним разработчиком с ИИ-агентами. ТЗ и roadmap: [`docs/spec.pdf`](docs/spec.pdf), прогресс: [`docs/requirements.md`](docs/requirements.md).

## Запуск

Нужны .NET SDK 10 и Docker.

```bash
dotnet run --project src/LeaseCore.AppHost
```

Aspire поднимает PostgreSQL 17, Redis, Elasticsearch 8, RustFS, Keycloak и API, а затем открывает дашборд со ссылками на все ресурсы.

| Ресурс | Адрес |
|--------|-------|
| Дашборд Aspire | http://localhost:15080 |
| API | http://localhost:5080 (`/health`, `/api/me`) |
| Keycloak | http://localhost:8080, realm `leasecore` |

### Пользователи для разработки

Realm импортируется из [`deploy/keycloak/leasecore-realm.json`](deploy/keycloak/leasecore-realm.json). У всех пользователей пароль `dev`. Это только локальный стенд.

| Логин | Роли |
|-------|------|
| `hq.admin` | все внутренние роли |
| `product.owner` | product-owner |
| `minsk1.manager`, `gomel1.manager`, `minsk.region.head` | deal-manager |
| `compliance` | compliance-officer |
| `accountant` | accountant |
| `agent.partner` | partner, `party_id` = 1001 |

Роли `deal-manager`, `compliance-officer` и `accountant` включают право `pii.read`. Подразделение пользователя хранится в БД (ORG-2), а не в токене.

Как получить токен и вызвать API:

```bash
TOKEN=$(curl -s -X POST http://localhost:8080/realms/leasecore/protocol/openid-connect/token \
  -d grant_type=password -d client_id=leasecore-web -d username=minsk1.manager -d password=dev | jq -r .access_token)
curl -H "Authorization: Bearer $TOKEN" http://localhost:5080/api/me
```

## Тесты

```bash
dotnet test LeaseCore.slnx
```

- `tests/LeaseCore.UnitTests`: доменные расчёты.
- `tests/LeaseCore.ArchitectureTests`: границы модулей, схемы БД, `IgnoreQueryFilters` только в `[SystemHandler]`.
- `tests/LeaseCore.Api.IntegrationTests`: API на настоящих PostgreSQL и Keycloak (Testcontainers). Здесь же проверки, что каждый эндпоинт требует политику и что токен из Keycloak принимается.

## Структура

```
src/
  LeaseCore.AppHost/        Aspire: всё окружение одной командой
  LeaseCore.Api/            хост Minimal API, Wolverine, композиция модулей
  LeaseCore.ServiceDefaults/ телеметрия, health checks
  LeaseCore.Infrastructure/ аутентификация, политики, регистрация DbContext
  LeaseCore.SharedKernel/   Money, IUnitScoped, роли
  Modules/<Module>/         Parties, Reference, Catalog, Products, Origination, Contracts, Billing, Search
deploy/keycloak/            realm для разработки и тестов
docs/                       ТЗ, чеклист требований, лог метрик
```
