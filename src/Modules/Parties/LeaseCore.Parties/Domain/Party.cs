using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// A person, entrepreneur or legal entity (PER-1) with roles (PER-2), contacts, addresses and bank
/// accounts (PER-3). Temporal: every change is kept by Hindsight, so the party can be read as of a
/// moment (PER-4). One table for all subtypes, because Hindsight does not version inheritance hierarchies.
/// A partner sees the clients it brought in (ORG-8).
/// </summary>
[VisibleWith(Permissions.PartyRead)]
public sealed class Party : IPartnerVisible
{
    private Party()
    {
    }

    public long Id { get; private set; }

    public PartyKind Kind { get; private set; }

    /// <summary>Denormalized name for lists and search: full name or organization name.</summary>
    public string DisplayName { get; private set; } = null!;

    /// <summary>Required for entrepreneurs and organizations, unique across the tenant (PER-5).</summary>
    public string? Unp { get; private set; }

    /// <summary>Individual or entrepreneur details; stored in the party's own columns and versioned with it.</summary>
    public PersonDetails? Person { get; private set; }

    /// <summary>Legal entity details; stored in the party's own columns and versioned with it.</summary>
    public OrganizationDetails? Organization { get; private set; }

    public List<PartyRole> Roles { get; private set; } = [];

    public List<Contact> Contacts { get; private set; } = [];

    public List<Address> Addresses { get; private set; } = [];

    public List<BankAccount> BankAccounts { get; private set; } = [];

    /// <summary>PER-6: the latest compliance decision; its history is the list of <see cref="ComplianceDecision"/>.</summary>
    [Sensitive(MaskMode.Full)]
    public ComplianceStatus Compliance { get; private set; } = ComplianceStatus.NotChecked;

    /// <summary>ORG-8: the agents (partner parties) who brought the client in and therefore see it.</summary>
    public long[] PartnerIds { get; private set; } = [];

    /// <summary>The responsible employee (<see cref="Employee"/>) who serves the party in its unit.</summary>
    public long? ManagerId { get; private set; }

    /// <summary>The client role's data; set while the party is a client.</summary>
    public ClientProfile? Client { get; private set; }

    /// <summary>The partner role's data; set while the party is a partner.</summary>
    public PartnerProfile? Partner { get; private set; }

    /// <summary>
    /// The business date the stored version takes effect from, as the editor stated it (design P10). The history keeps
    /// it per version; documents signed earlier keep their snapshot of the party (E4).
    /// </summary>
    public DateOnly? EffectiveFrom { get; private set; }

    /// <summary>Why the stored version was made: a new charter, an extract from the register…</summary>
    public string? ChangeReason { get; private set; }

    public long OwnerUnitId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    public static Party CreateIndividual(PersonDetails person, long ownerUnitId, LTree ownerUnitPath) =>
        Create(PartyKind.Individual, unp: null, person, organization: null, ownerUnitId, ownerUnitPath);

    public static Party CreateEntrepreneur(PersonDetails person, string unp, long ownerUnitId, LTree ownerUnitPath) =>
        Create(PartyKind.Entrepreneur, Domain.Unp.Normalize(unp), person, organization: null, ownerUnitId, ownerUnitPath);

    public static Party CreateOrganization(OrganizationDetails organization, string unp, long ownerUnitId, LTree ownerUnitPath) =>
        Create(PartyKind.Organization, Domain.Unp.Normalize(unp), person: null, organization, ownerUnitId, ownerUnitPath);

    /// <summary>Updates the subtype details. The subtype itself never changes.</summary>
    public void UpdateDetails(PersonDetails? person, OrganizationDetails? organization, string? unp)
    {
        EnsureShape(Kind, person, organization, unp);
        SetDetails(person, organization);
        Unp = unp is null ? null : Domain.Unp.Normalize(unp);
        DisplayName = BuildDisplayName();
    }

    public void SetContacts(IEnumerable<Contact> contacts, IEnumerable<Address> addresses, IEnumerable<BankAccount> bankAccounts)
    {
        var accounts = bankAccounts.ToList();
        if (accounts.Where(a => a.Primary).GroupBy(a => a.CurrencyCode).Any(g => g.Count() > 1))
        {
            throw new DomainException("Основной счёт в валюте может быть только один.");
        }

        Contacts = contacts.ToList();
        Addresses = addresses.ToList();
        BankAccounts = accounts;
    }

    public void AssignRole(PartyRole role)
    {
        if (role.Kind == PartyRoleKind.Partner && role.PartnerKind is null)
        {
            throw new DomainException("Для роли партнёра укажите подтип: поставщик или агент.");
        }

        if (role.Kind == PartyRoleKind.Employee && Kind != PartyKind.Individual)
        {
            throw new DomainException("Работником может быть только физическое лицо.");
        }

        if (!Roles.Contains(role))
        {
            Roles = [.. Roles, role];
        }
    }

    public void AssignManager(long? managerId) => ManagerId = managerId;

    /// <summary>The roles' own data; a profile of a role the party does not hold is dropped.</summary>
    public void SetProfiles(ClientProfile? client, PartnerProfile? partner)
    {
        if (partner?.CommissionPercent is < 0 or > 100)
        {
            throw new DomainException("Комиссия партнёра: от 0 до 100 %.");
        }

        if (partner is { AgreementDate: { } signed, AgreementValidUntil: { } until } && until < signed)
        {
            throw new DomainException("Договор с партнёром не может закончиться раньше, чем подписан.");
        }

        if (partner?.PayoutIban is { } iban && BankAccounts.All(a => a.Iban != iban))
        {
            throw new DomainException("Счёт для выплат выбирается из счетов лица.");
        }

        Client = HasRole(PartyRoleKind.Client) ? client ?? Client ?? new ClientProfile() : null;
        Partner = HasRole(PartyRoleKind.Partner) ? partner ?? Partner ?? new PartnerProfile() : null;
        if (Client?.SourcePartnerId is { } introducer)
        {
            IntroduceBy(introducer);
        }
    }

