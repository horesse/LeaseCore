# Модуль Reference

Справочники НСИ, курсы валют, индексы, календарь. Требования: REF-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `reference`, свой `ReferenceDbContext`. Внешние ключи в чужие схемы запрещены.
- Другие модули видят только `LeaseCore.Reference.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
