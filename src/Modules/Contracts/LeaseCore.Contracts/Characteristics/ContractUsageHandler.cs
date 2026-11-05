using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Characteristics;

/// <summary>
/// Design R2 and R4: how much of the reference data open contracts use: an entry of a dictionary through a
/// characteristic (<see cref="Contract.Characteristics"/>), an index through the rate of an item. Reference shows the
/// count before an entry goes to the archive or an index changes; it is tenant-wide, so row visibility does not apply.
/// </summary>
[NonTransactional]
[SharedKernel.Scoping.SystemHandler("Reference data is tenant-wide: its use is counted over every contract, whatever unit owns it.")]
[MartenStore(typeof(IContractsStore))]
public static class ContractUsageHandler
{
    public static async Task<ContractCount> Handle(CountContractsByCharacteristics query, IQuerySession session, CancellationToken ct)
    {
        var ids = new HashSet<long>();
        foreach (var key in query.Keys.Distinct(StringComparer.Ordinal))
        {
            ids.UnionWith(await Open(session).Where(c => c.Characteristics.Contains(key)).Select(c => c.Id).ToListAsync(ct));
        }

        return new ContractCount(ids.Count);
    }

    public static async Task<RateIndexContracts> Handle(CountContractsByRateIndex query, IQuerySession session, CancellationToken ct)
    {
        var counts = query.Codes.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(c => c, _ => 0, StringComparer.OrdinalIgnoreCase);
        var contracts = await Open(session).ToListAsync(ct);
        if (contracts.Count == 0 || counts.Count == 0)
        {
            return new RateIndexContracts(counts);
        }

        var revisions = await session.LoadManyAsync<Revision>(ct, contracts.Select(c => RevisionTimeline.Latest(c.Revisions).Id));
        foreach (var revision in revisions)
        {
            foreach (var code in counts.Keys.ToList())
            {
                var marker = $"[index.{code.ToLowerInvariant()}]";
                if (revision.Snapshot.Items.Any(i => i.Rate.Expression?.Contains(marker, StringComparison.Ordinal) == true))
                {
                    counts[code]++;
                }
            }
        }

        return new RateIndexContracts(counts);
    }

    private static IQueryable<Contract> Open(IQuerySession session) =>
        session.Query<Contract>().Where(c => c.Status != ContractStatus.Completed && c.Status != ContractStatus.Terminated && c.Status != ContractStatus.BoughtOut);
}
