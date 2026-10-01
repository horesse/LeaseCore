# Kafka: интеграционные события

Интеграционные события между модулями ходят только через Kafka. Синхронные запросы между модулями остаются в Wolverine mediator (`IMessageBus.InvokeAsync`) и в Kafka не попадают.

Свои топики объявляет сам модуль, в `AddXModule`: `builder.AddIntegrationTopic("contracts", partitions: 6, topic => topic.Event<ContractChanged>(e => e.ContractId))`. Общая сборка `LeaseCore.Infrastructure` даёт только базу (`Messaging/`): реестр объявлений, подключение Wolverine, проверку топиков при старте и создание топиков. По объявлениям модулей API публикует и подписывается, а `kafka-topics` и тесты создают топики. Событие без объявленного топика не пройдёт архитектурный тест `IntegrationEventTests` (Wolverine молча выбрасывает сообщение без подписчика).

## Как событие доходит

```
транзакция модуля ── commit ──► outbox (PostgreSQL, схема wolverine) ──► Kafka-топик ──► inbox (PostgreSQL) ──► обработчик
```

- Публикация идёт через `IDbContextOutbox<T>`: событие уходит тогда и только тогда, когда транзакция модуля зафиксирована.
- Продюсер идемпотентный, `acks=all`, сжатие zstd. Брокер подтверждает запись, когда она есть минимум на двух репликах (`min.insync.replicas=2`).
- Потребитель Wolverine сохраняет сообщение в inbox в PostgreSQL и только потом сдвигает offset. Повтор из outbox после сбоя отсекается по идентификатору сообщения.
- Доставка at-least-once, обработчики это учитывают (`RevisionSignedHandler` пропускает уже применённую редакцию, `NotifyHandler` пишет по уникальному ключу).
- События одного ключа обрабатываются по очереди и в порядке записи, события разных ключей параллельно (`ProcessConcurrentlyByKey`).
- Локальной доставки в тот же процесс нет (`DisableConventionalLocalRouting`): обработчик внутри монолита такой же потребитель, как любой внешний.
- Не событие и поэтому не в Kafka: `Notify` (CMN-4, запись уведомления в БД) идёт через локальную очередь `notifications` с durable inbox в PostgreSQL.

## Топики

Имя `leasecore.<модуль>.events`, один топик на модуль-источник; Parties объявляет ещё `leasecore.org-units.events` для переносов подразделений. Ключ сообщения: агрегат, о котором событие, поэтому события одного договора, лица, заявления лежат в одной партиции и читаются по порядку.

| Топик | Партиции | Событие | Ключ | Когда |
|-------|---------:|---------|------|-------|
| `leasecore.parties.events` | 6 | `PartyChanged` | `PartyId` | объявлено, пока не публикуется |
| | | `ClientComplianceChanged` | `PartyId` | решение комплаенса по клиенту (PER-6) |
| `leasecore.origination.events` | 3 | `ApplicationApproved` | `ApplicationId` | заявление одобрено (APP-5) |
| `leasecore.contracts.events` | 6 | `ContractConcluded` | `ContractId` | договор заключён (CTR-1) |
| | | `ContractChanged` | `ContractId` | изменилось то, что показывает реестр: статус, комплаенс (SRC-1) |
| | | `RevisionSigned` | `ContractId` | подписана редакция (PAY-1, PAY-6) |
| `leasecore.billing.events` | 6 | `AccountChanged` | `ContractId` | изменился лицевой счёт: просрочка, аванс (SRC-1) |
| `leasecore.catalog.events` | 1 | `AssetSchemaPublished` | `AssetTypeId` | объявлено, пока не публикуется |
| `leasecore.products.events` | 1 | `ProductVersionPublished` | `ProductId` | объявлено, пока не публикуется |
| `leasecore.reference.events` | 3 | `RateImported` | `CurrencyCode` | объявлено, пока не публикуется |
| | | `RateIndexValueSet` | `IndexCode` | новое значение индекса ставки (REF-4, SCH-6) |
| `leasecore.org-units.events` | 1 | `UnitMoved`, `UnitMoveCompleted` | `org-tree` | перенос подразделения (ORG-11); все переносы идут в одном порядке |

Хранение 7 суток (`retention.ms`): это окно для повторного чтения, а не архив, источник истины остаётся в схемах PostgreSQL. `cleanup.policy=delete`, `unclean.leader.election.enable=false`.

Число партиций задаётся при создании. Поднять его можно вручную (порядок событий одного ключа при этом нарушится на границе), уменьшить нельзя. Проверка старта API предупреждает, если в кластере партиций меньше, чем в объявлении модуля.

## Сообщение

