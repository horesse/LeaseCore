using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Origination.Domain;

/// <summary>APP-5 statuses: draft → under review → approved / rejected → contract concluded; withdrawn by the client.</summary>
public enum ApplicationStatus
{
    Draft = 1,
    UnderReview,
    Approved,
    Rejected,
    Contracted,
    Withdrawn,
}

/// <summary>One step of the application's life: who moved it to which status and why.</summary>
public sealed record StatusChange(ApplicationStatus Status, DateTimeOffset At, string? By, string? ByName, string? Comment);

/// <summary>Who does something, from the token.</summary>
public sealed record Actor(string? Subject, string? Name);

/// <summary>
/// A leasing application (APP-*). Bound to the product version in force on the day it was created (APP-1); the
/// version never changes by itself. The document is saved whole with an optimistic lock on <see cref="Version"/>
/// (APP-3) and is editable only as a draft. Owned by the org unit of its author (ORG-3); the partners taking part in
/// it see it too (ORG-8): the suppliers of its items, its agents and the agent who created it.
/// </summary>
public sealed class Application : IPartnerVisible
{
    private Application()
    {
    }

    public long Id { get; private set; }

    /// <summary>«З-2026-000231».</summary>
    public string Number { get; private set; } = null!;

    /// <summary>The application date: the product version and dictionary values are taken on it.</summary>
    public DateOnly Date { get; private set; }

    public ApplicationStatus Status { get; private set; }

    /// <summary>APP-3: grows with every change; the client sends it back as <c>If-Match</c>.</summary>
    public int Version { get; private set; }

    public long ProductId { get; private set; }

    public string ProductName { get; private set; } = null!;

    public long ProductVersionId { get; private set; }

    public int ProductVersionNumber { get; private set; }

    public ApplicationDocument Document { get; private set; } = ApplicationDocument.Empty;

    /// <summary>Denormalized from the document for the register: the client's name when it was last saved.</summary>
    public long? ClientId { get; private set; }

    public string? ClientName { get; private set; }

    public decimal? TotalCost { get; private set; }

    public string? Currency { get; private set; }

    public List<StatusChange> History { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public string? CreatedByName { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>ORG-8: the agent (partner party) who created the application; it goes to the agent's unit.</summary>
    public long? CreatedByPartnerId { get; private set; }

    /// <summary>ORG-8: suppliers, agents and <see cref="CreatedByPartnerId"/>, recomputed on every save.</summary>
    public long[] PartnerIds { get; private set; } = [];

    public long OwnerUnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public static Application Create(
        string number, long productId, string productName, long productVersionId, int productVersionNumber,
        DateOnly date, long ownerUnitId, LTree ownerUnitPath, Actor author, DateTimeOffset now, long? partnerId = null) => new()
    {
        CreatedByPartnerId = partnerId,
        PartnerIds = partnerId is { } id ? [id] : [],
        Number = number,
        Date = date,
        Status = ApplicationStatus.Draft,
        Version = 1,
        ProductId = productId,
        ProductName = productName,
        ProductVersionId = productVersionId,
        ProductVersionNumber = productVersionNumber,
        CreatedAt = now,
        CreatedBy = author.Subject,
        CreatedByName = author.Name,
        UpdatedAt = now,
        OwnerUnitId = ownerUnitId,
        OwnerUnitPath = ownerUnitPath,
        History = [new StatusChange(ApplicationStatus.Draft, now, author.Subject, author.Name, null)],
    };

    public bool IsEditable => Status == ApplicationStatus.Draft;

    /// <summary>APP-3: the optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != Version)
        {
            throw new ConflictException(
                $"Заявление {Number} уже изменили (версия {Version}, у вас {expected}). Обновите страницу: ваши правки не сохранены.");
        }
    }

    /// <summary>APP-3, APP-4: saves the whole document of a draft; an incomplete one is fine.</summary>
    public void Save(ApplicationDocument document, string? clientName, DateTimeOffset now)
    {
        if (!IsEditable)
        {
            throw new ConflictException($"Заявление в статусе «{Describe(Status)}» не редактируется.");
        }

        Document = document;
        ClientId = document.Client?.PartyId;
        ClientName = ClientId is null ? null : clientName;
        TotalCost = document.TotalCost;
        Currency = document.Terms?.Currency;
        PartnerIds = document.ItemList.Select(i => i.SupplierId)
            .Concat(document.ParticipantList.Where(p => p.Role == ParticipantRole.Agent).Select(p => p.PartyId))
            .Append(CreatedByPartnerId)
            .OfType<long>()
            .Distinct()
            .Order()
            .ToArray();
        Touch(now);
    }

    /// <summary>APP-5: draft → under review. The full check (APP-4) runs before this call.</summary>
    public void Submit(Actor actor, DateTimeOffset now) => Move(ApplicationStatus.UnderReview, [ApplicationStatus.Draft], actor, null, now);

    public void Approve(Actor actor, string? comment, DateTimeOffset now) =>
        Move(ApplicationStatus.Approved, [ApplicationStatus.UnderReview], actor, comment, now);

    public void Reject(Actor actor, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите причину отказа.");
        }

        Move(ApplicationStatus.Rejected, [ApplicationStatus.UnderReview], actor, reason.Trim(), now);
    }

    /// <summary>APP-5: the client withdraws the application before a contract is concluded.</summary>
    public void Withdraw(Actor actor, string? reason, DateTimeOffset now) => Move(
        ApplicationStatus.Withdrawn, [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved], actor, reason, now);

    /// <summary>APP-5, CTR-1: a contract was concluded from the approved application.</summary>
    public void MarkContracted(Actor actor, string? comment, DateTimeOffset now) =>
        Move(ApplicationStatus.Contracted, [ApplicationStatus.Approved], actor, comment, now);

    public static string Describe(ApplicationStatus status) => status switch
    {
        ApplicationStatus.Draft => "черновик",
        ApplicationStatus.UnderReview => "на рассмотрении",
        ApplicationStatus.Approved => "одобрено",
        ApplicationStatus.Rejected => "отклонено",
        ApplicationStatus.Contracted => "договор заключён",
        _ => "отозвано клиентом",
    };

    private void Move(ApplicationStatus to, ApplicationStatus[] from, Actor actor, string? comment, DateTimeOffset now)
    {
        if (!from.Contains(Status))
        {
            throw new ConflictException($"Заявление в статусе «{Describe(Status)}» нельзя перевести в статус «{Describe(to)}».");
        }

        Status = to;
        History = [.. History, new StatusChange(to, now, actor.Subject, actor.Name, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim())];
        Touch(now);
    }

    private void Touch(DateTimeOffset now)
    {
        Version++;
        UpdatedAt = now;
    }
}
