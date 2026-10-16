using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Handlers;

/// <summary>Design P3: contracts per partner for the partners register, with the caller's visibility (ORG-4).</summary>
[NonTransactional]
[MartenStore(typeof(IContractsStore))]
public static class PartnerContractCountsHandler
{
    public static async Task<PartnerContractCounts> Handle(GetPartnerContractCounts query, IQuerySession session, UnitScope scope, CancellationToken ct)
    {
        scope.Set(query.Viewer);
        var wanted = query.PartnerIds.ToHashSet();
        var partners = await session.Query<Contract>().VisibleTo(scope).Select(c => c.PartnerIds).ToListAsync(ct);
        return new PartnerContractCounts(partners
            .SelectMany(ids => ids.Distinct())
            .Where(wanted.Contains)
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count()));
    }
}
