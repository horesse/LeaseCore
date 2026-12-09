# LeaseCore

Back-office лизинговой компании: от настройки продукта до разнесения платежей по действующим договорам.
Проект собирается за 14 дней одним разработчиком с ИИ-агентами. ТЗ и roadmap: [`docs/spec.pdf`](docs/spec.pdf), прогресс: [`docs/requirements.md`](docs/requirements.md).

## Состояние

Roadmap пройден, гейт 3 зелёный: все приёмочные сценарии E1–E7 проходят в Playwright, закрыты все 71 требование P0 и все 22 требования P1 (открыты только два P2: RLS с мультитенантностью и связи между лицами). Итоговый отчёт по метрикам: [`docs/report.md`](docs/report.md). Сценарий показа на 20–25 минут: [`docs/demo-script.md`](docs/demo-script.md).

| Сценарий | Что проверяет | Тест |
|----------|---------------|------|
| E1 | новый вид имущества без релиза | `E2E/E1NewAssetTypeScenario` |
| E2 | продукт, правило на формуле, версии 1 и 2 | `E2E/E2ProductVersionsScenario` |
| E3 | заявление, комплаенс, договор с графиком, печать docx | `E2E/E3ApplicationScenario` |
| E4 | договор не меняется после правки клиента и НСИ | `E2E/E4SnapshotScenario` |
| E5 | три платежа в BYN по договору в EUR, пени, аванс | `E2E/E5PaymentsScenario` |
| E6 | ретроактивное допсоглашение, переразнесение, «на дату» и «как знали» | `E2E/E6RevisionScenario` |
| E7 | видимость по оргструктуре, маска и закрытые платежи для партнёра | `E2E/E7VisibilityScenario` |

## Запуск

Нужны .NET SDK 11, Docker, Node.js 22+ и pnpm (`npm i -g pnpm` или `corepack enable`; версия задана в `src/clients/package.json`). Maven и JDK 17+ нужны, только чтобы пересобрать тему входа Keycloak.

```bash
dotnet run --project src/LeaseCore.AppHost
```

Aspire поднимает PostgreSQL 17, Redis, кластер Kafka из трёх брокеров (интеграционные события, [docs/kafka.md](docs/kafka.md)), Elasticsearch 8, RustFS, Keycloak, OpenFGA (авторизация, [docs/authorization.md](docs/authorization.md)), Gotenberg (docx в PDF), API и веб-приложение, а затем открывает дашборд со ссылками на все ресурсы.

Тот же стенд Aspire выгружает в Docker Compose: `dotnet dnx --yes aspire.cli@17.0.1 -- publish --non-interactive --output-path "$PWD/artifacts/compose"`, CI делает это на каждом прогоне ([docs/compose.md](docs/compose.md)). Данные приложения и очереди Wolverine хранятся в одной базе PostgreSQL, настроенной через `ConnectionStrings:leasecore`.

Запустите ресурс `demo-seed` кнопкой ▶ в дашборде Aspire. Он через API от имени пользователей сценариев заполняет стенд данными E1–E7, витриной формул, примерами лизинговых операций с договорами `OPS-…` и сценариями пакетного лизинга с договорами `PARK-…`. Примеры и шаги для показа описаны в [демо-скрипте](docs/demo-script.md). Ресурс также публикует демонстрационную редакцию политики конфиденциальности с вымышленными реквизитами. Повторный запуск добавляет недостающие сценарии и сохраняет редакцию политики, настроенную администратором.

Запуск без Aspire — `dotnet run --project src/LeaseCore.DemoSeed -- http://localhost:5080 http://localhost:8080/realms/leasecore`.

| Ресурс | Адрес |
|--------|-------|
| Веб-приложение | http://localhost:5173 |
| Дашборд Aspire | http://localhost:15080 |
| API | http://localhost:5080 (`/health`, `/api/me`) |
| Keycloak | http://localhost:8080, realm `leasecore` |
| Kafka UI | ресурс `kafka-ui` в дашборде; брокеры на `127.0.0.1:29092`, `29093`, `29094` |

### Нагрузочные тесты API (вне ТЗ)

В локальном Aspire запустите `demo-seed`, дождитесь успешного завершения и запустите ресурс `k6` кнопкой ▶. Из CLI те же ресурсы запускаются командами `aspire resource demo-seed start` и `aspire resource k6 start` с `--apphost src/LeaseCore.AppHost/LeaseCore.AppHost.csproj`.

Сценарии используют демо-аккаунт `hq.admin` и проверяют реестры заявлений, договоров и платежей, доску сделок, поиск и карточку договора, предварительный график, лицевой счёт, валютную оговорку, главную бухгалтера и портфель. Ошибки ответов, пропущенные итерации и превышения порогов p95 завершают прогон с ошибкой. Сводка по методам видна в логах ресурса, подробный JSON сохраняется в `artifacts/k6/<профиль>.json`.

