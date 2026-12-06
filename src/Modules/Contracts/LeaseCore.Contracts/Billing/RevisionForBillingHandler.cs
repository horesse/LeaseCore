using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Billing;

/// <summary>PAY-1, PAY-6: what Billing opens a contract account with, or replaces its charges with, from a signed revision.</summary>
[NonTransactional]
[SystemHandler("Billing asks from an outbox event, which has no caller: the account follows every contract, whatever unit owns it.")]
[MartenStore(typeof(IContractsStore))]
public static class RevisionForBillingHandler
{
    public static async Task<RevisionForBilling> Handle(GetRevisionForBilling query, IQuerySession session, CancellationToken ct)
    {
        var contract = await session.LoadAsync<Contract>(ModuleEventStore.StreamKey(query.ContractId), ct)
            ?? throw new NotFoundException($"Договор {query.ContractId} не найден.");
        var revision = await session.LoadAsync<Revision>(query.RevisionId, ct);
        if (revision is null || revision.ContractId != query.ContractId)
        {
            throw new NotFoundException($"Редакция {query.RevisionId} договора {contract.Number} не найдена.");
        }

        var snapshot = revision.Snapshot;

        // PRD-1: the commission is a share of the financed amount, set per item by the product (FRM-6); rounded once.
        var financedShare = 1 - snapshot.Terms.AdvancePercent / 100m;
        var commission = Math.Round(
            snapshot.Items.Sum(i => i.Cost * financedShare * (i.Commission.Value ?? 0) / 100m), 2, MidpointRounding.AwayFromZero);

        return new RevisionForBilling(
            contract.Id,
            contract.Number,
            revision.Id,
            revision.Number,
            revision.SignedOn,
            revision.EffectiveFrom,
            contract.ClientId,
            contract.ClientName,
            snapshot.Client.Party.Unp,
            snapshot.Terms.Currency,
            snapshot.Terms.ExchangeRateMarkupPercent,
            snapshot.Terms.AllocationStrategy,
            snapshot.Terms.PenaltyRatePerDay,
            commission,
            revision.Schedule.Lines,
            contract.OwnerUnitId,
            contract.OwnerUnitPath,
            snapshot.Terms.BynSettlement);
    }
}
