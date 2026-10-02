# Модуль Origination

Заявления. Требования: APP-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `origination`, своё хранилище событий Marten `IOriginationStore` (`docs/marten.md`): поток на заявление, снимок `Application` inline. EF здесь нет.
- Состояние меняют только события: решатели (`Submit`, `Approve`…) возвращают события и ничего не меняют, `Apply` их сворачивают. Событие не правим и не удаляем после записи, новая форма = новый тип события с `[Description]` для журнала (CMN-3).
- Другие модули видят только `LeaseCore.Origination.Contracts`: запросы через Wolverine mediator, события через каскадные сообщения и outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
