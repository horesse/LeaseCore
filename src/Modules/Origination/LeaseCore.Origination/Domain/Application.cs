using System.Text.Json.Serialization;
using JasperFx;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Domain.Events;
using LeaseCore.Origination.Credit;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Origination.Domain;

/// <summary>APP-5 statuses: draft → under review → approved / rejected → contract concluded; withdrawn by the client; expired (DEAL-3).</summary>
public enum ApplicationStatus
{
    Draft = 1,
    UnderReview,
    Approved,
    Rejected,
    Contracted,
    Withdrawn,
    Expired,
}

/// <summary>One step of the application's life: who moved it to which status and why.</summary>
/// <param name="Automatic">The deal's rules made the step (DEAL-2, DEAL-3), not a person.</param>
public sealed record StatusChange(ApplicationStatus Status, DateTimeOffset At, string? By, string? ByName, string? Comment, bool Automatic = false);

/// <summary>Who does something, from the token; <see cref="System"/> for the deal's own steps.</summary>
public sealed record Actor(string? Subject, string? Name)
{
    public static readonly Actor System = new(null, "Система");
}

/// <summary>
/// A leasing application (APP-*), an event-sourced aggregate (docs/marten.md): the stream of its events
/// (<see cref="Events"/>) is the truth, and this is their fold, kept as an inline snapshot that the register and the card
/// read. Bound to the product version in force on the day it was created (APP-1). The document is saved whole with an
/// optimistic lock on <see cref="DocumentVersion"/> (APP-3) and is editable only as a draft. Owned by the org unit of its
/// author (ORG-3); the partners taking part in it see it too (ORG-8).
/// <para>
/// The methods that change it (<see cref="Save"/>, <see cref="Submit"/>…) are deciders: they check the rules and return
/// the event, they never mutate; <c>Apply</c> evolves the state by an event. Marten calls the <c>Create</c> and
/// <c>Apply</c> methods when it folds the stream.
/// </para>
/// </summary>
[VisibleWith(Permissions.ApplicationRead)]
public sealed class Application : IAuditedStream
{
    /// <summary>The stream key: <see cref="Id"/> as a string.</summary>
    [Identity]
    public string StreamKey { get; set; } = null!;

    /// <summary>Marten's version of the stream: the number of events. Not the lock of the form (<see cref="DocumentVersion"/>).</summary>
    public long Version { get; set; }

    public long Id { get; set; }

    /// <summary>«З-2026-000231».</summary>
    public string Number { get; set; } = null!;

    /// <summary>The application date: the product version and dictionary values are taken on it.</summary>
    public DateOnly Date { get; set; }

    public ApplicationStatus Status { get; set; }

    /// <summary>APP-3: grows with every change of the document or the status; the client sends it back as <c>If-Match</c>.</summary>
    public int DocumentVersion { get; set; }

    public long ProductId { get; set; }

    public string ProductName { get; set; } = null!;

    public long ProductVersionId { get; set; }

    public int ProductVersionNumber { get; set; }

    public ApplicationDocument Document { get; set; } = ApplicationDocument.Empty;

    /// <summary>Denormalized from the document for the register: the client's name when it was last saved.</summary>
    public long? ClientId { get; set; }

    public string? ClientName { get; set; }

    public decimal? TotalCost { get; set; }

    public string? Currency { get; set; }

    public CreditReview Credit { get; set; } = new();

    public List<StatusChange> History { get; set; } = [];

