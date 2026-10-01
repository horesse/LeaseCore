using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Origination.Contracts;

// Integration events published by the Origination module: cascaded from the transaction that appends the
// application's own event to its stream (docs/marten.md), sent through the outbox to leasecore.origination.events.
// The deal (LeaseCore.Deals) follows an application by them.

/// <summary>APP-1: a new application, a draft.</summary>
/// <param name="CreatedBy">The author's subject: the manager of the deal until someone else takes it.</param>
public sealed record ApplicationStarted(
    long ApplicationId,
    string Number,
    DateOnly Date,
    long ProductId,
    string ProductName,
    long OwnerUnitId,
    string OwnerUnitPath,
    string? CreatedBy,
    string? CreatedByName,
    long? CreatedByPartnerId,
    DateTimeOffset StartedAt) : IIntegrationEvent;

/// <summary>APP-3: a draft was saved: its client and amount as they are now.</summary>
public sealed record ApplicationDraftSaved(
    long ApplicationId, long? ClientId, string? ClientName, decimal? TotalCost, string? Currency, DateTimeOffset SavedAt) : IIntegrationEvent;

/// <summary>APP-5: the application went to review: draft → under review.</summary>
public sealed record ApplicationSubmitted(
    long ApplicationId,
    string Number,
    long? ClientId,
    string? ClientName,
    decimal? TotalCost,
    string? Currency,
    string OwnerUnitPath,
    string? By,
    string? ByName,
    DateTimeOffset SubmittedAt) : IIntegrationEvent;

/// <summary>APP-5: an application was approved.</summary>
public sealed record ApplicationApproved(
    long ApplicationId, string Number, long? ClientId, long OwnerUnitId, DateTimeOffset ApprovedAt, string? By = null, string? ByName = null) : IIntegrationEvent;

/// <summary>APP-5: an application was rejected, by a deal manager or, <paramref name="Automatic"/>, by the deal's rules.</summary>
public sealed record ApplicationRejected(
    long ApplicationId, string Number, string Reason, bool Automatic, string? By, string? ByName, DateTimeOffset RejectedAt) : IIntegrationEvent;

/// <summary>APP-5: the client withdrew the application, or it was closed as abandoned (<paramref name="Automatic"/>).</summary>
public sealed record ApplicationWithdrawn(
    long ApplicationId, string Number, string? Reason, bool Automatic, string? By, string? ByName, DateTimeOffset WithdrawnAt) : IIntegrationEvent;

/// <summary>The approval of an application lapsed: no contract was concluded in time (DEAL-3).</summary>
public sealed record ApplicationExpired(long ApplicationId, string Number, string Reason, DateTimeOffset ExpiredAt) : IIntegrationEvent;
