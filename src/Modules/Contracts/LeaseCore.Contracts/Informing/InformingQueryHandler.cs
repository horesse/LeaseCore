using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Printing;
using LeaseCore.Contracts.Revisions;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Informing;

/// <summary>Informing: what letters to clients say about contracts and the documents they attach.</summary>
[SystemHandler("Letters go out on events and on a schedule, with no caller; Informing scopes its journal by the contract's unit path.")]
public static class InformingQueryHandler
{
    public static async Task<InformingContracts> Handle(GetInformingContracts query, ContractsDbContext db, CancellationToken ct)
    {
        var ids = query.Ids.Distinct().ToList();
        var numbers = query.Numbers?.Select(n => n.Trim()).Distinct().ToList() ?? [];
        var contracts = await db.Contracts.IgnoreQueryFilters().AsNoTracking().Where(c => ids.Contains(c.Id) || numbers.Contains(c.Number)).ToListAsync(ct);
        ids = [.. contracts.Select(c => c.Id)];
        var revisions = (await db.Revisions.AsNoTracking().Where(r => ids.Contains(r.ContractId)).ToListAsync(ct)).ToLookup(r => r.ContractId);
        return new InformingContracts(contracts
            .OrderBy(c => c.Id)
            .Select(c =>
            {
                var latest = RevisionTimeline.Latest([.. revisions[c.Id]]);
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
                    c.OwnerUnitPath.ToString());
            })
            .ToList());
    }

    public static async Task<RenderedContractDocument> Handle(RenderContractDocument query, ContractsDbContext db, ContractPrinting printing, CancellationToken ct)
    {
        var contract = await db.Contracts.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(c => c.Id == query.ContractId, ct)
            ?? throw new NotFoundException($"Договор {query.ContractId} не найден.");
        return await printing.RenderForLetterAsync(contract, query.Type, ct);
    }
}
