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

1. Соберите и опубликуйте образы в свой реестр: API и CritterWatch через `dotnet publish -t:PublishContainer`, SPA по `web.Dockerfile` и админку платформы по `platform-web.Dockerfile`, Keycloak по `deploy/keycloak/Dockerfile` (realm и тема входа запечены в образ: bind mount в Kubernetes не бывает).
2. Заполните `values.yaml` или свой файл значений: `parameters.*.*_image`, все `secrets.*` (пароли, строки подключения `ConnectionStrings__system` и `ConnectionStrings__tenant_<id>`), `config.api.Tenancy__DefaultTenant` (пусто в кластере, где у каждой компании свой хост).
3. `helm upgrade --install leasecore artifacts/helm -f my-values.yaml -n leasecore --create-namespace`.

## Что отличается от compose

- Elasticsearch получает настройки как `ES_SETTING_*`: Helm читает имя с точкой (`discovery.type`) как путь в values, и чарт не рендерится.
- Ingress чарт не создаёт: внешние адреса (`*.leasecore.by` на SPA, Keycloak) описывает ingress-контроллер кластера. Он должен передавать исходный хост в `X-Forwarded-Host`, по нему API выбирает компанию (`docs/multitenancy.md`).
- Базы данных, Kafka, Redis, Elasticsearch и RustFS в чарте это одиночные StatefulSet для стенда. Для продуктива их заменяют операторы и управляемые сервисы (CloudNativePG, Strimzi), а API получает только строки подключения.

## Ограничения

- `Aspire.Hosting.Kubernetes` пока preview: формат чарта может меняться между версиями Aspire, поэтому после обновления Aspire смотрим diff артефакта.
- Миграции баз компаний выполняет API при старте; отдельная Job мигратора появится вместе с платформой арендаторов.
