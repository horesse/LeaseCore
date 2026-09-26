namespace LeaseCore.Infrastructure.Auditing;

/// <summary>
/// CMN-3: a record inside a unit-owned aggregate (a revision of a contract, a file of an application). Its audit
/// entries belong to the aggregate: they show in the aggregate's history and inherit its owner unit, so the journal
/// hides them from other branches as it hides the aggregate. Implement it explicitly, so EF does not map the members.
/// </summary>
public interface IAuditedPart
{
    /// <summary>The aggregate root's entity type in the same DbContext, e.g. <c>Contract</c>.</summary>
    Type AuditRootType { get; }

    long AuditRootId { get; }
}

/// <summary>
/// CMN-3: changes of this entity are not written to the audit journal. Only for records that are a log themselves
/// (the ledger, replays) or are derived by the system from audited ones (charges from a signed revision).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NotAuditedAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