    /// <summary>Design P10: the date the change takes effect from and why it was made, kept with the version.</summary>
    public void DescribeChange(DateOnly? effectiveFrom, string? reason)
    {
        EffectiveFrom = effectiveFrom;
        ChangeReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    /// <summary>ORG-8: a partner brought the client in; the partner sees it from now on.</summary>
    public void IntroduceBy(long partnerId)
    {
        if (!PartnerIds.Contains(partnerId))
        {
            PartnerIds = [.. PartnerIds, partnerId];
        }
    }

    public bool HasRole(PartyRoleKind kind) => Roles.Any(r => r.Kind == kind);

    /// <summary>
    /// PER-6: a compliance officer's decision on a client. The status becomes the party's current one; the returned
    /// decision is its history entry. A rejection or a manual review needs a reason.
    /// </summary>
    public ComplianceDecision DecideCompliance(ComplianceStatus status, string? comment, string? by, string? byName, DateTimeOffset at)
    {
        if (!HasRole(PartyRoleKind.Client))
        {
            throw new DomainException("Комплаенс-проверку проходит клиент: у лица нет роли «Клиент».");
        }

        if (status == ComplianceStatus.NotChecked)
        {
            throw new DomainException("Решение: одобрен, отклонён или на ручной проверке.");
        }

        var reason = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (reason is null && status != ComplianceStatus.Approved)
        {
            throw new DomainException("Укажите причину: без неё решение не сохраняется.");
        }

        Compliance = status;
        return ComplianceDecision.Create(Id, status, reason, by, byName, at);
    }

    private static Party Create(
        PartyKind kind, string? unp, PersonDetails? person, OrganizationDetails? organization, long ownerUnitId, LTree ownerUnitPath)
    {
        EnsureShape(kind, person, organization, unp);

        var party = new Party { Kind = kind, Unp = unp, OwnerUnitId = ownerUnitId, OwnerUnitPath = ownerUnitPath };
        party.SetDetails(person, organization);
        party.DisplayName = party.BuildDisplayName();
        return party;
    }

    private void SetDetails(PersonDetails? person, OrganizationDetails? organization)
    {
        Person = person is null ? null : Normalize(person);
        Organization = organization is null ? null : Normalize(organization);
    }

    private static void EnsureShape(PartyKind kind, PersonDetails? person, OrganizationDetails? organization, string? unp)
    {
        var valid = kind switch
        {
            PartyKind.Individual => person is not null && organization is null && unp is null,
            PartyKind.Entrepreneur => person is not null && organization is null && unp is not null,
            PartyKind.Organization => person is null && organization is not null && unp is not null,
            _ => false,
        };

        if (!valid)
        {
            throw new DomainException(kind switch
            {
                PartyKind.Individual => "Физлицу нужны ФИО, дата рождения и документ, без УНП и реквизитов организации.",
                PartyKind.Entrepreneur => "ИП нужны данные физлица и УНП.",
                _ => "Юрлицу нужны наименование, ОПФ и УНП.",
            });
        }
    }

    private static PersonDetails Normalize(PersonDetails person)
    {
        if (string.IsNullOrWhiteSpace(person.LastName) || string.IsNullOrWhiteSpace(person.FirstName))
        {
            throw new DomainException("Фамилия и имя обязательны.");
        }

        if (string.IsNullOrWhiteSpace(person.DocumentType) || string.IsNullOrWhiteSpace(person.DocumentNumber))
        {
            throw new DomainException("Тип и номер документа обязательны.");
        }

        return new PersonDetails
        {
            LastName = person.LastName.Trim(),
            FirstName = person.FirstName.Trim(),
            MiddleName = string.IsNullOrWhiteSpace(person.MiddleName) ? null : person.MiddleName.Trim(),
            BirthDate = person.BirthDate,
            DocumentType = person.DocumentType.Trim(),
            DocumentNumber = person.DocumentNumber.Trim().ToUpperInvariant(),
        };
    }

    private static OrganizationDetails Normalize(OrganizationDetails organization)
    {
        if (string.IsNullOrWhiteSpace(organization.Name) || string.IsNullOrWhiteSpace(organization.LegalForm))
        {
            throw new DomainException("Наименование и ОПФ организации обязательны.");
        }

        return new OrganizationDetails
        {
            Name = organization.Name.Trim(),
            LegalForm = organization.LegalForm.Trim(),
            HeadName = Trimmed(organization.HeadName),
            ShortName = Trimmed(organization.ShortName),
            HeadPosition = Trimmed(organization.HeadPosition),
            HeadBasis = Trimmed(organization.HeadBasis),
            RegisteredOn = organization.RegisteredOn,
            Registrar = Trimmed(organization.Registrar),
            Activity = Trimmed(organization.Activity),
        };
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private string BuildDisplayName() => Kind switch
    {
        PartyKind.Organization => Organization!.ShortName ?? Organization.Name,
        PartyKind.Entrepreneur => $"ИП {Person!.FullName}",
        _ => Person!.FullName,
    };
}
