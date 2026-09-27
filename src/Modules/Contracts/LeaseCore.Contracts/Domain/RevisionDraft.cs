using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Domain;

public enum DraftStatus
{
    Open = 1,
    Signed,
    Discarded,
}

/// <summary>
/// CTR-6: what a draft version holds: the dates of the future revision (CTR-4), its ground, and the full snapshot and
/// schedule it would be signed with. Revisions are full snapshots, so is every version.
/// </summary>
/// <param name="SignedOn">The date on the paper.</param>
/// <param name="EffectiveFrom">The date the revision applies from; may be in the past.</param>
/// <param name="Schedule">SCH-4: the lines before <paramref name="EffectiveFrom"/> are the previous revision's.</param>
public sealed record DraftPayload(DateOnly SignedOn, DateOnly EffectiveFrom, string? Basis, RevisionSnapshot Snapshot, PaymentSchedule Schedule);

/// <summary>
/// CTR-3, CTR-6: the draft of a supplementary agreement. It is made from the revision in force (<see cref="BaseRevisionId"/>)
/// and has a kind that decides what may change. Every save is a version (<see cref="RevisionDraftVersion"/>); a
/// rollback saves an old version's payload as a new one. A contract has at most one open draft. Signing turns the
/// latest version into revision <see cref="Number"/>; a signed or discarded draft keeps its versions.
/// </summary>
public sealed class RevisionDraft : IAuditedPart
{
    Type IAuditedPart.AuditRootType => typeof(Contract);

    long IAuditedPart.AuditRootId => ContractId;

    private RevisionDraft()
    {
    }

    public long Id { get; private set; }

    public long ContractId { get; private set; }

    /// <summary>The revision the draft was made from; the diff and the inherited schedule lines are against it.</summary>
    public long BaseRevisionId { get; private set; }

    /// <summary>The number the revision will get.</summary>
    public int Number { get; private set; }

    public RevisionKind Kind { get; private set; }

    public DraftStatus Status { get; private set; }

    /// <summary>The number of the latest version; the optimistic lock (<c>If-Match</c>).</summary>
    public int LastVersion { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public string? CreatedByName { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>The revision signed from the draft.</summary>
    public long? RevisionId { get; private set; }

    public static RevisionDraft Open(Contract contract, Revision @base, RevisionKind kind, int number, Actor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(@base);
        if (kind is RevisionKind.Initial or RevisionKind.RateChange || !Enum.IsDefined(kind))
        {
            throw new DomainException("Выберите вид допсоглашения.");
        }

        if (contract.IsClosed)
        {
            throw new ConflictException($"Договор {contract.Number} {Contract.Describe(contract.Status)}: допсоглашения к нему не оформляются.");
        }

        return new RevisionDraft
        {
            ContractId = contract.Id,
            BaseRevisionId = @base.Id,
            Number = number,
            Kind = kind,
            Status = DraftStatus.Open,
            CreatedAt = now,
            CreatedBy = actor.Subject,
            CreatedByName = actor.Name,
        };
    }

    /// <summary>The optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != LastVersion)
        {
            throw new ConflictException($"Черновик уже сохранили (версия {LastVersion}, у вас {expected}). Обновите страницу.");
        }
    }

    /// <summary>CTR-6: every save is a version; <paramref name="restoredFrom"/> marks a rollback.</summary>
    public RevisionDraftVersion Save(DraftPayload payload, Actor actor, DateTimeOffset now, int? restoredFrom = null)
    {
        EnsureOpen();
        LastVersion++;
        return new RevisionDraftVersion(Id, LastVersion, payload, restoredFrom, actor, now);
    }

    public void Signed(long revisionId, DateTimeOffset now)
    {
        EnsureOpen();
        Status = DraftStatus.Signed;
        RevisionId = revisionId;
        ClosedAt = now;
    }

    /// <summary>SCH-6: the system signed a revision while the draft was open; the draft's number moves after it.</summary>
    public void Renumber(int number)
    {
        EnsureOpen();
        Number = number;
    }

    public void Discard(DateTimeOffset now)
    {
        EnsureOpen();
        Status = DraftStatus.Discarded;
        ClosedAt = now;
    }

    private void EnsureOpen()
    {
        if (Status != DraftStatus.Open)
        {
            throw new ConflictException("Черновик уже подписан или удалён.");
        }
    }
}

/// <summary>CTR-6: one saved state of a draft (<c>revision_draft_versions</c>). Never changes.</summary>
[NotAudited("A version log itself; saving one changes its draft, which is audited.")]
public sealed class RevisionDraftVersion
{
    private RevisionDraftVersion()
    {
    }

    internal RevisionDraftVersion(long draftId, int number, DraftPayload payload, int? restoredFrom, Actor actor, DateTimeOffset now)
    {
        DraftId = draftId;
        Number = number;
        Payload = payload;
        RestoredFrom = restoredFrom;
        CreatedAt = now;
        CreatedBy = actor.Subject;
        CreatedByName = actor.Name;
    }

    public long Id { get; private set; }

    public long DraftId { get; private set; }

    /// <summary>1, 2, … within the draft.</summary>
    public int Number { get; private set; }

    public DraftPayload Payload { get; private set; } = null!;

    /// <summary>The version this one rolled back to.</summary>
    public int? RestoredFrom { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CreatedBy { get; private set; }

    public string? CreatedByName { get; private set; }
}