    /// <summary>CMN-2: the uploads of the application; the document links the ones that are part of it.</summary>
    public List<ApplicationFile> Files { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public string? CreatedByName { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>ORG-8: the agent (partner party) who created the application; it goes to the agent's unit.</summary>
    public long? CreatedByPartnerId { get; set; }

    /// <summary>ORG-8: suppliers, agents and <see cref="CreatedByPartnerId"/>, recomputed on every save.</summary>
    public long[] PartnerIds { get; set; } = [];

    public long OwnerUnitId { get; set; }

    public string OwnerUnitPath { get; set; } = null!;

    public string[] Audience { get; set; } = [];

    /// <summary>CTR-1: the contract concluded from the application.</summary>
    public long? ContractId { get; set; }

    public string? ContractNumber { get; set; }

    [JsonIgnore]
    public bool IsEditable => Status == ApplicationStatus.Draft;

    /// <summary>ORG-21: who prepared the application: its creator and whoever sent it to review.</summary>
    [JsonIgnore]
    public IEnumerable<string?> Authors =>
        History.Where(h => h.Status == ApplicationStatus.UnderReview).Select(h => h.By).Prepend(CreatedBy);

    // ---- Deciders: the rules of each step; they return the event and change nothing.

    /// <summary>APP-3: the optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != DocumentVersion)
        {
            throw new ConflictException(
                $"Заявление {Number} уже изменили (версия {DocumentVersion}, у вас {expected}). Обновите страницу: ваши правки не сохранены.");
        }
    }

    /// <summary>APP-3, APP-4: saves the whole document of a draft; an incomplete one is fine.</summary>
    public DocumentSaved Save(ApplicationDocument document, string? clientName, Actor actor, DateTimeOffset now)
    {
        EnsureEditable();
        return new DocumentSaved(document, document.Client?.PartyId is null ? null : clientName, actor, now);
    }

    /// <summary>CMN-2: one more upload, within the limits per application.</summary>
    public FileAttached Attach(long fileId, string name, Infrastructure.Files.FileKind kind, long size, bool isInternal, Actor actor, DateTimeOffset now)
    {
        EnsureEditable();
        ApplicationFile.EnsureWithinLimits(Files, size);
        return new FileAttached(fileId, name.Length > 255 ? name[..255] : name, kind, size, isInternal, ApplicationFile.StorageKeyFor(Id), actor, now);
    }

    /// <summary>APP-5: draft → under review. The full check (APP-4) runs before this call.</summary>
    public SentToReview Submit(Actor actor, DateTimeOffset now)
    {
        if (!IsEditable)
        {
            throw new ConflictException($"Заявление уже в статусе «{Describe(Status)}».");
        }

        return new SentToReview(actor, now);
    }

    public Approved Approve(Actor actor, string? comment, DateTimeOffset now)
    {
        EnsureIn(ApplicationStatus.Approved, ApplicationStatus.UnderReview);
        return new Approved(Trim(comment), actor, now);
    }

    public Rejected Reject(Actor actor, string? reason, DateTimeOffset now, bool automatic = false)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите причину отказа.");
        }

