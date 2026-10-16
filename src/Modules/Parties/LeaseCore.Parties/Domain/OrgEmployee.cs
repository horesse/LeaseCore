using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Parties.Domain;

/// <summary>What an employee of a client's or partner's organization may sign on.</summary>
public enum SigningAuthority
{
    None = 1,
    Charter = 2,
    PowerOfAttorney = 3,
}

/// <summary>A power of attorney of an organization's employee (design P5).</summary>
/// <param name="Scope">What it lets the employee sign, «договоры лизинга, акты».</param>
/// <param name="FileId">The scan among the organization's files (<see cref="PartyFile"/>).</param>
public sealed record PowerOfAttorney(string Number, DateOnly IssuedOn, DateOnly ValidUntil, string? Scope = null, long? FileId = null);

/// <summary>
/// A person who acts for an organization or an entrepreneur that is a client or a partner (design P4, P5): signs,
/// writes, leads the deals. The person is an individual party of its own; this is the link with its job there. Not
/// the company's own <see cref="Employee"/>. Read through the organization, so visible exactly when it is.
/// </summary>
public sealed class OrgEmployee : IAuditedPart
{
    /// <summary>Mailing codes: copies of letters about contracts and payments, and of Informing letters.</summary>
    public static readonly IReadOnlyList<string> MailingCodes = ["contracts", "informing"];

    private OrgEmployee()
    {
    }

    public long Id { get; private set; }

    /// <summary>The organization or entrepreneur (a party) the person works for.</summary>
    public long OrganizationId { get; private set; }

    /// <summary>The person: an individual party.</summary>
    public long PersonId { get; private set; }

    public string Position { get; private set; } = null!;

    public string? Department { get; private set; }

    public DateOnly? Since { get; private set; }

    [Sensitive]
    public string? WorkPhone { get; private set; }

    [Sensitive]
    public string? WorkEmail { get; private set; }

    /// <summary>Which letters the person gets copies of (<see cref="MailingCodes"/>).</summary>
    public string[] Mailings { get; private set; } = [];

    public SigningAuthority Authority { get; private set; } = SigningAuthority.None;

    public PowerOfAttorney? PowerOfAttorney { get; private set; }

    /// <summary>The last day the person worked there; set when they left.</summary>
    public DateOnly? LeftOn { get; private set; }

    public static OrgEmployee Hire(long organizationId, long personId) => new() { OrganizationId = organizationId, PersonId = personId };

    public void Update(
        string position, string? department, DateOnly? since, string? workPhone, string? workEmail, IEnumerable<string> mailings,
        SigningAuthority authority, PowerOfAttorney? powerOfAttorney, DateOnly? leftOn)
    {
        if (string.IsNullOrWhiteSpace(position))
        {
            throw new DomainException("Укажите должность.");
        }

        if (authority == SigningAuthority.PowerOfAttorney)
        {
            if (powerOfAttorney is null || string.IsNullOrWhiteSpace(powerOfAttorney.Number))
            {
                throw new DomainException("Для подписи по доверенности укажите её номер, дату выдачи и срок.");
            }

            if (powerOfAttorney.ValidUntil < powerOfAttorney.IssuedOn)
            {
                throw new DomainException("Доверенность не может закончиться раньше, чем выдана.");
            }
        }

        if (leftOn is { } left && since is { } from && left < from)
        {
            throw new DomainException("Дата ухода раньше даты начала работы.");
        }

        var codes = mailings.Distinct().ToArray();
        if (codes.Except(MailingCodes).FirstOrDefault() is { } unknown)
        {
            throw new DomainException($"Неизвестная рассылка «{unknown}».");
        }

        Position = position.Trim();
        Department = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        Since = since;
        WorkPhone = string.IsNullOrWhiteSpace(workPhone) ? null : workPhone.Trim();
        WorkEmail = string.IsNullOrWhiteSpace(workEmail) ? null : workEmail.Trim();
        Mailings = codes;
        Authority = authority;
        PowerOfAttorney = authority == SigningAuthority.PowerOfAttorney
            ? powerOfAttorney! with { Number = powerOfAttorney.Number.Trim(), Scope = string.IsNullOrWhiteSpace(powerOfAttorney.Scope) ? null : powerOfAttorney.Scope.Trim() }
            : null;
        LeftOn = leftOn;
    }

    /// <summary>Signs today: works there, and on the charter or on a power of attorney that has not expired.</summary>
    public bool CanSign(DateOnly today) =>
        (LeftOn is null || LeftOn >= today)
        && (Authority == SigningAuthority.Charter || (PowerOfAttorney is { } poa && poa.IssuedOn <= today && today <= poa.ValidUntil));

    Type IAuditedPart.AuditRootType => typeof(Party);

    long IAuditedPart.AuditRootId => OrganizationId;
}
