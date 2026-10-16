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

    /// <summary>The short name from the state register (ЕГР), e.g. «Сигма Техника».</summary>
    public string? ShortName { get; set; }

    public string? HeadPosition { get; set; }

    /// <summary>What the head acts on: <see cref="HeadBases.Charter"/> or <see cref="HeadBases.PowerOfAttorney"/>.</summary>
    public string? HeadBasis { get; set; }

    public DateOnly? RegisteredOn { get; set; }

    /// <summary>The registering authority, as the state register names it.</summary>
    public string? Registrar { get; set; }

    /// <summary>The main activity: its ОКЭД code and name, «46690 · Оптовая торговля машинами».</summary>
    public string? Activity { get; set; }
}

/// <summary>What the head of an organization or its employee signs on.</summary>
public static class HeadBases
{
    public const string Charter = "charter";

    public const string PowerOfAttorney = "poa";
}

public enum ContactKind
{
    Phone = 1,
    Email = 2,
    Website = 3,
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
/// <param name="Primary">The account payments go to by default; one per currency at most.</param>
public sealed record BankAccount([property: Sensitive] string Iban, string CurrencyCode, string BankBic, bool Primary = false);

/// <summary>Where a client came from.</summary>
public enum ClientSource
{
    Direct = 1,
    Partner = 2,
    Website = 3,
    Recommendation = 4,
}

/// <summary>
/// The client role's own data (design P8): the segment, where the client came from, since when it is a client and who
/// leads the deals on its side. Versioned with the party.
/// </summary>
/// <param name="Segment">A segment code: <c>small</c>, <c>medium</c>, <c>large</c>, <c>individual</c>.</param>
/// <param name="SourcePartnerId">The partner who brought the client in, when <see cref="Source"/> is a partner.</param>
/// <param name="ContactPersonId">The organization's employee (<see cref="OrgEmployee"/>) who leads the deals.</param>
public sealed record ClientProfile(
    string? Segment = null,
    ClientSource? Source = null,
    long? SourcePartnerId = null,
    DateOnly? Since = null,
    long? ContactPersonId = null);

/// <summary>What the commission of an agent is taken from.</summary>
public enum CommissionBase
{
    AssetCost = 1,
    FinancedAmount = 2,
}

/// <summary>When the commission is paid out.</summary>
public enum CommissionPayout
{
    AfterSigning = 1,
    AfterFirstPayment = 2,
    AfterFullPayment = 3,
}

/// <summary>
/// The partner role's own data (design P9): the products it works with, the agreement with it and its commission.
/// Versioned with the party.
/// </summary>
/// <param name="ProductIds">The products the partner works with; empty means all of them.</param>
/// <param name="AgreementValidUntil">Empty means the agreement has no end date.</param>
/// <param name="AgreementFileId">The scan of the agreement among the party's files.</param>
/// <param name="PayoutIban">One of the party's accounts the commission goes to.</param>
public sealed record PartnerProfile(
    IReadOnlyList<long>? ProductIds = null,
    string? AgreementNumber = null,
    DateOnly? AgreementDate = null,
    DateOnly? AgreementValidUntil = null,
    long? AgreementFileId = null,
    decimal? CommissionPercent = null,
    CommissionBase? CommissionBase = null,
    CommissionPayout? CommissionPayout = null,
    string? PayoutIban = null);
