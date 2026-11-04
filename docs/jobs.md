# Фоновые задачи и CritterWatch

Фоновая задача (джоба) это cron-расписание Wolverine (`opts.Schedules`), которое в нужный момент отправляет сообщение, а работу делает обработчик этого сообщения. Таймеров в `BackgroundService` больше нет. Смотреть расписания, следующий и последний запуск, ошибки и dead letters можно в консоли CritterWatch.

## Какие джобы есть

| Джоба | Сообщение и обработчик | Что делает | Cron по умолчанию | Настройки |
|-------|------------------------|------------|-------------------|-----------|
| `billing-ledger` | `RunLedgerJob` → `ReconcileAccount` на каждый отставший счёт | доводит лицевые счета до сегодня: пени (PAY-5), платежи, которые ждали курса (PAY-3) | `0 * * * *`, раз в час | `Billing:Ledger:Enabled`, `Billing:Ledger:Cron` |
| `parties-access` | `ReconcileAccess` → `ReconcileAccessHandler` | сверяет кортежи OpenFGA с ролями, оргструктурой, работниками и доступами на срок, чинит то, что оставило потерянное сообщение (ORG-17, `docs/authorization.md`) | `17 * * * *`, раз в час | `Parties:AccessJob:Enabled`, `Parties:AccessJob:Cron` |
| `parties-usage` | `ReportUsage` → `ReportUsageHandler` | меряет компанию счётчиками квот всех модулей и шлёт `TenantUsageReported` платформе (`docs/platform.md`, «Квоты») | `41 * * * *`, раз в час | `Parties:UsageJob:Enabled`, `Parties:UsageJob:Cron` |
| `parties-powers-of-attorney` | `RemindPowersOfAttorney` → `RemindPowersOfAttorneyHandler` | уведомляет менеджеров сделок подразделения, что доверенность сотрудника клиента или партнёра истекает через 30 и через 7 дней | `0 8 * * *`, каждый день в 8:00 | `Parties:PowersOfAttorneyJob:Enabled`, `Parties:PowersOfAttorneyJob:Cron` |
| `informing-letters` | `RunInformingJob` → `InformingJob` | планирует датированные письма, отправляет срочные и пакетные, чистит журнал (INF-1) | `* * * * *`, раз в минуту | `Informing:Job:Enabled`, `Informing:Job:Cron` |
| `reference-nbrb-rates` | `ImportNbrbRates` → `NbrbImportJob` | загружает курсы НБ РБ за дни без курса: последние `BackfillDays` дней и завтра (REF-3) | `0 */6 * * *`, раз в 6 часов | `Reference:Nbrb:Enabled`, `Reference:Nbrb:Cron`, `Reference:Nbrb:BackfillDays` |

Cron в формате из 5 полей (минута, час, день, месяц, день недели) или из 6 с секундами впереди. Время считается в поясе `Jobs:TimeZone`, без него в поясе компании `Business:TimeZone` (по умолчанию `Europe/Minsk`). Джоба с `Enabled=false` не объявляется вовсе. Так интеграционные тесты выключают импорт курсов.

Как Wolverine (с 6.61) запускает расписание, зависит от частоты: расписание с шагом меньше 15 минут (`informing-letters`) крутит свой агент-таймер, он шлёт тик сразу, без строки в хранилище сообщений и без опроса запланированных; редкие (раз в час и реже) заранее кладут следующий запуск в хранилище как запланированное сообщение. Поэтому в `IRecurringScheduleControl.QueryAsync` и в таблице расписаний видны только редкие, а пауза и ручной запуск из CritterWatch работают для обоих.

Расписание общее для всех компаний: его тик (`RecurringJobTick`) отправляет сообщение джобы каждой работающей компании отдельно, с компанией в конверте. Компания в подготовке, приостановленная или отключённая сообщения не получает. Джоба платной функции объявляется с ней (`AddRecurringJob<RunInformingJob>("informing-letters", cron, Features.Informing)`) и идёт только компаниям, в тарифе которых эта функция есть (`docs/multitenancy.md`).

Перестройка индекса договоров при старте (`ContractIndexRebuild`) не джоба: это одноразовый шаг старта без расписания.

## Как это работает

```
AddXModule ── AddRecurringJob<RunLedgerJob>("billing-ledger", cron) ──► Program.cs: UseLeaseCoreJobs
      агент расписаний Wolverine (один на кластер) ── следующий запуск ──► inbox PostgreSQL (Scheduled)
      в срок ──► локальная очередь job-billing-ledger (durable, последовательная) ──► RunLedgerJobHandler
      ──► ReconcileAccount × N (каскадом, очередь billing с durable inbox) ──► ReconcileAccountHandler: один счёт, одна транзакция
```

