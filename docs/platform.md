# Платформа арендаторов

Платформа это отдельный сервис `src/Platform/LeaseCore.Platform.Api` (в Aspire ресурс `platform`): каталог лизинговых компаний, тарифы и платные функции, подготовка новой компании. Её администраторы входят в свой realm Keycloak `platform`, LeaseCore о них не знает. Экраны админки (T1–T9, B1–B2, F1 канваса) появятся в следующем PR, сейчас есть API под них и Scalar.

```
админка платформы ──► Platform API ──► база leasecore_platform, схема catalog
                          │   ▲
          platform-tenants│   │tenancy (TenantPrepared / TenantPreparationFailed)
     platform-provisioning▼   │
                        LeaseCore API ──► база компании на кластере shared
```

## Каталог

Таблицы схемы `catalog`: `tenants` (код, название, статус с историей, тариф, докупленные функции и исключения, кластер, база, бакет, имя и email первого администратора), `plans` (цена и предложение каждой функции: входит, докупается за цену, недоступна), `journal` (кто что сделал), `provisioning` (сага подготовки). Персональных данных, кроме имени и email администратора, платформа не хранит.

LeaseCore читает каталог один раз при старте из представления `catalog.leasecore_tenants` (`PlatformCatalog`, строка `ConnectionStrings:platform`), дальше его меняют события. Представление и таблицы меняются только миграциями платформы, LeaseCore видит только представление. База компании это `Database` на кластере `Cluster`: LeaseCore подключается к ней с учётными данными кластера `ConnectionStrings:cluster-<cluster>` и подменяет имя базы. Пока кластер один, `shared`.

Без `ConnectionStrings:platform` LeaseCore берёт компании из конфигурации `Tenancy:Tenants:N` (`docs/multitenancy.md`): так работают тесты и запуск без платформы.

## Функции и тарифы

Функции компании = функции тарифа ∪ докупленные ∪ выданные исключением − отключённые исключением (`Tenant.Effective`). Тарифы по умолчанию (`FeatureCatalog.DefaultPlans`, сеются один раз, дальше их правит экран B2):

| тариф | цена, BYN/мес | функции |
|---|---:|---|
| Пробный | 0 | как «Бизнес», 14 дней после подготовки |
| Старт | 690 | информирование; оргструктура докупается за 190 |
| Бизнес | 2490 | оргструктура, информирование, порталы клиента и партнёра, открытый API, брендирование; аналитика (490), SSO (390) и выделенный кластер (1200) докупаются |
| Корпоративный | от 9400 | всё, включая аналитику, SSO и выделенный кластер |

Смена тарифа снимает докупленные функции, которые новый тариф включает или не продаёт; исключения остаются. Правка тарифа пересчитывает функции всех его компаний и рассылает изменившимся `TenantChanged`.

## Статусы

`TenantLifecycle` задаёт переходы: Подготовка → Пробный → Активен ↔ Льготный период → Приостановлен → Отключён → Удалён. Приостановка и отключение требуют причину, её видят сотрудники компании (X1, X3). У отключённой компании данные хранятся 90 дней (`DataKeptUntil`). Удалённая пропадает из представления, LeaseCore отвечает на её адрес 404. Удаление данных и перенос между кластерами появятся с эксплуатацией платформы.

## Подготовка компании

`POST /api/tenants` записывает компанию в статусе Подготовка и запускает сагу `TenantProvisioning` (Wolverine, хранится в `catalog.provisioning` вместе с каталогом):

1. **База**: `create database leasecore_<код>` на кластере.
2. **Организация**: организация `<код>` с доменом `<код>.<Platform:TenantDomain>` в realm `leasecore` через сервисный клиент `leasecore-platform` (роль `manage-realm`).
3. **LeaseCore**: платформа публикует `TenantChanged` (каждый процесс LeaseCore добавляет компанию в каталог, она отвечает 503 «Готовим ваш LeaseCore») и `TenantProvisioningRequested`. Один процесс LeaseCore (`TenantProvisioningHandler`) регистрирует базу у Wolverine и Marten (`TenantDatabases`), применяет схемы, прогоняет миграции и сиды (`TenantInitializer`) и приглашает первого администратора, затем отвечает `TenantPrepared` или `TenantPreparationFailed`.
4. **Готово**: компания переходит в «Пробный», платформа рассылает `TenantChanged`.

