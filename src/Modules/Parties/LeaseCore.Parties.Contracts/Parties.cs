namespace LeaseCore.Parties.Contracts;

/// <summary>Subtype of a party (PER-1), as other modules see it.</summary>
public enum PartyType
{
    Individual = 1,
    Entrepreneur = 2,
    Organization = 3,
}

/// <summary>
/// Query (Wolverine mediator): short cards of parties by id, as <paramref name="ViewerUnitPath"/> sees them (ORG-4).
/// A handler runs in a scope of its own, so the caller passes its org-unit path; unknown and invisible parties are
/// left out of the answer.
/// </summary>
public sealed record GetPartySummaries(IReadOnlyList<long> Ids, long ViewerUnitId, string ViewerUnitPath);

public sealed record PartySummaries(IReadOnlyList<PartySummary> Parties);

/// <param name="IsClient">Has the client role (PER-2).</param>
/// <param name="IsSupplier">Has the partner role of subtype supplier.</param>
/// <param name="IsAgent">Has the partner role of subtype agent.</param>
public sealed record PartySummary(long Id, PartyType Type, string DisplayName, string? Unp, bool IsClient, bool IsSupplier, bool IsAgent);