| Что | Значение |
|-----|----------|
| Key | строка, ключ из таблицы выше |
| Value | JSON, имена свойств camelCase, суммы `decimal` числом, даты `yyyy-MM-dd` (`DateOnly`), моменты ISO 8601 с смещением (`DateTimeOffset`) |
| Header `message-type` | полное имя CLR-типа события, например `LeaseCore.Contracts.Contracts.ContractConcluded` |
| Остальные заголовки | служебные заголовки Wolverine (идентификатор сообщения, correlation id и т. п.) |

Поля события описаны записями в `*.Contracts/Events.cs` каждого модуля, это и есть схема сообщения. Поле можно добавлять, не удаляя и не переименовывая старые: потребители читают по имени и игнорируют лишнее. Ломающее изменение оформляется новым типом события.

## Подписаться на события

Внутри монолита достаточно обработчика Wolverine с типом события в параметре (`*Handler` или `*Consumer`, см. `HandlerConventionTests`): подписка на топик уже есть. Нового типа события ещё нет: опишите его записью в `Events.cs` модуля-источника, реализуйте `IIntegrationEvent` и добавьте `.Event<T>(ключ)` в объявление топика этого модуля.

Внешний потребитель берёт нужный топик со своей consumer group. Группа API называется `leasecore` (`Kafka:ConsumerGroup`), чужая группа читает независимо и ничего не сдвигает.

## Настройка

| Ключ | Что |
|------|-----|
| `ConnectionStrings:kafka` | bootstrap-серверы `host:port,host:port`; без них API не стартует. Aspire передаёт адреса трёх брокеров |
| `Kafka:ConsumerGroup` | группа потребителей API, по умолчанию `leasecore` |
| `Kafka:ReplicationFactor` | реплик у каждой партиции при создании топиков, по умолчанию 3 |
| `Kafka:Client:<имя librdkafka>` | любая настройка клиента: `security.protocol`, `sasl.mechanism`, `sasl.username`, `ssl.ca.location`… |

Топики приложение не создаёт: Wolverine запущен без `AutoProvision`, на брокерах `auto.create.topics.enable=false`. При старте `KafkaTopicsCheck` сверяет объявления модулей с кластером и останавливает API, перечисляя недостающие топики.

Создаёт топики команда `dotnet LeaseCore.Api.dll kafka-topics`: веб-хост не стартует, нужны только `ConnectionStrings:kafka` и при необходимости `Kafka:ReplicationFactor` (по умолчанию 3; на одном брокере 1) и `Kafka:Client:*`. Команда создаёт недостающие топики и выставляет настройки (`min.insync.replicas` = репликация − 1, хранение, `unclean.leader.election.enable=false`) всем объявленным; повтор безопасен. Партиции существующего топика она не меняет, только предупреждает.

## Кластер в Aspire

`src/LeaseCore.AppHost/KafkaCluster.cs`: три брокера Apache Kafka 4.1 в режиме KRaft (каждый и брокер, и контроллер, без ZooKeeper), образ `apache/kafka`, свои тома `leasecore-kafka-1..3`. Репликация 3, `min.insync.replicas=2`: падение любого одного брокера не теряет события и не останавливает запись. При падении двух записи отклоняются (`NOT_ENOUGH_REPLICAS`), события ждут в outbox PostgreSQL и уходят, когда кворум вернётся.

| Ресурс | Что |
|--------|-----|
| `kafka-1`, `kafka-2`, `kafka-3` | брокеры; с хоста `localhost:29092`, `29093`, `29094`, между контейнерами `kafka-N:9092` |
| `kafka-topics` | тот же API с аргументом `kafka-topics`: создаёт объявленные модулями топики и выставляет им настройки, повторный запуск безопасен; API ждёт её завершения |
| `kafka-ui` | Kafka UI (kafbat), только чтение: топики, партиции, сообщения, группы |

Порты брокеров на хосте фиксированные: брокер объявляет адрес, по которому клиент должен к нему прийти.

На настоящем кластере те же топики создаёт та же команда с адресами брокеров в `ConnectionStrings__kafka`.

## Тесты

Интеграционные тесты поднимают один брокер Kafka (Testcontainers, `apache/kafka:4.1.0`, репликация 1) и создают топики тем же `KafkaTopicsProvisioner` по тем же объявлениям модулей. `KafkaEventsTests` читает топик обычным потребителем и проверяет ключ, заголовок и тело, что топики есть с нужным числом партиций, что повторное создание возвращает настройки топика, что неизвестный топик не создаётся сам и что старт API падает, когда топика нет. Перенос подразделения (`OrgUnitMoveTests`) проходит через Kafka дважды: `UnitMoved`, затем `UnitMoveCompleted`.

События приходят после ответа на запрос, поэтому тесты и клиенты ждут результата (`Eventually`), а не читают сразу.
