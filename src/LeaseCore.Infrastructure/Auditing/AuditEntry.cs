using LeaseCore.SharedKernel.Masking;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Auditing;

public enum AuditAction
{
    Added = 1,
    Modified = 2,
    Deleted = 3,

    /// <summary>An event appended to the stream of an event-sourced aggregate (docs/marten.md): the change is the event.</summary>
    Recorded = 4,
}

/// <summary>
/// CMN-3: one saved change of one record: who, when, what (field by field) and the correlation id of the request or
/// message that made it. Written by <see cref="AuditInterceptor"/> in the transaction of the change; never updated.
/// </summary>
public sealed class AuditEntry
{
    public long Id { get; private set; }

    /// <summary>One moment per <c>SaveChanges</c>: every record of one save has the same time.</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The <c>sub</c> of the caller, <c>system</c> for jobs and message handlers.</summary>
    public string UserId { get; private set; } = null!;

    public string? UserName { get; private set; }

    /// <summary>The trace id: a request and the messages it caused share it.</summary>
    public string? CorrelationId { get; private set; }

    /// <summary>Where the request came from (design A10); <c>null</c> for jobs and messages.</summary>
    public string? IpAddress { get; private set; }

    /// <summary>The Keycloak account the entry is about (<c>sub</c>): a sign-in, an action on the account (design A2).</summary>
    public string? Account { get; private set; }

    /// <summary>Module schema and entity, e.g. <c>contracts.Contract</c>.</summary>
    public string Entity { get; private set; } = null!;

    public long? EntityId { get; private set; }

    public AuditAction Action { get; private set; }

    /// <summary>The aggregate the record belongs to (itself for a root), e.g. <c>contracts.Contract</c>.</summary>
    public string? RootEntity { get; private set; }

    public long? RootId { get; private set; }

    /// <summary>Owner unit of the aggregate; <c>null</c> for shared data (catalog, products, reference data).</summary>
    public LTree? OwnerUnitPath { get; private set; }

    public List<AuditChange> Changes { get; private set; } = [];
}

/// <summary>
/// One field of an <see cref="AuditEntry"/>. Values are written as a user reads them (invariant culture); a value that
/// is a JSON document or a blob is <see cref="Opaque"/>: the journal says the field changed, not how.
/// </summary>
/// <param name="Field">Property path, e.g. <c>Status</c> or <c>Person.DocumentNumber</c>.</param>
/// <param name="Mask">ORG-9: set on a sensitive field; the journal masks it for a caller without <c>pii.read</c>.</param>
public sealed record AuditChange(string Field, string? Old, string? New, MaskMode? Mask = null, bool Opaque = false);

/// <summary>How <see cref="AuditChange"/> lists are stored: the same shape the interceptor writes and the context reads.</summary>
internal static class AuditJson
{
    public static readonly System.Text.Json.JsonSerializerOptions Options = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}
