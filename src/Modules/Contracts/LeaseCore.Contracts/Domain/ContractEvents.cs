using System.ComponentModel;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Contracts.Domain.Events;

// The events of a contract's stream (docs/marten.md). They are the contract: the register's document (Contract) is
// their left fold, and the revisions, draft versions and printed documents are projected from them. An event is never
// changed or removed once appended; a new shape is a new event type. Who did it and when ride in every event.

/// <summary>CTR-1, CTR-2: the contract was concluded from an approved application under a gapless number.</summary>
[Description("Договор заключён")]
public sealed record Concluded(
    long ContractId,
    string Number,
    long ApplicationId,
    string ApplicationNumber,
    long ProductId,
    long ProductVersionId,
    string ProductName,
    int ProductVersionNumber,
    long ClientId,
    string ClientName,
    string Currency,
    decimal Cost,
    decimal Financed,
    int TermMonths,
    DateOnly SignedOn,
    [property: Sensitive(MaskMode.Full)] ClientComplianceStatus Compliance,
    IReadOnlyList<long> PartnerIds,
    long OwnerUnitId,
    string OwnerUnitPath,
    Actor By,
    DateTimeOffset At);

/// <summary>
/// CTR-1, CTR-3, SCH-6: a revision was signed: the first contract, a supplementary agreement from a draft
/// (<paramref name="DraftId"/>) or the system's rate change. It holds the full snapshot and schedule (SCH-4).
/// </summary>
[Description("Подписана редакция")]
public sealed record RevisionRecorded(
    long RevisionId,
    int Number,
    RevisionKind Kind,
    DateOnly SignedOn,
    DateOnly EffectiveFrom,
    RevisionSnapshot Snapshot,
    PaymentSchedule Schedule,
    string? Basis,
    long? DraftId,
    Actor By,
    DateTimeOffset At);

/// <summary>CTR-7: a step of the lifecycle with its business date.</summary>
[Description("Изменён статус")]
public sealed record StatusMoved(ContractStatus Status, DateOnly On, string? Comment, Actor By, DateTimeOffset At);

/// <summary>PER-6: the client's compliance status as the client's latest decision says.</summary>
[Description("Изменён комплаенс-статус клиента")]
public sealed record ComplianceFollowed([property: Sensitive(MaskMode.Full)] ClientComplianceStatus Status, DateTimeOffset DecidedAt);

/// <summary>CTR-6: the draft of a supplementary agreement was opened from revision <paramref name="BaseRevisionId"/>.</summary>
[Description("Открыт черновик допсоглашения")]
public sealed record DraftOpened(long DraftId, long BaseRevisionId, int Number, RevisionKind Kind, Actor By, DateTimeOffset At);

/// <summary>CTR-6: a version of the draft; <paramref name="RestoredFrom"/> marks a rollback.</summary>
[Description("Сохранена версия черновика")]
public sealed record DraftSaved(long DraftId, int Version, DraftPayload Payload, int? RestoredFrom, Actor By, DateTimeOffset At);

/// <summary>SCH-6: the system signed a revision while the draft was open; the draft's number moved after it.</summary>
[Description("Черновик перенумерован")]
public sealed record DraftRenumbered(long DraftId, int Number);

/// <summary>CTR-6: the draft was deleted; its versions stay in the stream.</summary>
[Description("Черновик удалён")]
public sealed record DraftDiscarded(long DraftId, Actor By, DateTimeOffset At);

/// <summary>DOC-3: a document was printed from a revision and kept in the file storage.</summary>
[Description("Напечатан документ")]
public sealed record DocumentPrinted(
    long DocumentId,
    long RevisionId,
    int RevisionNumber,
    DocumentType Type,
    long TemplateId,
    string TemplateName,
    bool ForPartner,
    bool Masked,
    string FileName,
    long Size,
    string StorageKey,
    Actor By,
    DateTimeOffset At);

[Description("Завершён срок хранения печатных копий")]
public sealed record PrintedDocumentsExpired(IReadOnlyList<long> DocumentIds);

/// <summary>ORG-11: the owner unit moved in the tree; the contract stays with it under its new path.</summary>
[Description("Подразделение перенесено")]
public sealed record OwnerMoved(string OwnerUnitPath, DateTimeOffset At);
