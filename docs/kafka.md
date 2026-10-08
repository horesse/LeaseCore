# Kafka: интеграционные события

Интеграционные события между модулями ходят только через Kafka. Синхронные запросы между модулями остаются в Wolverine mediator (`IMessageBus.InvokeAsync`) и в Kafka не попадают.

Свои топики объявляет сам модуль, в `AddXModule`: `builder.AddIntegrationTopic("contracts", partitions: 6, topic => topic.Event<ContractChanged>(e => e.ContractId))`. Общая сборка `LeaseCore.Infrastructure` даёт только базу (`Messaging/`): реестр объявлений и подключение Wolverine. По объявлениям модулей API публикует, подписывается и при старте создаёт топики. Событие без объявленного топика не пройдёт архитектурный тест `IntegrationEventTests` (Wolverine молча выбрасывает сообщение без подписчика).

## Как событие доходит

```
транзакция модуля ── commit ──► outbox (PostgreSQL, схема wolverine) ──► Kafka-топик ──► inbox (PostgreSQL) ──► обработчик
```

- Событие публикуется каскадом: эндпоинт или обработчик возвращает его (или `OutgoingMessages`), транзакционное middleware Wolverine сохраняет его в outbox в той же транзакции, что и данные модуля (EF или Marten). Событие уходит тогда и только тогда, когда транзакция зафиксирована. `IDbContextOutbox` не используется, это проверяет архтест.
- Продюсер идемпотентный, `acks=all`, сжатие zstd. Брокер подтверждает запись, когда она есть минимум на двух репликах (`min.insync.replicas=2`).
- Потребитель Wolverine сохраняет сообщение в inbox в PostgreSQL и только потом сдвигает offset. Повтор из outbox после сбоя отсекается по идентификатору сообщения.
- Доставка at-least-once, обработчики это учитывают (`RevisionSignedHandler` пропускает уже применённую редакцию, `NotifyHandler` пишет по уникальному ключу).
- События одного ключа обрабатываются по очереди и в порядке записи, события разных ключей параллельно (`ProcessConcurrentlyByKey`).
- Локальной доставки в тот же процесс нет (`DisableConventionalLocalRouting`): обработчик внутри монолита такой же потребитель, как любой внешний.
- Не событие и поэтому не в Kafka: `Notify` (CMN-4, запись уведомления в БД) идёт через локальную очередь `notifications` с durable inbox в PostgreSQL. Так же устроена очередь `informing` (INF-1): `LetterOccurrence` (событие договора, по которому нужно письмо) и `SendDueLetters` (отправить срочные письма).

## Топики

Имя `leasecore.<модуль>.events`, один топик на модуль-источник; Parties объявляет ещё `leasecore.org-units.events` для переносов подразделений. Ключ сообщения: агрегат, о котором событие, поэтому события одного договора, лица, заявления лежат в одной партиции и читаются по порядку.

| Топик | Партиции | Событие | Ключ | Когда |
|-------|---------:|---------|------|-------|
| `leasecore.parties.events` | 6 | `PartyChanged` | `PartyId` | объявлено, пока не публикуется |
| | | `PartyEmailAdded` | `PartyId` | у лица появился email, которого не было (INF-5); адреса в событии нет |
| | | `ClientComplianceChanged` | `PartyId` | решение комплаенса по клиенту (PER-6) |
| `leasecore.origination.events` | 3 | `ApplicationStarted` | `ApplicationId` | заявление создано (DEAL-1) |
| | | `ApplicationDraftSaved` | `ApplicationId` | черновик сохранён: клиент и сумма (DEAL-1, DEAL-2) |
| | | `ApplicationSubmitted` | `ApplicationId` | передано на рассмотрение (APP-5, DEAL-1) |
| | | `ApplicationApproved` | `ApplicationId` | заявление одобрено (APP-5) |
| | | `ApplicationRejected`, `ApplicationWithdrawn`, `ApplicationExpired` | `ApplicationId` | заявление закрыто человеком или сделкой (DEAL-2, DEAL-3) |
| `leasecore.contracts.events` | 6 | `ContractConcluded` | `ContractId` | договор заключён (CTR-1, INF-1) |
| | | `ContractChanged` | `ContractId` | изменилось то, что показывает реестр: статус, комплаенс (SRC-1) |
| | | `RevisionSigned` | `ContractId` | подписана редакция (PAY-1, PAY-6, INF-1) |
| | | `ContractStatusChanged` | `ContractId` | договор сменил статус: действует, завершён, выкуплен, расторгнут (INF-1) |
| `leasecore.deals.events` | 3 | `DealWon`, `DealLost` | `DealId` | итог сделки: первый платёж или закрытие без договора (DEAL-4) |
| `leasecore.billing.events` | 6 | `AccountChanged` | `ContractId` | изменился лицевой счёт: просрочка, аванс (SRC-1) |
| | | `PaymentReceived` | `ContractId` | платёж клиента привязан к договору (INF-1) |
| | | `AccountWentOverdue` | `ContractId` | счёт перешёл из «без долга» в просрочку (INF-1) |
| `leasecore.catalog.events` | 1 | `AssetSchemaPublished` | `AssetTypeId` | объявлено, пока не публикуется |
| `leasecore.products.events` | 1 | `ProductVersionPublished` | `ProductId` | объявлено, пока не публикуется |
| `leasecore.reference.events` | 3 | `RateImported` | `CurrencyCode` | объявлено, пока не публикуется |
| | | `RateIndexValueSet` | `IndexCode` | новое значение индекса ставки (REF-4, SCH-6) |
| `leasecore.org-units.events` | 1 | `UnitMoved`, `UnitMoveCompleted` | `org-tree` | перенос подразделения (ORG-11); все переносы идут в одном порядке |
| `leasecore.platform-tenants.events` | 3 | `TenantChanged` | код компании | платформа изменила компанию: каждый процесс LeaseCore читает с хвоста без inbox и меняет каталог в памяти (`docs/platform.md`) |
| `leasecore.platform-provisioning.events` | 3 | `TenantProvisioningRequested` | код компании | платформа просит подготовить компанию; обрабатывает один процесс LeaseCore |
| `leasecore.tenancy.events` | 3 | `TenantPrepared`, `TenantPreparationFailed` | код компании | ответ LeaseCore платформе |

