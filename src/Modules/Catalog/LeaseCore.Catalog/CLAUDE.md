# Модуль Catalog

Характеристики, виды имущества, версии схем. Требования: CHR-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `catalog`, свой `CatalogDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Catalog.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
