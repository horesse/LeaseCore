namespace LeaseCore.Parties.Domain;

/// <summary>Subtype of a party (PER-1). Fixed at creation.</summary>
public enum PartyKind
{
    Individual = 1,
    Entrepreneur = 2,
    Organization = 3,
}

public enum PartyRoleKind
{
    Client = 1,
    Partner = 2,
    Employee = 3,
}

public enum PartnerKind
{
    Supplier = 1,
    Agent = 2,
}

/// <summary>A role assigned to a party (PER-2). Employee details live in <see cref="Employee"/>.</summary>
public sealed record PartyRole(PartyRoleKind Kind, PartnerKind? PartnerKind = null);

/// <summary>Name, birth date and identity document of an individual or entrepreneur.</summary>
public sealed class PersonDetails
{
    public required string LastName { get; set; }

    public required string FirstName { get; set; }

    public string? MiddleName { get; set; }

    public required DateOnly BirthDate { get; set; }

    /// <summary>Document type code from the reference data, e.g. <c>passport</c>.</summary>
    public required string DocumentType { get; set; }

    public required string DocumentNumber { get; set; }

    public string FullName => string.Join(' ', new[] { LastName, FirstName, MiddleName }.Where(p => !string.IsNullOrWhiteSpace(p)));
}

/// <summary>Legal entity details.</summary>
public sealed class OrganizationDetails
{
    public required string Name { get; set; }

    /// <summary>Legal form code (ОПФ) from the reference data, e.g. <c>ooo</c>.</summary>
    public required string LegalForm { get; set; }

    public string? HeadName { get; set; }
}

public enum ContactKind
{
    Phone = 1,
    Email = 2,
}

public sealed record Contact(ContactKind Kind, string Value, string? Note = null);

public enum AddressKind
{
    Legal = 1,
    Actual = 2,
    Residence = 3,
}

public sealed record Address(AddressKind Kind, string CountryCode, string City, string Line, string? PostalCode = null);

public sealed record BankAccount(string Iban, string CurrencyCode, string BankBic);
