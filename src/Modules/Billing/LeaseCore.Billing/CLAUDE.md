# Модуль Billing

Начисления, платежи, разнесение, пени, сальдо. Требования: PAY-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `billing`, свой `BillingDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Billing.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