Профиль `load` держит по шесть итераций в секунду для каждого из двух сценариев в течение минуты после разгона. Чтобы выбрать `smoke` (по три итерации) или `stress` (по 18 итераций в секунду), задайте `K6__Profile` перед запуском AppHost. Пороги и сценарии находятся в [`tests/LeaseCore.LoadTests/api.js`](tests/LeaseCore.LoadTests/api.js).

### Веб-приложение

[`src/clients/web`](src/clients/web): React, TypeScript, Vite, TanStack Query и Router, Ant Design 5 и [дизайн-система Aegis](docs/design-system.md). Вход через Keycloak по коду с PKCE (клиент `leasecore-web`), адрес Keycloak приходит из `/config.json`, так что одна сборка работает с любым стендом. Только десктоп.

Фронтенды лежат в `src/clients`: это workspace pnpm (`pnpm-workspace.yaml`, один `pnpm-lock.yaml` на все клиенты), `.csproj` у них нет. AppHost сам ставит пакеты (`pnpm install`) и запускает Vite. Без Aspire: запустите API и Keycloak, затем `pnpm install` в `src/clients` и `pnpm dev` в `src/clients/web`. Vite слушает порт 5173 (на него настроен redirect в realm) и проксирует `/api` на `http://localhost:5080` (или на `API_HTTP`).

`/config.json` в сборку не входит: его всегда отдаёт API с адресом Keycloak стенда (`Web:Authority`, без него `Auth:Authority`), а Vite в разработке и YARP-контейнер SPA на стенде проксируют его в API так же, как `/api`. Если задан `Web:Root` (папка `dist` после `pnpm build` в `src/clients`), API сам отдаёт и приложение. Так работают e2e-тесты.

Новогоднее оформление по умолчанию выключено. Чтобы вручную включить его для всего стенда, задайте API переменную окружения `Web__WinterThemeEnabled=true` (или `Web:WinterThemeEnabled` в конфигурации .NET) и перезапустите API. При локальном запуске через Aspire задайте ту же переменную перед запуском AppHost. Для выключения удалите переменную или задайте `false`.

### Страница входа

Вход идёт через Keycloak с темой `leasecore` из [`src/clients/keycloak-theme`](src/clients/keycloak-theme) (Keycloakify, React). Собранный jar лежит в git рядом с realm, в [`deploy/keycloak/providers`](deploy/keycloak/providers): AppHost и тесты его не собирают, а монтируют в `/opt/keycloak/providers`. После правки темы пересоберите jar сами (`pnpm build-keycloak-theme` в `src/clients`, нужны JDK и Maven) и закоммитьте его, подробности в [`deploy/keycloak/providers/README.md`](deploy/keycloak/providers/README.md). Realm выбирает тему через `"loginTheme": "leasecore"`.

Вёрстку удобно править без Keycloak: `pnpm dev` в папке темы открывает страницу на тестовых данных (`/?state=error` для неверного пароля, `/?state=timeout` для истёкшего входа).

### Пользователи для разработки

При первом запуске realm импортируется из [`deploy/keycloak/leasecore-realm.json`](deploy/keycloak/leasecore-realm.json). Пароль демонстрационных пользователей — `LeaseCore-demo-2026`. Это только локальный стенд.

