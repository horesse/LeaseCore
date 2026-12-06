using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

public enum PrivacyRequestKind { Information, Correction, ThirdPartyDisclosure, Erasure, Withdrawal }

public enum PrivacyRequestOutcome { Provided, Corrected, Erased, Restricted, Refused, Withdrawn }

public enum PrivacyDataLocation { Parties, Origination, ContractsAndBilling, SearchAndExports, AuditAndMessages, Accounts, BackupsAndProcessors }

public sealed record PrivacyLocationReview(PrivacyDataLocation Location, string EvidenceReference);

[NotAudited("The register keeps its own immutable intake and decision evidence and responsible actors.")]
public sealed class PrivacyRequest
{
    private PrivacyRequest() { }

    public long Id { get; private set; }
    public long PartyId { get; private init; }
    public PrivacyRequestKind Kind { get; private init; }
    public string IntakeReference { get; private init; } = null!;
    public string VerificationReference { get; private init; } = null!;
    public DateOnly ReceivedOn { get; private init; }
    public DateOnly DueOn { get; private init; }
    public DateTimeOffset RegisteredAt { get; private init; }
    public string RegisteredBy { get; private init; } = null!;
    public PrivacyRequestOutcome? Outcome { get; private set; }
    public string? DecisionReference { get; private set; }
    public string? ReplyReference { get; private set; }
    public List<PrivacyLocationReview> Locations { get; private set; } = [];
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? ClosedBy { get; private set; }
    public DateTimeOffset? CopiesErasedAt { get; private set; }
    public string? CopiesErasedBy { get; private set; }
    public string? CopiesErasureReference { get; private set; }

    public static PrivacyRequest Register(
        long partyId, PrivacyRequestKind kind, string intakeReference, string verificationReference,
        DateOnly receivedOn, DateOnly dueOn, DateTimeOffset now, string actor) => new()
    {
        PartyId = partyId, Kind = kind, IntakeReference = intakeReference.Trim(), VerificationReference = verificationReference.Trim(),
        ReceivedOn = receivedOn, DueOn = dueOn, RegisteredAt = now, RegisteredBy = actor,
    };

    public void Complete(
        PrivacyRequestOutcome outcome, string decisionReference, string replyReference, IReadOnlyList<PrivacyLocationReview> locations,
        DateTimeOffset now, string actor)
    {
        if (ClosedAt is not null)
        {
            throw new ConflictException("Ответ по этому обращению уже зарегистрирован.");
        }

        var matches = outcome == PrivacyRequestOutcome.Refused || Kind switch
        {
            PrivacyRequestKind.Information or PrivacyRequestKind.ThirdPartyDisclosure => outcome == PrivacyRequestOutcome.Provided,
            PrivacyRequestKind.Correction => outcome == PrivacyRequestOutcome.Corrected,
            PrivacyRequestKind.Erasure => outcome is PrivacyRequestOutcome.Erased or PrivacyRequestOutcome.Restricted,
            PrivacyRequestKind.Withdrawal => outcome is PrivacyRequestOutcome.Withdrawn or PrivacyRequestOutcome.Erased or PrivacyRequestOutcome.Restricted,
            _ => false,
        };
        if (!matches)
        {
            throw new DomainException("Результат не соответствует виду обращения.");
        }

        var reviewed = locations.Select(l => l.Location).ToArray();
        if (!Enum.GetValues<PrivacyDataLocation>().ToHashSet().SetEquals(reviewed) || reviewed.Length != reviewed.Distinct().Count())
        {
            throw new DomainException("Укажите подтверждение проверки каждого места хранения.");
        }

        Outcome = outcome;
        DecisionReference = decisionReference.Trim();
        ReplyReference = replyReference.Trim();
        Locations = locations.Select(l => l with { EvidenceReference = l.EvidenceReference.Trim() }).ToList();
        ClosedAt = now;
        ClosedBy = actor;
    }

    public void RecordCopyErasure(string reference, DateTimeOffset now, string actor)
    {
        if (ClosedAt is not null || Kind is not (PrivacyRequestKind.Erasure or PrivacyRequestKind.Withdrawal))
        {
            throw new ConflictException("Очистка копий доступна по открытому обращению об удалении или отзыве согласия.");
        }

        if (CopiesErasedAt is not null)
        {
            throw new ConflictException("Очистка копий по этому обращению уже проведена.");
        }

        CopiesErasedAt = now;
        CopiesErasedBy = actor;
        CopiesErasureReference = reference.Trim();
    }
}
