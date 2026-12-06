using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Parties.Domain;

/// <summary>Evidence references point to the operator's approved intake channel, which keeps the original documents.</summary>
[NotAudited("The consent record keeps its own evidence references and actor timestamps.")]
public sealed class PrivacyConsent
{
    private PrivacyConsent() { }

    public long Id { get; private set; }
    public long PartyId { get; private init; }
    public string Purpose { get; private init; } = null!;
    public string NoticeVersion { get; private init; } = null!;
    public string EvidenceReference { get; private init; } = null!;
    public DateOnly GrantedOn { get; private init; }
    public DateOnly ExpiresOn { get; private init; }
    public DateTimeOffset RecordedAt { get; private init; }
    public string RecordedBy { get; private init; } = null!;
    public DateTimeOffset? WithdrawnAt { get; private set; }
    public string? WithdrawalReference { get; private set; }
    public string? WithdrawalRecordedBy { get; private set; }

    public static PrivacyConsent Record(
        long partyId, string purpose, string noticeVersion, string evidenceReference, DateOnly grantedOn, DateOnly expiresOn,
        DateTimeOffset now, string subject) => new()
    {
        PartyId = partyId, Purpose = purpose.Trim(), NoticeVersion = noticeVersion.Trim(),
        EvidenceReference = evidenceReference.Trim(), GrantedOn = grantedOn, ExpiresOn = expiresOn,
        RecordedAt = now, RecordedBy = subject,
    };

    public void Withdraw(string reference, DateTimeOffset now, string subject)
    {
        if (WithdrawnAt is null)
        {
            WithdrawnAt = now;
            WithdrawalReference = reference.Trim();
            WithdrawalRecordedBy = subject;
        }
    }
}
