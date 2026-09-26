using System.Text.Json.Serialization;
using LeaseCore.SharedKernel.Masking;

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

    [Sensitive(MaskMode.Full)]
    public required DateOnly BirthDate { get; set; }

    /// <summary>Document type code from the reference data, e.g. <c>passport</c>.</summary>
    public required string DocumentType { get; set; }

    [Sensitive]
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

/// <param name="Value">ORG-9: a phone or an e-mail is sensitive.</param>
public sealed record Contact(ContactKind Kind, [property: Sensitive] string Value, string? Note = null);

public enum AddressKind
{
    Legal = 1,
    Actual = 2,
    Residence = 3,
}

/// <summary>An address; ORG-9: the residence address is sensitive, the legal and actual ones are not.</summary>
public sealed record Address(
    AddressKind Kind,
    string CountryCode,
    [property: Sensitive(MaskMode.Full, When = nameof(Address.IsResidence))] string City,
    [property: Sensitive(MaskMode.Full, When = nameof(Address.IsResidence))] string Line,
    [property: Sensitive(MaskMode.Full, When = nameof(Address.IsResidence))] string? PostalCode = null)
{
    [JsonIgnore]
    public bool IsResidence => Kind == AddressKind.Residence;
}

/// <param name="Iban">ORG-9: sensitive.</param>
public sealed record BankAccount([property: Sensitive] string Iban, string CurrencyCode, string BankBic);
