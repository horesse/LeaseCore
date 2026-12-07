using LeaseCore.Deals.Contracts;
using LeaseCore.Parties.Contracts;

namespace LeaseCore.Deals.Domain;

// The deal's own vocabulary: what DealSignalsHandler makes of the other modules' events and what the deal schedules
// for itself. Every message names the deal by DealId (the application's id), goes to the durable local queue "deals"
// and is handled by the saga one at a time.

/// <summary>A message to the deal saga.</summary>
public interface IDealMessage
{
    long DealId { get; }
}

/// <summary>DEAL-1: an application was created; the deal starts with it.</summary>
public sealed record OpenDeal(
    long DealId,
    string Number,
    DateOnly Date,
    long ProductId,
    string ProductName,
    long OwnerUnitId,
    string OwnerUnitPath,
    string? ManagerId,
    string? ManagerName,
    long? PartnerId,
    DateTimeOffset At) : IDealMessage;

/// <summary>The draft was saved: who the client is and how much it is about may have changed.</summary>
public sealed record DealDraftSaved(long DealId, long? ClientId, string? ClientName, decimal? Amount, string? Currency, DateTimeOffset At) : IDealMessage;

/// <summary>APP-5: the application went to review; <paramref name="Compliance"/> is the client's status at that moment.</summary>
public sealed record DealSubmitted(
    long DealId,
    long? ClientId,
    string? ClientName,
    decimal? Amount,
    string? Currency,
    ClientComplianceStatus? Compliance,
    string? By,
    string? ByName,
    DateTimeOffset At) : IDealMessage;

/// <summary>APP-5: the application was approved.</summary>
public sealed record DealApproved(long DealId, string? ByName, DateTimeOffset At) : IDealMessage;

/// <summary>The application was closed without a contract: rejected, withdrawn or expired, by a person or by the deal.</summary>
public sealed record DealApplicationClosed(long DealId, DealOutcome Outcome, string? Reason, bool Automatic, string? ByName, DateTimeOffset At) : IDealMessage;

/// <summary>CTR-1: the contract was concluded from the application.</summary>
public sealed record DealContracted(
    long DealId,
    long ContractId,
    string ContractNumber,
    decimal Cost,
    string? Currency,
    DateOnly? FirstPaymentDue,
    decimal? FirstPaymentAmount,
    string? ByName,
    DateTimeOffset At,
    IReadOnlyList<long>? ContractIds = null) : IDealMessage;

/// <summary>A payment of the client was bound to the deal's contract.</summary>
public sealed record DealPaymentReceived(long DealId, long PaymentId, decimal Amount, string Currency, DateOnly ValueDate, DateTimeOffset At) : IDealMessage;

/// <summary>The deal's contract was terminated (CTR-7).</summary>
public sealed record DealContractTerminated(long DealId, DateOnly On, DateTimeOffset At, long? ContractId = null) : IDealMessage;

/// <summary>PER-6: a compliance decision on the deal's client.</summary>
public sealed record DealComplianceDecided(long DealId, ClientComplianceStatus Status, DateTimeOffset DecidedAt) : IDealMessage;

/// <summary>What a scheduled deadline does when it comes.</summary>
public enum DeadlineKind
{
    /// <summary>Tell the deal managers the deal waits.</summary>
    Reminder = 1,

    /// <summary>Close the application, or report the missing first payment.</summary>
    Timeout,
}

/// <summary>
/// DEAL-2, DEAL-3, DEAL-4: a deadline the deal scheduled for itself. <paramref name="Generation"/> is the deal's step
/// when it was scheduled: a deal that moved on since ignores it, so nothing has to be cancelled.
/// </summary>
public sealed record DealDeadline(long DealId, int Generation, DeadlineKind Kind) : IDealMessage;