- Джоба только находит работу. `RunLedgerJobHandler` возвращает по сообщению `ReconcileAccount` на каждый счёт, который не доведён до сегодня, и каждый счёт доводится своим сообщением в своей транзакции: ошибка одного счёта уходит в dead letters только с ним, а его повтор видно в CritterWatch.
- Агент расписаний работает на одном узле кластера, его выбирает лидер Wolverine. Два экземпляра API не запустят одну джобу дважды, а у `BackgroundService` запускались оба.
- Каждый запуск ставится в inbox PostgreSQL как отложенное сообщение и переживает перезапуск API. Пропущенные, пока API лежал, запуски не догоняются: выполнится один ближайший, и это нормально, потому что все джобы идемпотентны (доводят состояние до сегодня).
- У каждой джобы своя последовательная очередь `job-<имя>`. Запуск, пришедший, пока идёт предыдущий, ждёт его, а медленная джоба не держит остальные.
- Если обработчик упал, сообщение уходит в dead letters хранилища Wolverine (схема `wolverine`), Wolverine пишет ошибку в лог, а CritterWatch показывает его на экране Dead Letters. Следующий запуск будет по расписанию.
- При старте джобы сами не запускаются, первый запуск будет по расписанию. Раньше счета доводились сразу при старте, теперь в пределах часа.

## Новая джоба

1. В модуле опишите сообщение (`public sealed record RunSomethingJob;`) и обработчик `RunSomethingJobHandler` с методом `Handle(RunSomethingJob, ...)`. Работу лучше держать в отдельном классе с `RunAsync`, тогда тест вызовет его напрямую.
2. В `AddXModule` прочитайте настройки и объявите джобу: `builder.AddRecurringJob<RunSomethingJob>("module-something", options.Cron)`. Имя пишется как `<модуль>-<что>`.
3. Архтест `RecurringJobTests` проверяет, что у сообщения джобы ровно один обработчик в том же модуле, а имя подходит под формат. Сообщение без обработчика Wolverine молча выбросил бы при каждом запуске.

## CritterWatch

[CritterWatch](https://critterwatch.jasperfx.net/) это консоль мониторинга и управления Wolverine от JasperFx. Проект `src/LeaseCore.CritterWatch`, в Aspire ресурс `critterwatch`, ссылка на консоль есть в дашборде.

Что там смотреть:

- **Schedule Explorer**: джобы, cron, пояс, следующий запуск, когда последний раз обработана, кнопки Pause и Trigger now.
- **Dead Letters**: упавшие сообщения, в том числе события Kafka и запуски джоб, с повтором и удалением.
- **Scheduled**: отложенные сообщения в inbox, в том числе следующие запуски джоб.
- **Services**, **Messaging Explorer**, **Durability**: обработчики, очереди, inbox и outbox, узлы и агенты.

Связь API и консоли идёт через две очереди PostgreSQL Wolverine, без брокера: `critterwatch` (телеметрия API → консоль) и `leasecore_api_control` (команды консоли → API). Очереди это таблицы, а Wolverine держит их в базе своего хранилища сообщений, поэтому консоль работает в базе `leasecore`, в своих схемах: `critterwatch` (её хранилище Marten), `critterwatch_wolverine` (её inbox), `critterwatch_queues` (обе очереди). Схемы модулей и `wolverine` API она не трогает.

### Настройка

| Где | Ключ | Что |
|-----|------|-----|
| API | `CritterWatch:Enabled` | слать телеметрию в консоль и принимать её команды. По умолчанию выключено, Aspire включает. В тестах выключено |
| консоль | `ConnectionStrings:critterwatch` | база, в которой работают API и консоль (Aspire передаёт `leasecore`) |
| API и консоль | `JasperFx:LicenseKey` | лицензия JasperFx, см. ниже. В Aspire кладётся в user secrets AppHost, и AppHost передаёт её обоим |

### Лицензия

Пакеты CritterWatch под Business Source License: разработка и тесты бесплатны, для продакшена нужна коммерческая лицензия JasperFx. Без ключа:

- консоль в `Development` работает целиком, в остальных окружениях только на чтение (Free tier);
- **команды в API не выполняются ни в каком окружении**: Trigger now, Pause, повтор и удаление dead letters. Лицензию проверяет сам API, и консоль показывает отказ «Service 'LeaseCore.Api' has no installed CritterWatch license».

Смотреть расписания, историю, ошибки и dead letters можно без лицензии. Чтобы запускать джобы из консоли, положите ключ в user secrets AppHost:

```bash
dotnet user-secrets --project src/LeaseCore.AppHost set JasperFx:LicenseKey "<ключ>"
```

### Доступ

У консоли нет своей авторизации, её эндпоинты открыты всем, кто до неё дотянется. Локально это порт за Aspire. На стенде консоль не публикуется наружу: её закрывают сетью или прокси с входом через Keycloak.

### Версия

CritterWatch 1.2.2: первая стабильная линейка с расписаниями Wolverine (Schedule Explorer, в 1.0 их не было). Пакет требует WolverineFx 6.61 и Marten 9.57, поэтому в решении именно они.