[Вход, 2FA и Active Directory](docs/authentication.md) · [Выпуск версий](docs/releases.md) · [Управление политикой обработки персональных данных](docs/authentication.md#политика-обработки-персональных-данных)

Справочник API: http://localhost:5080/scalar (Scalar, ссылка есть и у ресурса `api` в дашборде Aspire). Кнопка Authorize входит в тот же realm по коду с PKCE (публичный клиент `leasecore-scalar`), после чего «Test Request» ходит в API с токеном выбранного пользователя. Документ OpenAPI: `/openapi/v1.json`. Страница и документ включаются настройкой `OpenApi:Enabled`, её ставят AppHost и профиль `http`; без неё их нет, как и в тестах. Копия документа лежит в `src/clients/web/openapi.json`, из неё orval генерирует клиент фронта (`docs/web-api-client.md`).

| Логин | Роли | Подразделение |
|-------|------|---------------|
| `hq.admin` | все внутренние роли | Головной офис (`hq`) |
| `product.owner` | product-owner | Головной офис |
| `minsk.region.head` | deal-manager | Минский регион (`hq.minsk`) |
| `minsk1.manager` | deal-manager | Филиал «Минск-1» (`hq.minsk.minsk1`) |
| `gomel1.manager` | deal-manager | Филиал «Гомель-1» (`hq.gomel.gomel1`) |
| `compliance` | compliance-officer | Головной офис |
| `accountant` | accountant | Головной офис |
| `agent.partner` | partner, `party_id` = 1001 | — |

Дерево подразделений, работники и партнёр 1001 создаются сидом при старте API. Пользователь видит данные своего подразделения и всех нижестоящих: клиента филиала «Минск-1» видят `minsk1.manager`, `minsk.region.head` и `hq.admin`, но не `gomel1.manager`. Администратор НСИ может открыть сотруднику другое подразделение на срок (ORG-18) или дать роль только в подразделении, например бухгалтера одного филиала (ORG-19), в его карточке. Визитки клиентов всех подразделений видны любому сотруднику: «Лица → Вся компания» (ORG-13). Сотрудник может сам запросить доступ к подразделению, а одобряет руководитель подразделения или администратор НСИ («Администрирование → Доступ к подразделениям», ORG-22). Своё заявление менеджер не одобряет, свой платёж бухгалтер не сторнирует (ORG-21): в демо одобряет `hq.admin` или `minsk.region.head`. Права и видимость решает OpenFGA: роли из токена действуют, только пока человек работает в компании ([docs/authorization.md](docs/authorization.md)).

Роли `deal-manager`, `compliance-officer` и `accountant` включают право `pii.read`. Без него (`product.owner`, партнёр) сервер отдаёт чувствительные поля маской: `MP *****67` или `***` (ORG-9). Подразделение пользователя хранится в БД (ORG-2), а не в токене.

Партнёр `agent.partner` видит только заявления и договоры, где он поставщик или агент, и клиентов, которых привёл сам; его заявления и клиенты попадают в подразделение, которое обслуживает партнёра. Внутренние файлы заявления и шаблоны, не утверждённые для партнёров, ему недоступны (ORG-8, ORG-10).

Как получить токен и вызвать API:

```bash
TOKEN=$(curl -s -X POST http://localhost:8080/realms/leasecore/protocol/openid-connect/token \
  -d grant_type=password -d client_id=leasecore-demo -d client_secret=leasecore-demo-dev-secret \
  -d username=minsk1.manager -d password=LeaseCore-demo-2026 | jq -r .access_token)
curl -H "Authorization: Bearer $TOKEN" http://localhost:5080/api/me
```

### API

| Раздел | Эндпоинты |
|--------|-----------|
| Оргструктура (ORG-1, ORG-2) | `GET/POST /api/org-units`, `GET/POST /api/employees`, `POST /api/employees/{id}/transfer`, `POST /api/employees/{id}/dismiss`, `GET /api/employees/{id}/assignments` |
| Лица (PER-1–5) | `GET/POST /api/parties`, `GET/PUT /api/parties/{id}`, `GET /api/parties/{id}?asOf=…`, `GET /api/parties/{id}/history`, `POST /api/parties/check-duplicate` |
| Справочники (REF-1, REF-2) | `GET/POST /api/dictionaries`, `GET/POST /api/dictionaries/{code}/entries?onDate=…`, `PUT …/entries/{id}`, `POST …/entries/{id}/close` |
| Курсы (REF-3) | `GET /api/exchange-rates/effective?currency=&date=`, `GET /api/exchange-rates`, `PUT /api/exchange-rates`, `POST /api/exchange-rates/import` |
| Каталог (CHR-1–5) | `GET/POST /api/characteristics`, `PUT/DELETE /api/characteristics/{id}`, `POST …/{id}/archive`, `POST …/{id}/restore`, `GET/POST /api/asset-types`, `POST/PUT /api/asset-types/{id}/draft`, `POST …/draft/publish`, `GET …/versions/{n}`, `GET /api/asset-schemas/{versionId}`, `POST /api/asset-schemas/{versionId}/validate` |
| Продукты (PRD-1–5) | `GET/POST /api/products`, `PUT /api/products/{id}`, `POST/PUT /api/products/{id}/draft`, `POST …/draft/publish`, `GET …/versions/{n}`, `GET …/versions/active?date=`, `POST …/versions/{n}/archive`, `GET /api/product-versions/{id}/form-schema` |
| Формулы (FRM-1–8) | `GET /api/product-versions/{id}/variables`, `POST /api/product-versions/{id}/sandbox`, `POST /api/product-versions/{id}/evaluate` |
| Шаблоны документов (DOC-1–3) | `GET/POST /api/document-templates`, `POST /api/document-templates/check`, `PUT /api/document-templates/{id}`, `GET …/{id}/file`, `GET /api/document-tags?documentType=` |
| Печать договора (DOC-2, DOC-3) | `GET/POST /api/contracts/{id}/documents`, `GET /api/contracts/{id}/documents/{documentId}/file` |
| Реестр и поиск (SRC-1–3, ORG-6) | `POST /api/search/contracts`, `GET /api/search?q=`, `GET /api/search/characteristics` |
| Заявления (APP-1–6, CMN-2) | `GET/POST /api/applications`, `GET/PUT /api/applications/{id}`, `POST …/{id}/submit`, `…/approve`, `…/reject`, `…/withdraw`, `…/check`, `…/schedule`, `POST …/{id}/files`, `GET …/{id}/files/{fileId}` |
| Договоры (CTR-1, CTR-2, CTR-7) | `GET/POST /api/contracts`, `GET /api/contracts/conclusion-preview`, `GET /api/contracts/{id}`, `GET …/{id}/changes`, `GET …/{id}/audit` |
| Допсоглашения (CTR-3–6, SCH-4) | `GET/POST/PUT/DELETE /api/contracts/{id}/draft`, `GET …/draft/diff`, `POST …/draft/rollback`, `POST …/draft/sign`, `GET …/as-of?on=&known=` |
| Платежи и сальдо (PAY-1–8) | `GET/POST /api/payments`, `POST /api/payments/import`, `POST …/{id}/bind`, `POST …/{id}/reverse`, `GET /api/billing/contracts/{id}?on=&known=`, `GET /api/billing/accounts` |
| Журнал изменений (CMN-3) | `GET /api/audit`, `GET /api/contracts/{id}/audit` |

Реестр договоров строится по индексу Elasticsearch `contracts-v2`: договоры попадают в него через outbox при каждом изменении, а при старте API индекс пересобирается из PostgreSQL. Курсы НБ РБ подгружаются фоном (`Reference:Nbrb`, по умолчанию EUR, USD, RUB за последние 30 дней). История лиц и справочников хранится через [Hindsight](https://github.com/horesse/hindsight-efcore).

## Тесты

```bash
pnpm --dir src/clients install && pnpm --dir src/clients build   # SPA для e2e-сценариев (dist в src/clients/web)
dotnet test --solution LeaseCore.slnx
```

- `tests/LeaseCore.UnitTests`: доменные правила и расчёты.
- `tests/LeaseCore.ArchitectureTests`: границы модулей, схемы БД, `IgnoreQueryFilters` только в `[SystemHandler]`.
- `tests/LeaseCore.Api.IntegrationTests`: API на настоящих PostgreSQL, Kafka, Keycloak, RustFS и Elasticsearch (Testcontainers). Здесь же проверки, что каждый эндпоинт требует политику и что токен из Keycloak принимается.
- `tests/LeaseCore.Api.IntegrationTests/E2E`: приёмочные сценарии E1–E7 на Playwright. API слушает настоящий порт и отдаёт собранное приложение, браузер входит через форму Keycloak. Chromium ставится один раз: `pwsh tests/LeaseCore.Api.IntegrationTests/bin/Debug/net11.0/playwright.ps1 install chromium`, или укажите готовый в `LEASECORE_E2E_CHROMIUM`.

Один класс тестов удобно запускать собранным исполняемым файлом тестового проекта (xunit.v3):

```bash
dotnet build tests/LeaseCore.Api.IntegrationTests
tests/LeaseCore.Api.IntegrationTests/bin/Debug/net11.0/LeaseCore.Api.IntegrationTests -class LeaseCore.Api.IntegrationTests.E2E.E7VisibilityScenario
```

Покрытие для отчёта снимается инструментом `dotnet-coverage` без изменения проектов:

```bash
dotnet tool install -g dotnet-coverage
dotnet-coverage collect -f cobertura -o coverage.xml tests/LeaseCore.UnitTests/bin/Debug/net11.0/LeaseCore.UnitTests
```

Так же для архитектурных и интеграционных тестов, затем `dotnet-coverage merge -f cobertura -o all.xml *.xml`.

## Структура

```
src/
  LeaseCore.AppHost/        Aspire: всё окружение одной командой
  LeaseCore.Api/            хост Wolverine (HTTP и сообщения), композиция модулей
  LeaseCore.ServiceDefaults/ телеметрия, health checks
  LeaseCore.Infrastructure/ аутентификация, политики, регистрация DbContext
  LeaseCore.SharedKernel/   Money, IUnitScoped, роли
  LeaseCore.Formulas/       движок формул на NCalc: закрытый список функций, decimal, проверка формул
  LeaseCore.Documents/      шаблоны docx: поиск и проверка тегов, заполнение, таблицы и QR
  LeaseCore.DemoSeed/       демо-данные E1–E7, витрины формул и лизинговых операций через API (ресурс Aspire demo-seed)
  Modules/<Module>/         Parties, Reference, Catalog, Products, Origination, Contracts, Billing, Search
  clients/                  фронтенды, workspace pnpm: web/ (React, Vite), keycloak-theme/ (Keycloakify)
deploy/keycloak/            realm и собранная тема входа (providers/) для разработки и тестов
docs/                       ТЗ, чеклист требований, лог метрик, итоговый отчёт, демо-скрипт
```
