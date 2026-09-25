# Модуль Parties

Оргструктура, лица, роли, контакты, счета, комплаенс-статус. Требования: ORG-*, PER-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `parties`, свой `PartiesDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Parties.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
