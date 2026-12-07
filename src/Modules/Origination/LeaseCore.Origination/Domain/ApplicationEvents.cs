using System.ComponentModel;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Origination.Credit;

namespace LeaseCore.Origination.Domain.Events;

// The events of an application's stream (docs/marten.md). They are the application: the document of the register
// and the card (Application) is their left fold. An event is never changed or removed once appended; a new shape is a
// new event type, and old events keep loading. Who did it and when ride in every event, so the history needs no
// separate journal.

/// <summary>APP-1: the application was created on the product version in force on <paramref name="Date"/>.</summary>
[Description("Заявление создано")]
public sealed record Opened(
    long ApplicationId,
    string Number,
    DateOnly Date,
    long ProductId,
    string ProductName,
    long ProductVersionId,
    int ProductVersionNumber,
    long OwnerUnitId,
    string OwnerUnitPath,
    long? CreatedByPartnerId,
    Actor By,
    DateTimeOffset At);

/// <summary>APP-3: the whole document of a draft was saved; <paramref name="ClientName"/> is the client's name at the time, for the register.</summary>
[Description("Заявление сохранено")]
public sealed record DocumentSaved(ApplicationDocument Document, string? ClientName, Actor By, DateTimeOffset At);

/// <summary>CMN-2: a file was uploaded to the application. The document links it on its next save.</summary>
[Description("Файл загружен")]
public sealed record FileAttached(long FileId, string Name, FileKind Kind, long Size, bool Internal, string StorageKey, Actor By, DateTimeOffset At);

/// <summary>CMN-2: a save no longer links these uploads; their objects are deleted from the storage.</summary>
[Description("Файлы удалены")]
public sealed record FilesRemoved(IReadOnlyList<long> FileIds, Actor By, DateTimeOffset At);

/// <summary>APP-5: draft → under review.</summary>
[Description("Передано на рассмотрение")]
public sealed record SentToReview(Actor By, DateTimeOffset At, CreditRoute? CreditRoute = null, IReadOnlyList<LeaseItem>? ValuedItems = null);

/// <summary>APP-5: under review → approved.</summary>
[Description("Одобрено")]
public sealed record Approved(string? Comment, Actor By, DateTimeOffset At);

/// <summary>APP-5: under review → rejected; <paramref name="Automatic"/> when the deal's rules rejected it (DEAL-2).</summary>
[Description("Отклонено")]
public sealed record Rejected(string Reason, Actor By, DateTimeOffset At, bool Automatic = false);

/// <summary>APP-5: the client withdrew it; <paramref name="Automatic"/> when the deal closed an abandoned draft (DEAL-2).</summary>
[Description("Отозвано")]
public sealed record Withdrawn(string? Reason, Actor By, DateTimeOffset At, bool Automatic = false);

/// <summary>DEAL-3: approved, but no contract was concluded in time.</summary>
[Description("Истёк срок одобрения")]
public sealed record Expired(string Reason, DateTimeOffset At);

/// <summary>APP-5, CTR-1: a contract was concluded from the application.</summary>
[Description("Заключён договор")]
public sealed record Contracted(long ContractId, string ContractNumber, Actor By, DateTimeOffset At);

[Description("Заключены договоры")]
public sealed record ContractBatchRegistered(IReadOnlyList<ConcludedContractRef> Contracts, Actor By, DateTimeOffset At);

/// <summary>ORG-11: the owner unit moved in the tree; the application stays with it under its new path.</summary>
[Description("Подразделение перенесено")]
public sealed record OwnerMoved(string OwnerUnitPath, DateTimeOffset At);
