using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Domain;

/// <summary>CTR-7 lifecycle: signed → in force (the asset is handed over) → completed / terminated / bought out.</summary>
public enum ContractStatus
{
    Signed = 1,
    Active,
    Completed,
    Terminated,
    BoughtOut,
}

/// <summary>One step of the contract's life: the status, its business date, who recorded it and when.</summary>
/// <param name="On">The business date of the step: signing, handover, completion.</param>
public sealed record ContractStatusChange(ContractStatus Status, DateOnly On, DateTimeOffset At, string? By, string? ByName, string? Comment);

/// <summary>Who does something, from the token.</summary>
public sealed record Actor(string? Subject, string? Name);

/// <summary>
/// A leasing contract (CTR-*). Concluded from an approved application (CTR-1) under a gapless number (CTR-2); its
/// legal content lives in <see cref="Revision"/>s, the first of which is made at conclusion. The contract itself
/// keeps only what lists and the lifecycle need (CTR-7), plus the client's compliance status as a field of its own:
/// it follows the client's decisions (PER-6) and is not a step of the lifecycle. Owned by the unit of the
/// application (ORG-3) and seen by the partners of the application (ORG-8).
/// </summary>
public sealed class Contract : IPartnerVisible
{
    private Contract()
    {
    }

    public long Id { get; private set; }

    /// <summary>CTR-2: «AGRO-2026-000017».</summary>
    public string Number { get; private set; } = null!;

    public long ApplicationId { get; private set; }

    public string ApplicationNumber { get; private set; } = null!;

    public long ProductId { get; private set; }

    public long ProductVersionId { get; private set; }

    /// <summary>Denormalized from the first revision for the register: as it was at conclusion.</summary>
    public string ProductName { get; private set; } = null!;

    public int ProductVersionNumber { get; private set; }

    public long ClientId { get; private set; }

    public string ClientName { get; private set; } = null!;

    public string Currency { get; private set; } = null!;

    /// <summary>Cost of all items in <see cref="Currency"/>.</summary>
    public decimal Cost { get; private set; }

    /// <summary>Cost less the advance.</summary>
    public decimal Financed { get; private set; }

    public int TermMonths { get; private set; }

    /// <summary>The contract date: the signing date of the first revision.</summary>
    public DateOnly SignedOn { get; private set; }

    public ContractStatus Status { get; private set; }

    /// <summary>CTR-7: the asset was handed over and the contract came into force.</summary>
    public DateOnly? ActivatedOn { get; private set; }

    /// <summary>CTR-7: completed, terminated or bought out on this date.</summary>
    public DateOnly? ClosedOn { get; private set; }

    /// <summary>CTR-7, PER-6: the client's compliance status, kept up to date by <see cref="ClientComplianceChanged"/>.</summary>
    [Sensitive(MaskMode.Full)]
    public ClientComplianceStatus Compliance { get; private set; }

    public DateTimeOffset ComplianceChangedAt { get; private set; }

    /// <summary>Grows with every change; the client may send it back as <c>If-Match</c>.</summary>
    public int Version { get; private set; }

    public List<ContractStatusChange> History { get; private set; } = [];

    public DateTimeOffset ConcludedAt { get; private set; }

    public string? ConcludedBy { get; private set; }

    public string? ConcludedByName { get; private set; }

    /// <summary>ORG-8: the partners of the application (suppliers, agents), fixed at conclusion.</summary>
    public long[] PartnerIds { get; private set; } = [];

    public long OwnerUnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public bool IsClosed => Status is ContractStatus.Completed or ContractStatus.Terminated or ContractStatus.BoughtOut;

    /// <summary>CTR-1: a signed contract from an application; its first revision is added next to it.</summary>
    public static Contract Conclude(
        string number, RevisionSnapshot snapshot, DateOnly signedOn, long ownerUnitId, LTree ownerUnitPath, IReadOnlyList<long> partnerIds, Actor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new Contract
        {
            Number = number,
            ApplicationId = snapshot.Application.Id,
            ApplicationNumber = snapshot.Application.Number,
            ProductId = snapshot.Product.Id,
            ProductVersionId = snapshot.Product.VersionId,
            ProductName = snapshot.Product.Name,
            ProductVersionNumber = snapshot.Product.VersionNumber,
            ClientId = snapshot.Client.Party.Id,
            ClientName = snapshot.Client.Party.DisplayName,
            Currency = snapshot.Terms.Currency,
            Cost = snapshot.Items.Sum(i => i.Cost),
            Financed = snapshot.Financed,
            TermMonths = snapshot.Terms.TermMonths,
            SignedOn = signedOn,
            Status = ContractStatus.Signed,
            Compliance = snapshot.Client.Party.Compliance,
            ComplianceChangedAt = now,
            Version = 1,
            History = [new ContractStatusChange(ContractStatus.Signed, signedOn, now, actor.Subject, actor.Name, $"Заявление {snapshot.Application.Number}")],
            ConcludedAt = now,
            ConcludedBy = actor.Subject,
            ConcludedByName = actor.Name,
            PartnerIds = partnerIds.Distinct().Order().ToArray(),
            OwnerUnitId = ownerUnitId,
            OwnerUnitPath = ownerUnitPath,
        };
    }