Упавший шаг сохраняет ошибку в саге и журнале, карточка показывает её, `POST /api/tenants/{id}/provisioning/retry` повторяет шаг. Каждый шаг можно выполнить дважды без вреда.

Новая компания получает только головное подразделение «Головной офис» (`PartiesSeeder.HeadOffice`) и системные справочники. Демо-данные и сотрудники стенда идут только компаниям с флагом `Demo` (demo и neman из AppHost).

## Первый администратор

Платформа передаёт только ФИО, email и, по желанию, табельный номер. LeaseCore (`CompanyAdministratorHandler`) создаёт учётную запись Keycloak с ролью `reference-admin` в организации компании, отправляет письмо Keycloak «задайте пароль» (ссылка живёт 7 дней) и сохраняет `PendingAdministrator`. Если учётная запись с таким email уже есть, её только добавляют в организацию.

При первом входе у администратора ещё нет карточки сотрудника, поэтому приложение показывает форму «Добро пожаловать в LeaseCore» (`GET` и `POST /api/onboarding`, политика `Authenticated`). Он вводит дату рождения, документ и должность и становится работником головного подразделения (табельный номер по умолчанию `000001`); Parties каскадом пишет его доступ в OpenFGA, и приложение открывается.

## API и роли

Токен realm `platform` с аудиторией `leasecore-platform-api`, роли в claim `roles`.

| политика | роли | эндпоинты |
|---|---|---|
| `Read` | все четыре | `GET /api/overview`, `/api/tenants`, `/api/tenants/{id}`, `/api/plans`, `/api/features`, `/api/journal`, `/api/me` |
| `ManageTenants` | `platform-owner`, `tenant-manager` | `POST /api/tenants`, `PUT /api/tenants/{id}`, `POST /api/tenants/{id}/status` |
| `Provisioning` | `platform-owner`, `tenant-manager`, `support-engineer` | `POST /api/tenants/{id}/provisioning/retry` |
| `Subscriptions` | `platform-owner`, `tenant-manager`, `finance` | `POST /api/tenants/{id}/plan`, `POST` и `DELETE /api/tenants/{id}/features` |
| `ManagePlans` | `platform-owner`, `finance` | `PUT /api/plans/{code}` |

Realm `platform` требует второй фактор (TOTP) у новых пользователей. Учётные записи стенда `platform.owner`, `tenants.manager`, `support.engineer`, `finance.officer` с паролем `dev` импортируются без него.

## Настройка

```
ConnectionStrings:platform            база каталога (платформа и LeaseCore)
ConnectionStrings:cluster-<cluster>   учётные данные кластера (платформа создаёт базы, LeaseCore подключается)
Auth:Authority                        realm platform
Platform:Keycloak:Authority           realm leasecore, где живут организации
Platform:Keycloak:ClientId|ClientSecret   сервисный клиент leasecore-platform
Platform:TenantDomain                 домен адресов компаний, по умолчанию leasecore.by
Platform:Seed:Tenants:N:Id|Name|Database|Bucket|Plan|Demo   компании, которые уже работают (стенд)
```

AppHost сеет в каталог demo (тариф «Корпоративный», база и бакет `leasecore`) и neman («Старт»), обе с демо-данными. Роль базы на компанию и секреты в OpenBao придут с эксплуатацией платформы.

## Тесты

`ApiFixture` поднимает платформу рядом с API (`api.Platform`, `api.CreatePlatformClientAsync(user)`), каталог платформы в тестах пуст, компании конфигурации (demo, neman, lida) она не трогает. `PlatformTests` создают компанию, ждут подготовки, входят первым администратором и заполняют карточку, меняют функции и статус. Правила тарифов и статусов проверяют юнит-тесты `TenantTests`, изменения каталога LeaseCore `TenantCatalogChangeTests`.
