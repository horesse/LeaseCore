using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Deals.Endpoints;

/// <summary>A deal on the board: where it is, since when, and what it waits for.</summary>
/// <param name="Stalled">The reminder of its stage went out.</param>
/// <param name="DueAt">When the stage times out: the application is closed or the first payment is reported missing.</param>
public sealed record DealCard(
    long Id,
    string Number,
    DateOnly Date,
    DealStage Stage,
    long ProductId,
    string ProductName,
    long? ClientId,
    string? ClientName,
    decimal? Amount,
    string? Currency,
    [property: Sensitive] ClientComplianceStatus? Compliance,
    string? ManagerName,
    DateTimeOffset StartedAt,
    DateTimeOffset StageSince,
    DateTimeOffset? RemindAt,
    DateTimeOffset? DueAt,
    bool Stalled,
    long? ContractId,
    string? ContractNumber,
    DateOnly? FirstPaymentDue,
    decimal? FirstPaymentAmount,
    DealOutcome? Outcome,
    string? CloseReason,
    DateTimeOffset? ClosedAt)
{
    public static DealCard From(Deal d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return new(d.Id, d.Number, d.Date, d.Stage, d.ProductId, d.ProductName, d.ClientId, d.ClientName, d.Amount, d.Currency, d.Compliance,
            d.ManagerName, d.StartedAt, d.StageSince, d.RemindAt, d.DueAt, d.Stalled, d.ContractId, d.ContractNumber, d.FirstPaymentDue,
            d.FirstPaymentAmount, d.Outcome, d.CloseReason, d.ClosedAt);
    }
}

/// <summary>A column of the board: how many deals and how many of them are stalled.</summary>
public sealed record DealColumn(DealStage Stage, int Count, int Stalled);

/// <summary>DEAL-1: the board, the open deals and those closed in the last <see cref="DealEndpoints.ClosedDays"/> days.</summary>
public sealed record DealBoard(IReadOnlyList<DealColumn> Columns, IReadOnlyList<DealCard> Items);

/// <summary>DEAL-1: a deal with its way so far.</summary>
public sealed record DealDto(DealCard Deal, IReadOnlyList<DealStep> Steps);

/// <summary>DEAL-1: the deal pipeline. Reads only: a deal moves by the events of the application and the contract.</summary>
[Tags("Deals")]
[MartenStore(typeof(IDealsStore))]
public static class DealEndpoints
{
    /// <summary>How long a closed deal stays on the board.</summary>
    public const int ClosedDays = 30;

    [WolverineGet("/api/deals")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<DealBoard> Board(
        IQuerySession session, UnitScope scope, TimeProvider clock, string? q, long? productId, bool? stalled, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-ClosedDays);
        var query = session.Query<Deal>().VisibleTo(scope)
            .Where(d => (d.Stage != DealStage.Won && d.Stage != DealStage.Lost) || d.ClosedAt >= since);
        if (productId is { } product)
        {
            query = query.Where(d => d.ProductId == product);
        }

        if (stalled == true)
        {
            query = query.Where(d => d.Stalled);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            query = query.Where(d => d.Number.Contains(text, StringComparison.OrdinalIgnoreCase)
                                     || (d.ClientName != null && d.ClientName.Contains(text, StringComparison.OrdinalIgnoreCase))
                                     || (d.ContractNumber != null && d.ContractNumber.Contains(text, StringComparison.OrdinalIgnoreCase)));
        }

        var deals = await query.OrderByDescending(d => d.StageSince).Take(1000).ToListAsync(ct);
        var columns = Enum.GetValues<DealStage>()
            .Select(stage => new DealColumn(stage, deals.Count(d => d.Stage == stage), deals.Count(d => d.Stage == stage && d.Stalled)))
            .ToList();
        return new DealBoard(columns, deals.Select(DealCard.From).ToList());
    }

    [WolverineGet("/api/deals/{id:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<DealDto>, NotFound>> Get(long id, IQuerySession session, UnitScope scope, CancellationToken ct)
    {
        var deal = await session.LoadAsync<Deal>(id, ct);
        return deal is not null && scope.Sees(deal)
            ? TypedResults.Ok(new DealDto(DealCard.From(deal), deal.Steps))
            : TypedResults.NotFound();
    }
}