    /// <summary>The optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != Version)
        {
            throw new ConflictException($"Договор {Number} уже изменили (версия {Version}, у вас {expected}). Обновите страницу.");
        }
    }

    /// <summary>CTR-7: the asset is handed over to the client; the contract is in force from <paramref name="on"/>.</summary>
    public void Activate(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today)
    {
        EnsureDate(on, today);
        Move(ContractStatus.Active, [ContractStatus.Signed], on, comment, actor, now);
        ActivatedOn = on;
    }

    /// <summary>CTR-7: every payment is made and the asset stays with the client under the contract.</summary>
    public void Complete(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today) =>
        Close(ContractStatus.Completed, [ContractStatus.Active], on, comment, actor, now, today);

    /// <summary>CTR-7: the client bought the asset out.</summary>
    public void BuyOut(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today) =>
        Close(ContractStatus.BoughtOut, [ContractStatus.Active], on, comment, actor, now, today);

    /// <summary>CTR-7: the contract is terminated before its end, with a reason.</summary>
    public void Terminate(DateOnly on, string? reason, Actor actor, DateTimeOffset now, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите причину расторжения.");
        }

        Close(ContractStatus.Terminated, [ContractStatus.Signed, ContractStatus.Active], on, reason, actor, now, today);
    }

    /// <summary>
    /// CTR-3: a supplementary agreement was signed. The register fields follow its snapshot (the client's name, the
    /// term) and a new agent joins the partners who see the contract (ORG-8); a termination also terminates the contract on its
    /// effective date (CTR-7) with the ground as the reason.
    /// </summary>
    public void Follow(Revision revision, Actor actor, DateTimeOffset now, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var snapshot = revision.Snapshot;
        ClientName = snapshot.Client.Party.DisplayName;
        TermMonths = snapshot.Terms.TermMonths;
        PartnerIds = PartnerIds
            .Concat(snapshot.Participants.Where(p => p.Role == "Agent").Select(p => p.Card.Party.Id))
            .Distinct()
            .Order()
            .ToArray();
        if (revision.Kind == RevisionKind.Termination)
        {
            Terminate(revision.EffectiveFrom, $"Допсоглашение (редакция {revision.Number}): {revision.Basis}", actor, now, today);
        }
        else
        {
            Version++;
        }
    }

    /// <summary>PER-6: the client's compliance status changed; an older decision never overwrites a newer one.</summary>
    public bool FollowCompliance(ClientComplianceStatus status, DateTimeOffset decidedAt)
    {
        if (decidedAt < ComplianceChangedAt)
        {
            return false;
        }

        Compliance = status;
        ComplianceChangedAt = decidedAt;
        return true;
    }

    public static string Describe(ContractStatus status) => status switch
    {
        ContractStatus.Signed => "подписан",
        ContractStatus.Active => "действует",
        ContractStatus.Completed => "завершён",
        ContractStatus.Terminated => "расторгнут",
        _ => "выкуплен",
    };

    private void Close(ContractStatus to, ContractStatus[] from, DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today)
    {
        EnsureDate(on, today);
        if (ActivatedOn is { } activated && on < activated)
        {
            throw new DomainException($"Дата не может быть раньше передачи предмета ({activated:dd.MM.yyyy}).");
        }

        Move(to, from, on, comment, actor, now);
        ClosedOn = on;
    }

    private void EnsureDate(DateOnly on, DateOnly today)
    {
        if (on < SignedOn)
        {
            throw new DomainException($"Дата не может быть раньше подписания договора ({SignedOn:dd.MM.yyyy}).");
        }

        if (on > today)
        {
            throw new DomainException("Дата не может быть в будущем.");
        }
    }

    private void Move(ContractStatus to, ContractStatus[] from, DateOnly on, string? comment, Actor actor, DateTimeOffset now)
    {
        if (!from.Contains(Status))
        {
            throw new ConflictException($"Договор в статусе «{Describe(Status)}» нельзя перевести в статус «{Describe(to)}».");
        }

        Status = to;
        History = [.. History, new ContractStatusChange(to, on, now, actor.Subject, actor.Name, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim())];
        Version++;
    }
}
