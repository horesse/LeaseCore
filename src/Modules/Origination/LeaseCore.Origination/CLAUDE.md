# Модуль Origination

Заявления. Требования: APP-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `origination`, свой `OriginationDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Origination.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
