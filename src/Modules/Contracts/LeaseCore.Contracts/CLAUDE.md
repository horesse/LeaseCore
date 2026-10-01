# Модуль Contracts

Договоры, редакции, версии черновиков, графики, печать. Требования: CTR-*, SCH-*, DOC-* (см. `docs/requirements.md`).

- Схема PostgreSQL: `contracts`, своё хранилище событий Marten `IContractsStore` (`docs/marten.md`): поток на договор, снимок `Contract` inline; `Revision`, `DraftVersion`, `PrintedDocument` проецирует `ContractPartsProjection` в той же транзакции. EF здесь нет.
- Состояние меняют только события (`Domain/ContractEvents.cs`): решатели возвращают события, `Apply` их сворачивают. Событие не правим и не удаляем после записи, новая форма = новый тип события с `[Description]` для журнала (CMN-3).
- Номера договоров без пропусков (CTR-2) выдаёт таблица `contracts.contract_number_counters` в транзакции заключения.
- Другие модули видят только `LeaseCore.Contracts.Contracts`: запросы через Wolverine mediator, события через каскадные сообщения и outbox.
- Этот проект не ссылается на реализации других модулей, только на их `*.Contracts`. Это проверяет `tests/LeaseCore.ArchitectureTests`.
