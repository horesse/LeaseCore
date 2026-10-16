using LeaseCore.SharedKernel.Scoping;

namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// Design P3: the partners register's «Сделок» column, contracts each partner takes part in (ORG-8) as
/// <paramref name="Viewer"/> sees them (ORG-4).
/// </summary>
public sealed record GetPartnerContractCounts(IReadOnlyList<long> PartnerIds, Viewer Viewer);

/// <param name="Contracts">By partner id; a partner without contracts is left out.</param>
public sealed record PartnerContractCounts(IReadOnlyDictionary<long, int> Contracts);
