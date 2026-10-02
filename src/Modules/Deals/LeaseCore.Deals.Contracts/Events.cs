using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Deals.Contracts;

/// <summary>DEAL-1: where a deal is on its way from an application to the first payment.</summary>
public enum DealStage
{
    /// <summary>The application is a draft.</summary>
    Draft = 1,

    /// <summary>The application waits for a decision (APP-5).</summary>
    Review,

    /// <summary>Approved; the contract is not concluded yet.</summary>
    Approved,

    /// <summary>The contract is concluded; the first payment has not come yet.</summary>
    Contracted,

    /// <summary>The first payment came: the deal is done.</summary>
    Won,

    /// <summary>The deal ended without a paying contract.</summary>
    Lost,
}

/// <summary>DEAL-1: how a closed deal ended.</summary>
public enum DealOutcome
{
    Won = 1,

    Rejected,

    Withdrawn,

    /// <summary>DEAL-2: a draft nobody touched was withdrawn by the deal.</summary>
    Abandoned,

    /// <summary>DEAL-3: approved, but no contract was concluded in time.</summary>
    Expired,

    /// <summary>The contract was terminated before its first payment.</summary>
    Terminated,
}

// Integration events published by the Deals module, sent through the outbox to leasecore.deals.events: the result of
// a deal for whoever counts them (analytics, the client's and the partner's cabinets).

/// <summary>DEAL-4: the first payment of the deal's contract came.</summary>
public sealed record DealWon(
    long DealId, long ApplicationId, long ContractId, long? ClientId, decimal? Amount, string? Currency, DateTimeOffset StartedAt, DateTimeOffset WonAt)
    : IIntegrationEvent;

/// <summary>DEAL-2, DEAL-3: the deal ended without a paying contract.</summary>
public sealed record DealLost(
    long DealId, long ApplicationId, DealStage LostAt, DealOutcome Outcome, string? Reason, bool Automatic, DateTimeOffset StartedAt, DateTimeOffset ClosedAt)
    : IIntegrationEvent;
