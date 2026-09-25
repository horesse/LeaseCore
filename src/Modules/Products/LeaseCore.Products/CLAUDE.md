# Модуль Products

Продукты, версии, правила и формулы, схема формы, шаблоны. Требования: PRD-*, FRM-*, DOC-1 (см. `docs/requirements.md`).

- Схема PostgreSQL: `products`, свой `ProductsDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Products.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
