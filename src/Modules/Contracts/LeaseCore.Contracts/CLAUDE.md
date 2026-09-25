# Модуль Contracts

Договоры, редакции, версии черновиков, графики, печать. Требования: CTR-*, SCH-*, DOC-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `contracts`, свой `ContractsDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Contracts.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
