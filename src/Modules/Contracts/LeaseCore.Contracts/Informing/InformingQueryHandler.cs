using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Printing;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Informing;

/// <summary>Informing: what letters to clients say about contracts and the documents they attach.</summary>
[NonTransactional]
[SystemHandler("Letters go out on events and on a schedule, with no caller; Informing scopes its journal by the contract's unit path.")]
[MartenStore(typeof(IContractsStore))]
public static class InformingQueryHandler
{
    public static async Task<InformingContracts> Handle(GetInformingContracts query, IQuerySession session, CancellationToken ct)
    {
        var ids = query.Ids.Distinct().ToArray();
        var numbers = query.Numbers?.Select(n => n.Trim()).Distinct().ToArray() ?? [];
        var contracts = await session.Query<Contract>().Where(c => ids.Contains(c.Id) || numbers.Contains(c.Number)).ToListAsync(ct);
        var revisions = (await session.LoadManyAsync<Revision>(ct, contracts.Select(c => RevisionTimeline.Latest(c.Revisions).Id))).ToDictionary(r => r.Id);
        return new InformingContracts(contracts
            .OrderBy(c => c.Id)
            .Select(c =>
            {
                var latest = revisions[RevisionTimeline.Latest(c.Revisions).Id];
                return new InformingContract(
                    c.Id,
                    c.Number,
                    c.Status.ToString(),
                    c.SignedOn,
                    c.ProductId,
                    c.ProductName,
                    c.ClientId,
                    c.ClientName,
                    latest.Snapshot.Client.Party.Unp,
                    c.Currency,
                    c.Cost,
                    latest.Schedule.Advance,
                    c.Financed,
                    c.TermMonths,
                    latest.Number,
                    c.ConcludedByName,
                    c.OwnerUnitPath);
            })
            .ToList());
    }

    public static async Task<RenderedContractDocument> Handle(RenderContractDocument query, IQuerySession session, ContractPrinting printing, CancellationToken ct)
    {
        var contract = await session.LoadAsync<Contract>(ModuleEventStore.StreamKey(query.ContractId), ct)
            ?? throw new NotFoundException($"Договор {query.ContractId} не найден.");
        return await printing.RenderForLetterAsync(session, contract, query.Type, ct);
    }
}
