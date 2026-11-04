# Kubernetes из AppHost

Целевая площадка LeaseCore это Kubernetes. Как и Docker Compose (`docs/compose.md`), манифесты руками не пишем: Aspire выгружает из той же модели AppHost Helm-чарт (пакет `Aspire.Hosting.Kubernetes`). Площадку выбирает параметр `Deploy:Target`: `kubernetes` для чарта, иначе compose. Одновременно у AppHost одна площадка, иначе Aspire не знает, куда класть ресурсы.

## Как сгенерировать

```bash
Deploy__Target=kubernetes dotnet run --project src/LeaseCore.AppHost -- --operation publish --step publish --output-path "$PWD/artifacts/helm"
helm lint artifacts/helm
helm template leasecore artifacts/helm
```

В папке появляются `Chart.yaml`, `values.yaml`, `templates/<ресурс>/` (Deployment или StatefulSet, Service, ConfigMap, Secret на каждый ресурс) и `web.Dockerfile` с `platform-web.Dockerfile`. CI генерирует чарт на каждом прогоне, проверяет `helm lint` и `helm template` и сохраняет артефактом `helm-chart` (`.github/workflows/ci.yml`).

## Как поставить

0. Один раз на кластер поставьте операторы, которые чарт ожидает: cert-manager, CloudNativePG 1.30 и плагин Barman Cloud 0.15 в пространство `cnpg-system` (команды и версии в `deploy/kind/backups.sh`).
1. Соберите и опубликуйте образы в свой реестр: API и CritterWatch через `dotnet publish -t:PublishContainer`, SPA по `web.Dockerfile` и админку платформы по `platform-web.Dockerfile`, Keycloak по `deploy/keycloak/Dockerfile` (realm и тема входа запечены в образ: bind mount в Kubernetes не бывает).
2. Заполните `values.yaml` или свой файл значений: `parameters.*.*_image`, все `secrets.*` (пароли, строки подключения `ConnectionStrings__system` и `ConnectionStrings__tenant_<id>`), `config.api.Tenancy__DefaultTenant` (пусто в кластере, где у каждой компании свой хост).
3. `helm upgrade --install leasecore artifacts/helm -f my-values.yaml -n leasecore --create-namespace`.

## Мигратор и процессы

API в чарте это три ресурса одного образа (`docs/operations.md`): Job `migrator-job` с Helm-хуком `post-install,pre-upgrade` обновляет схемы баз компаний волнами до раскатки подов, Deployment `api` отвечает на HTTP, Deployment `worker` слушает Kafka и запускает джобы. Упавший мигратор валит `helm upgrade`, старые поды продолжают работать на прежней версии. `openfga migrate` тоже Job-хук, с весом `-1`. Job пишет `PublishAsKubernetesJob` (`src/LeaseCore.AppHost/KubernetesJob.cs`): Aspire сам умеет только Deployment и StatefulSet.

Когда базу компании переносят на другой кластер, поды `api` и `worker` завершаются сами и Kubernetes запускает их на новой строке каталога.

## Что отличается от compose

- Elasticsearch получает настройки как `ES_SETTING_*`: Helm читает имя с точкой (`discovery.type`) как путь в values, и чарт не рендерится.
- Ingress чарт не создаёт: внешние адреса (`*.leasecore.by` на SPA, Keycloak) описывает ingress-контроллер кластера. Он должен передавать исходный хост в `X-Forwarded-Host`, по нему API выбирает компанию (`docs/multitenancy.md`).
- PostgreSQL в чарте это кластер CloudNativePG (`Cluster` `postgres`, `src/LeaseCore.AppHost/CloudNativePg.cs`) вместо StatefulSet Aspire: три экземпляра (`Deploy:Postgres:Instances`), архив WAL и ночные полные копии в RustFS через плагин Barman Cloud (`ObjectStore` `postgres-backups`, `ScheduledBackup` `postgres-daily`). Сервис `postgres-service` смотрит на текущий первичный экземпляр, поэтому строки подключения чарта остаются такими, как их пишет Aspire. Пароль суперпользователя это тот же `secrets.postgres.postgres_password`. Как копии и восстановление работают, в `docs/operations.md`.
- Перед кластером стоит `Pooler` CloudNativePG `postgres-pooler` (PgBouncer в режиме транзакций, `Deploy:Postgres:PoolerInstances` экземпляров): базы компаний LeaseCore открывает через `postgres-pooler-service` (`ConnectionStrings:cluster-shared-pooler`), платформа, база `system`, перенос и восстановление ходят в `postgres-service` напрямую (`docs/operations.md`, «Пул подключений»).
- Платформа ходит в API Kubernetes за копиями и восстановлением под сервисным аккаунтом `platform-backups` (Role и RoleBinding в чарте).
- Kafka, Redis, Elasticsearch и RustFS в чарте это одиночные StatefulSet и Deployment для стенда; для продуктива их заменяют операторы и управляемые сервисы (Strimzi, свой S3), а API получает только строки подключения.

## Ограничения

- `Aspire.Hosting.Kubernetes` пока preview: формат чарта может меняться между версиями Aspire, поэтому после обновления Aspire смотрим diff артефакта.
- Чарт не ставит операторы (cert-manager, CloudNativePG, Barman Cloud): без их CRD `helm install` откажет.
