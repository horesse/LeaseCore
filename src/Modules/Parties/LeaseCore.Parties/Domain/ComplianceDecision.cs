using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Parties.Domain;

/// <summary>PER-6: the client's compliance (KYC/AML) status. It is the client's, not an application's or a contract's.</summary>
public enum ComplianceStatus
{
    NotChecked = 1,
    Approved,
    Rejected,
    ManualReview,
}

/// <summary>
/// PER-6: one decision of a compliance officer on a client. Decisions are only added, never changed: the list is
/// the history of the status, and the party keeps the latest one as its <see cref="Party.Compliance"/>.
/// </summary>
public sealed class ComplianceDecision : IAuditedPart
{
    Type IAuditedPart.AuditRootType => typeof(Party);

    long IAuditedPart.AuditRootId => PartyId;

    private ComplianceDecision()
    {
    }

    public long Id { get; private set; }

    public long PartyId { get; private set; }

    [Sensitive(MaskMode.Full)]
    public ComplianceStatus Status { get; private set; }

    [Sensitive(MaskMode.Full)]
    public string? Comment { get; private set; }

    public DateTimeOffset DecidedAt { get; private set; }

    public string? DecidedBy { get; private set; }

    public string? DecidedByName { get; private set; }

    internal static ComplianceDecision Create(long partyId, ComplianceStatus status, string? comment, string? by, string? byName, DateTimeOffset at) => new()
    {
        PartyId = partyId,
        Status = status,
        Comment = comment,
        DecidedAt = at,
        DecidedBy = by,
        DecidedByName = byName,
    };

    public static string Describe(ComplianceStatus status) => status switch
    {
        ComplianceStatus.Approved => "одобрен",
        ComplianceStatus.Rejected => "отклонён",
        ComplianceStatus.ManualReview => "на ручной проверке",
        _ => "не проверен",
    };
}
