using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// A person, entrepreneur or legal entity (PER-1) with roles (PER-2), contacts, addresses and bank
/// accounts (PER-3). Temporal: every change is kept by Hindsight, so the party can be read as of a
/// moment (PER-4). One table for all subtypes, because Hindsight does not version inheritance hierarchies.
/// </summary>
public sealed class Party : IUnitScoped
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

    // Subtype details are flat columns: Hindsight 1.3 versions scalar columns only (no complex or owned members).
    public string? LastName { get; private set; }

    public string? FirstName { get; private set; }

    public string? MiddleName { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    public string? DocumentType { get; private set; }

    public string? DocumentNumber { get; private set; }

    public string? OrganizationName { get; private set; }

    public string? LegalForm { get; private set; }

    public string? HeadName { get; private set; }

    public PersonDetails? Person => Kind == PartyKind.Organization
        ? null
        : new PersonDetails
        {
            LastName = LastName!,
            FirstName = FirstName!,
            MiddleName = MiddleName,
            BirthDate = BirthDate!.Value,
            DocumentType = DocumentType!,
            DocumentNumber = DocumentNumber!,
        };

    public OrganizationDetails? Organization => Kind == PartyKind.Organization
        ? new OrganizationDetails { Name = OrganizationName!, LegalForm = LegalForm!, HeadName = HeadName }
        : null;

    public List<PartyRole> Roles { get; private set; } = [];

    public List<Contact> Contacts { get; private set; } = [];

    public List<Address> Addresses { get; private set; } = [];

    public List<BankAccount> BankAccounts { get; private set; } = [];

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
        Contacts = contacts.ToList();
        Addresses = addresses.ToList();
        BankAccounts = bankAccounts.ToList();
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

    public bool HasRole(PartyRoleKind kind) => Roles.Any(r => r.Kind == kind);

    /// <summary>An employee's record follows the employee to the new unit (ORG-2).</summary>
    internal void MoveToUnit(long unitId, LTree unitPath)
    {
        OwnerUnitId = unitId;
        OwnerUnitPath = unitPath;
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
        if (person is not null)
        {
            Validate(person);
            LastName = person.LastName.Trim();
            FirstName = person.FirstName.Trim();
            MiddleName = string.IsNullOrWhiteSpace(person.MiddleName) ? null : person.MiddleName.Trim();
            BirthDate = person.BirthDate;
            DocumentType = person.DocumentType.Trim();
            DocumentNumber = person.DocumentNumber;
        }

        if (organization is not null)
        {
            Validate(organization);
            OrganizationName = organization.Name.Trim();
            LegalForm = organization.LegalForm.Trim();
            HeadName = string.IsNullOrWhiteSpace(organization.HeadName) ? null : organization.HeadName.Trim();
        }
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

    private static PersonDetails Validate(PersonDetails person)
    {
        if (string.IsNullOrWhiteSpace(person.LastName) || string.IsNullOrWhiteSpace(person.FirstName))
        {
            throw new DomainException("Фамилия и имя обязательны.");
        }

        if (string.IsNullOrWhiteSpace(person.DocumentType) || string.IsNullOrWhiteSpace(person.DocumentNumber))
        {
            throw new DomainException("Тип и номер документа обязательны.");
        }

        person.DocumentNumber = person.DocumentNumber.Trim().ToUpperInvariant();
        return person;
    }

    private static OrganizationDetails Validate(OrganizationDetails organization)
    {
        if (string.IsNullOrWhiteSpace(organization.Name) || string.IsNullOrWhiteSpace(organization.LegalForm))
        {
            throw new DomainException("Наименование и ОПФ организации обязательны.");
        }

        return organization;
    }

    private string BuildDisplayName() => Kind switch
    {
        PartyKind.Organization => OrganizationName!,
        PartyKind.Entrepreneur => $"ИП {Person!.FullName}",
        _ => Person!.FullName,
    };
}
