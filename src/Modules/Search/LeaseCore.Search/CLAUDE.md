# Модуль Search

Проекции в Elasticsearch, реестры. Требования: SRC-*, ORG-6 (см. `docs/requirements.md`).

- Своей схемы PostgreSQL нет: модуль читает события других модулей и пишет проекции в Elasticsearch.
- Другие модули видят только `LeaseCore.Search.Contracts`: запросы через Wolverine mediator, события через outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