        EnsureIn(ApplicationStatus.Rejected, ApplicationStatus.UnderReview);
        return new Rejected(reason.Trim(), actor, now, automatic);
    }

    /// <summary>APP-5: the client withdraws the application before a contract is concluded.</summary>
    public Withdrawn Withdraw(Actor actor, string? reason, DateTimeOffset now, bool automatic = false)
    {
        EnsureIn(ApplicationStatus.Withdrawn, ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved);
        return new Withdrawn(Trim(reason), actor, now, automatic);
    }

    /// <summary>DEAL-3: the approval lapsed without a contract.</summary>
    public Expired Expire(string reason, DateTimeOffset now)
    {
        EnsureIn(ApplicationStatus.Expired, ApplicationStatus.Approved);
        return new Expired(reason, now);
    }

    /// <summary>APP-5, CTR-1: a contract was concluded from the approved application.</summary>
    public Contracted MarkContracted(long contractId, string contractNumber, Actor actor, DateTimeOffset now)
    {
        EnsureIn(ApplicationStatus.Contracted, ApplicationStatus.Approved);
        return new Contracted(contractId, contractNumber, actor, now);
    }

    public static string Describe(ApplicationStatus status) => status switch
    {
        ApplicationStatus.Draft => "черновик",
        ApplicationStatus.UnderReview => "на рассмотрении",
        ApplicationStatus.Approved => "одобрено",
        ApplicationStatus.Rejected => "отклонено",
        ApplicationStatus.Contracted => "договор заключён",
        ApplicationStatus.Expired => "истёк срок",
        _ => "отозвано клиентом",
    };

    // ---- The fold: how each event changes the state. Marten calls these; so does a command for its answer.

    /// <summary>
    /// The state after <paramref name="events"/>, for a command's answer: a copy, so the instance Marten loaded is never
    /// changed and its inline snapshot folds every event exactly once.
    /// </summary>
    public Application After(params IEnumerable<object> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var next = System.Text.Json.JsonSerializer.Deserialize<Application>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(this))!;
        foreach (var e in events)
        {
            next.Fold(e);
        }

        return next;
    }

    private void Fold(object e)
    {
        switch (e)
        {
            case DocumentSaved x: Apply(x); break;
            case FileAttached x: Apply(x); break;
            case FilesRemoved x: Apply(x); break;
            case SentToReview x: Apply(x); break;
            case Approved x: Apply(x); break;
            case Rejected x: Apply(x); break;
            case Withdrawn x: Apply(x); break;
            case Expired x: Apply(x); break;
            case Contracted x: Apply(x); break;
            case ContractBatchRegistered x: Apply(x); break;
            case OwnerMoved x: Apply(x); break;
            case CreditAssessed x: Apply(x); break;
            case CreditVotingOpened x: Apply(x); break;
            case CreditVoteCast x: Apply(x); break;
            case CreditResolved x: Apply(x); break;
            default: throw new ArgumentException($"{e.GetType().Name} is not an event of an application.", nameof(e));
        }
    }

    public static Application Create(Opened e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var application = new Application
        {
            StreamKey = ModuleEventStore.StreamKey(e.ApplicationId),
            Id = e.ApplicationId,
            Number = e.Number,
            Date = e.Date,
            Status = ApplicationStatus.Draft,
            DocumentVersion = 1,
            ProductId = e.ProductId,
            ProductName = e.ProductName,
            ProductVersionId = e.ProductVersionId,
            ProductVersionNumber = e.ProductVersionNumber,
            CreatedAt = e.At,
            CreatedBy = e.By.Subject,
            CreatedByName = e.By.Name,
            UpdatedAt = e.At,
            CreatedByPartnerId = e.CreatedByPartnerId,
            PartnerIds = e.CreatedByPartnerId is { } id ? [id] : [],
            OwnerUnitId = e.OwnerUnitId,
            OwnerUnitPath = e.OwnerUnitPath,
            History = [new StatusChange(ApplicationStatus.Draft, e.At, e.By.Subject, e.By.Name, null)],
        };
        application.Audience = DocumentVisibility.Keys(application.OwnerUnitPath, application.PartnerIds);
        return application;
    }

    public void Apply(DocumentSaved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var document = e.Document;
        Document = document;
        ClientId = document.Client?.PartyId;
        ClientName = ClientId is null ? null : e.ClientName;
        TotalCost = document.TotalCost;
        Currency = document.Terms?.Currency;
        PartnerIds = document.ItemList.Select(i => i.SupplierId)
            .Concat(document.ParticipantList.Where(p => p.Role == ParticipantRole.Agent).Select(p => p.PartyId))
            .Append(CreatedByPartnerId)
            .OfType<long>()
            .Distinct()
            .Order()
            .ToArray();
        Audience = DocumentVisibility.Keys(OwnerUnitPath, PartnerIds);
        Touch(e.At);
    }

    public void Apply(FileAttached e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Files = [.. Files, new ApplicationFile(e.FileId, e.Name, e.Kind, e.Size, e.Internal, e.StorageKey, e.At, e.By.Subject, e.By.Name)];
    }

    public void Apply(FilesRemoved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Files = Files.Where(f => !e.FileIds.Contains(f.Id)).ToList();
    }

    public void Apply(SentToReview e)
    {
        if (e.ValuedItems is { } items)
        {
            Document = Document with { Items = items };
            TotalCost = Document.TotalCost;
        }
        Credit.Route = e.CreditRoute;
        Move(ApplicationStatus.UnderReview, e.By, null, e.At);
    }

    public void Apply(CreditAssessed e) => Credit.Assessment = e;

    public void Apply(CreditVotingOpened e) => Credit.Voting = e;

    public void Apply(CreditVoteCast e) => Credit.Votes.Add(e);

    public void Apply(CreditResolved e) => Credit.Resolution = e;

    public void Apply(Approved e) => Move(ApplicationStatus.Approved, e.By, e.Comment, e.At);

    public void Apply(Rejected e) => Move(ApplicationStatus.Rejected, e.By, e.Reason, e.At, e.Automatic);

    public void Apply(Withdrawn e) => Move(ApplicationStatus.Withdrawn, e.By, e.Reason, e.At, e.Automatic);

    public void Apply(Expired e) => Move(ApplicationStatus.Expired, Actor.System, e.Reason, e.At, automatic: true);

    public void Apply(Contracted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ContractId = e.ContractId;
        ContractNumber = e.ContractNumber;
        Move(ApplicationStatus.Contracted, e.By, $"Договор {e.ContractNumber}", e.At);
    }

    public void Apply(ContractBatchRegistered e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ContractId = e.Contracts[0].Id;
        ContractNumber = e.Contracts[0].Number;
        Move(ApplicationStatus.Contracted, e.By, $"Заключено договоров: {e.Contracts.Count}", e.At);
    }

    public void Apply(OwnerMoved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        OwnerUnitPath = e.OwnerUnitPath;
        Audience = DocumentVisibility.Keys(OwnerUnitPath, PartnerIds);
    }

    private void EnsureEditable()
    {
        if (!IsEditable)
        {
            throw new ConflictException($"Заявление в статусе «{Describe(Status)}» не редактируется.");
        }
    }

    private void EnsureIn(ApplicationStatus to, params ApplicationStatus[] from)
    {
        if (!from.Contains(Status))
        {
            throw new ConflictException($"Заявление в статусе «{Describe(Status)}» нельзя перевести в статус «{Describe(to)}».");
        }
    }

    private void Move(ApplicationStatus to, Actor by, string? comment, DateTimeOffset at, bool automatic = false)
    {
        Status = to;
        History = [.. History, new StatusChange(to, at, by.Subject, by.Name, Trim(comment), automatic)];
        Touch(at);
    }

    private void Touch(DateTimeOffset at)
    {
        DocumentVersion++;
        UpdatedAt = at;
    }

    private static string? Trim(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
