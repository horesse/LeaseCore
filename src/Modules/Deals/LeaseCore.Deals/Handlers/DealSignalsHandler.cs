using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Domain;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine;

namespace LeaseCore.Deals.Handlers;

/// <summary>
/// What the deal hears from the other modules: each integration event becomes a message of the deal's own
/// (<see cref="IDealMessage"/>) for the saga's queue. The handler runs next to the other modules' handlers of the same
/// event, in their transaction, so it keeps no store of its own there: a deal looked up by contract or client is read
/// from a query session of its own.
/// </summary>
public static class DealSignalsHandler
{
    public static OpenDeal Handle(ApplicationStarted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, e.Number, e.Date, e.ProductId, e.ProductName, e.OwnerUnitId, e.OwnerUnitPath, e.CreatedBy, e.CreatedByName,
            e.CreatedByPartnerId, e.StartedAt);
    }

    public static DealDraftSaved Handle(ApplicationDraftSaved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, e.ClientId, e.ClientName, e.TotalCost, e.Currency, e.SavedAt);
    }

    public static async Task<DealSubmitted> Handle(ApplicationSubmitted e, IMessageBus bus, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(bus);

        // The compliance status the client has now; the deal follows its changes from here (PER-6).
        ClientComplianceStatus? compliance = null;
        if (e.ClientId is { } clientId)
        {
            var parties = await bus.InvokeAsync<PartySummaries>(new GetPartySummaries([clientId], new Viewer(0, e.OwnerUnitPath, [e.OwnerUnitPath])), ct);
            compliance = parties.Parties.SingleOrDefault()?.Compliance;
        }

        return new(e.ApplicationId, e.ClientId, e.ClientName, e.TotalCost, e.Currency, compliance, e.By, e.ByName, e.SubmittedAt);
    }

    public static DealApproved Handle(ApplicationApproved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, e.ByName, e.ApprovedAt);
    }

    public static DealApplicationClosed Handle(ApplicationRejected e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, DealOutcome.Rejected, e.Reason, e.Automatic, e.ByName, e.RejectedAt);
    }

    public static DealApplicationClosed Handle(ApplicationWithdrawn e)
    {
        ArgumentNullException.ThrowIfNull(e);

        // Only the deal withdraws an application by itself: a draft nobody worked on (DEAL-2).
        return new(e.ApplicationId, e.Automatic ? DealOutcome.Abandoned : DealOutcome.Withdrawn, e.Reason, e.Automatic, e.ByName, e.WithdrawnAt);
    }

    public static DealApplicationClosed Handle(ApplicationExpired e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, DealOutcome.Expired, e.Reason, true, null, e.ExpiredAt);
    }

    public static DealContracted Handle(ContractConcluded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.ApplicationId, e.ContractId, e.Number, e.Cost, e.Currency, e.FirstPaymentDue, e.FirstPaymentAmount, e.ByName, e.ConcludedAt);
    }

    public static async Task<OutgoingMessages> Handle(PaymentReceived e, IDealsStore store, CurrentTenant tenant, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(clock);
        await using var session = store.QuerySession(tenant.Required.Id);
        var deal = await session.Query<Deal>().Where(d => d.ContractId == e.ContractId && d.Stage == DealStage.Contracted).Select(d => d.Id).ToListAsync(ct);
        return [.. deal.Select(id => new DealPaymentReceived(id, e.PaymentId, e.Amount, e.Currency, e.ValueDate, clock.GetUtcNow()))];
    }

    public static async Task<OutgoingMessages> Handle(ContractStatusChanged e, IDealsStore store, CurrentTenant tenant, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(clock);
        if (e.Status != "Terminated")
        {
            return [];
        }

        await using var session = store.QuerySession(tenant.Required.Id);
        var deal = await session.Query<Deal>().Where(d => d.ContractId == e.ContractId && d.Stage == DealStage.Contracted).Select(d => d.Id).ToListAsync(ct);
        return [.. deal.Select(id => new DealContractTerminated(id, e.On, clock.GetUtcNow()))];
    }

    public static async Task<OutgoingMessages> Handle(ClientComplianceChanged e, IDealsStore store, CurrentTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tenant);
        await using var session = store.QuerySession(tenant.Required.Id);
        var open = await session.Query<Deal>()
            .Where(d => d.ClientId == e.PartyId && d.Stage != DealStage.Won && d.Stage != DealStage.Lost)
            .Select(d => d.Id)
            .ToListAsync(ct);
        return [.. open.Select(id => new DealComplianceDecided(id, e.Status, e.DecidedAt))];
    }
}
