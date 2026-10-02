using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Domain;

/// <summary>
/// CTR-6: what a draft version holds: the dates of the future revision (CTR-4), its ground, and the full snapshot and
/// schedule it would be signed with. Revisions are full snapshots, so is every version.
/// </summary>
/// <param name="SignedOn">The date on the paper.</param>
/// <param name="EffectiveFrom">The date the revision applies from; may be in the past.</param>
/// <param name="Schedule">SCH-4: the lines before <paramref name="EffectiveFrom"/> are the previous revision's.</param>
public sealed record DraftPayload(DateOnly SignedOn, DateOnly EffectiveFrom, string? Basis, RevisionSnapshot Snapshot, PaymentSchedule Schedule);

/// <summary>CTR-6: one saved version of the open draft, as the contract lists it; its payload is a <see cref="DraftVersion"/>.</summary>
/// <param name="RestoredFrom">The version this one rolled back to.</param>
public sealed record DraftVersionHeader(int Number, DateTimeOffset CreatedAt, string? CreatedByName, int? RestoredFrom);

/// <summary>
/// CTR-3, CTR-6: the open draft of a supplementary agreement, part of the contract's state. It is made from the revision
/// in force (<see cref="BaseRevisionId"/>) and has a kind that decides what may change. Every save is a version; a
/// rollback saves an old version's payload as a new one. A contract has at most one open draft: the stream's version
/// check makes two managers opening one at once get one draft and a 409. Signing turns the latest version into revision
/// <see cref="Number"/>; the versions of a signed or discarded draft stay in the stream.
/// </summary>
public sealed record OpenDraft(
    long DraftId,
    long BaseRevisionId,
    int Number,
    RevisionKind Kind,
    int LastVersion,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    string? CreatedByName,
    IReadOnlyList<DraftVersionHeader> Versions)
{
    /// <summary>The optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != LastVersion)
        {
            throw new ConflictException($"Черновик уже сохранили (версия {LastVersion}, у вас {expected}). Обновите страницу.");
        }
    }

    /// <summary>CTR-6: every save is a version; <paramref name="restoredFrom"/> marks a rollback.</summary>
    public DraftSaved Save(DraftPayload payload, Actor actor, DateTimeOffset now, int? restoredFrom = null) =>
        new(DraftId, LastVersion + 1, payload, restoredFrom, actor, now);

    public DraftVersionHeader? Version(int number) => Versions.SingleOrDefault(v => v.Number == number);
}

/// <summary>
/// CTR-6: the payload of one draft version, a document projected from <see cref="DraftSaved"/> (docs/marten.md): the
/// contract lists the versions, this holds the snapshot and schedule of each.
/// </summary>
public sealed class DraftVersion
{
    /// <summary><c>{draftId}.{number}</c>, see <see cref="Key"/>.</summary>
    public string Id { get; init; } = null!;

    public long ContractId { get; init; }

    public long DraftId { get; init; }

    /// <summary>1, 2, … within the draft.</summary>
    public int Number { get; init; }

    public DraftPayload Payload { get; init; } = null!;

    public int? RestoredFrom { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public string? CreatedBy { get; init; }

    public string? CreatedByName { get; init; }

    public static string Key(long draftId, int number) =>
        $"{draftId.ToString(CultureInfo.InvariantCulture)}.{number.ToString(CultureInfo.InvariantCulture)}";

    public static DraftVersion From(long contractId, DraftSaved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new()
        {
            Id = Key(e.DraftId, e.Version),
            ContractId = contractId,
            DraftId = e.DraftId,
            Number = e.Version,
            Payload = e.Payload,
            RestoredFrom = e.RestoredFrom,
            CreatedAt = e.At,
            CreatedBy = e.By.Subject,
            CreatedByName = e.By.Name,
        };
    }
}
