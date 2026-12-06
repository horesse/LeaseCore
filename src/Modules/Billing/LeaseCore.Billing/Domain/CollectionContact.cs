using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Billing.Domain;

public sealed class CollectionContact : IAuditedPart
{
    public long Id { get; set; }
    public long AccountId { get; init; }
    public DateTimeOffset RecordedAt { get; init; }
    public string? RecordedBy { get; init; }
    public string? RecordedByName { get; init; }
    public ContactMethod Method { get; init; }
    [Sensitive(MaskMode.Full)]
    public string Note { get; init; } = "";
    public DateOnly? PromiseOn { get; init; }
    public decimal? PromiseAmount { get; init; }
    public DateOnly? NextOn { get; init; }
    [Sensitive(MaskMode.Full)]
    public string? NextStep { get; init; }

    Type IAuditedPart.AuditRootType => typeof(Account);

    long IAuditedPart.AuditRootId => AccountId;
}

public enum ContactMethod { Call = 1, Letter, Meeting, Other }