Топики платформы объявляют обе стороны: отправитель `AddOutgoingIntegrationTopic` (создаёт топик, не слушает), получатель `AddIncomingIntegrationTopic` (слушает, с `broadcast: true` каждый процесс читает с хвоста в памяти, без группы и inbox). В LeaseCore их объявляет `AddPlatformTopics`, у платформы своя группа `leasecore-platform`.

Хранение 7 суток (`retention.ms`): это окно для повторного чтения, а не архив, источник истины остаётся в схемах PostgreSQL. `cleanup.policy=delete`, `unclean.leader.election.enable=false`.

Число партиций задаётся при создании. Поднять его можно вручную (порядок событий одного ключа при этом нарушится на границе), уменьшить нельзя. 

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
| `Kafka:ReplicationFactor` | реплик у каждой партиции, когда API создаёт топик, по умолчанию 3; на одном брокере 1 |
| `Kafka:Client:<имя librdkafka>` | любая настройка клиента: `security.protocol`, `sasl.mechanism`, `sasl.username`, `ssl.ca.location`… |

Топики создаёт сам API при старте, до запуска слушателей: `AddResourceSetupOnStartup` Wolverine (не `AutoProvision` транспорта) создаёт каждый объявленный топик со спецификацией из объявления модуля: партиции, `Kafka:ReplicationFactor`, `min.insync.replicas` = репликация − 1, хранение 7 суток, `unclean.leader.election.enable=false`. Брокеры сами топики не создают (`auto.create.topics.enable=false`).

Существующий топик Wolverine не трогает. Если поменяли партиции или настройки в объявлении, на живом кластере их меняют вручную (`kafka-topics.sh --alter`, `kafka-configs.sh --alter`). Два экземпляра API, стартующие одновременно, не мешают друг другу: второй получает «топик уже есть» и идёт дальше. Учётной записи API нужно право создавать топики.

## Кластер в Aspire

`src/LeaseCore.AppHost/KafkaCluster.cs`: три брокера Apache Kafka 4.1 в режиме KRaft (каждый и брокер, и контроллер, без ZooKeeper), образ `apache/kafka`, свои тома `leasecore-kafka-1..3`. Репликация 3, `min.insync.replicas=2`: падение любого одного брокера не теряет события и не останавливает запись. При падении двух записи отклоняются (`NOT_ENOUGH_REPLICAS`), события ждут в outbox PostgreSQL и уходят, когда кворум вернётся.

| Ресурс | Что |
|--------|-----|
| `kafka-1`, `kafka-2`, `kafka-3` | брокеры; с хоста `127.0.0.1:29092`, `29093`, `29094`, между контейнерами `kafka-N:9092` |
| `kafka-ui` | Kafka UI (kafbat), только чтение: топики, партиции, сообщения, группы |

Порты брокеров на хосте фиксированные: брокер объявляет адрес, по которому клиент должен к нему прийти. Адрес `127.0.0.1`, а не `localhost`: Aspire публикует порт контейнера только на IPv4, а `localhost` в Windows сначала разрешается в `::1`, и каждое подключение к брокеру ждёт около двух секунд на закрытом IPv6-порту.

Брокер в дашборде становится здоровым, только когда видит в кластере все три брокера (health check в `KafkaCluster.cs`), и API ждёт каждого. Иначе на первом запуске создание топика с репликацией 3 упало бы, пока третий брокер ещё входит в кластер.

## Тесты

Интеграционные тесты поднимают один брокер Kafka (Testcontainers, `apache/kafka:4.3.1`, репликация 1) топики создаёт сам API при старте (`Kafka__ReplicationFactor=1`). `KafkaEventsTests` читает топик обычным потребителем и проверяет ключ, заголовок и тело, что топики есть с нужным числом партиций, что топики созданы с настройками из объявления и что неизвестный топик не создаётся сам. Перенос подразделения (`OrgUnitMoveTests`) проходит через Kafka дважды: `UnitMoved`, затем `UnitMoveCompleted`.

События приходят после ответа на запрос, поэтому тесты и клиенты ждут результата (`Eventually`), а не читают сразу.
