using System.Text.Json.Serialization;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Scoping;

namespace LeaseCore.Parties.Contracts;

/// <summary>Subtype of a party (PER-1), as other modules see it.</summary>
public enum PartyType
{
    Individual = 1,
    Entrepreneur = 2,
    Organization = 3,
}

/// <summary>
/// Query (Wolverine mediator): short cards of parties by id, as <paramref name="Viewer"/> sees them (ORG-4, ORG-8).
/// A handler runs in a scope of its own, so the caller passes itself; unknown and invisible parties are left out of
/// the answer.
/// </summary>
public sealed record GetPartySummaries(IReadOnlyList<long> Ids, Viewer Viewer);

public sealed record PartySummaries(IReadOnlyList<PartySummary> Parties);

/// <param name="IsClient">Has the client role (PER-2).</param>
/// <param name="IsSupplier">Has the partner role of subtype supplier.</param>
/// <param name="IsAgent">Has the partner role of subtype agent.</param>
/// <param name="Compliance">PER-6: the client's compliance status.</param>
public sealed record PartySummary(
    long Id, PartyType Type, string DisplayName, string? Unp, bool IsClient, bool IsSupplier, bool IsAgent, [property: Sensitive] ClientComplianceStatus Compliance);

/// <summary>PER-6: a client's compliance status, as other modules see it.</summary>
public enum ClientComplianceStatus
{
    NotChecked = 1,
    Approved,
    Rejected,
    ManualReview,
}

/// <summary>
/// CTR-1: query (Wolverine mediator) for the full cards of parties, to copy into a contract revision's snapshot:
/// details, addresses, bank accounts, contacts and the compliance status (PER-6), as the parties are stored now.
/// Unknown and invisible parties (ORG-4) are left out of the answer.
/// </summary>
public sealed record GetPartySnapshots(IReadOnlyList<long> Ids, Viewer Viewer);

public sealed record PartySnapshots(IReadOnlyList<PartySnapshot> Parties);

/// <param name="Person">Individual or entrepreneur: name, birth date and identity document.</param>
/// <param name="Organization">Legal entity: name, legal form code (dictionary <c>legal-forms</c>) and head.</param>
public sealed record PartySnapshot(
    long Id,
    PartyType Type,
    string DisplayName,
    string? Unp,
    PersonSnapshot? Person,
    OrganizationSnapshot? Organization,
    IReadOnlyList<AddressSnapshot> Addresses,
    IReadOnlyList<BankAccountSnapshot> BankAccounts,
    IReadOnlyList<ContactSnapshot> Contacts,
    [property: Sensitive] ClientComplianceStatus Compliance);

/// <param name="DocumentType">Code in the dictionary <c>document-types</c>.</param>
/// <param name="BirthDate">ORG-9: sensitive.</param>
/// <param name="DocumentNumber">ORG-9: sensitive.</param>
public sealed record PersonSnapshot(
    string LastName,
    string FirstName,
    string? MiddleName,
    [property: Sensitive] DateOnly BirthDate,
    string DocumentType,
    [property: Sensitive] string DocumentNumber);

public sealed record OrganizationSnapshot(string Name, string LegalForm, string? HeadName);

/// <param name="Kind"><c>Legal</c>, <c>Actual</c> or <c>Residence</c>.</param>
/// <remarks>ORG-9: the residence address is sensitive.</remarks>
public sealed record AddressSnapshot(
    string Kind,
    string CountryCode,
    [property: Sensitive(MaskMode.Full, When = nameof(AddressSnapshot.IsResidence))] string City,
    [property: Sensitive(MaskMode.Full, When = nameof(AddressSnapshot.IsResidence))] string Line,
    [property: Sensitive(MaskMode.Full, When = nameof(AddressSnapshot.IsResidence))] string? PostalCode)
{
    [JsonIgnore]
    public bool IsResidence => Kind == "Residence";
}

/// <param name="Iban">ORG-9: sensitive.</param>
public sealed record BankAccountSnapshot([property: Sensitive] string Iban, string CurrencyCode, string BankBic);

/// <param name="Kind"><c>Phone</c> or <c>Email</c>.</param>
/// <param name="Value">ORG-9: a phone or an e-mail is sensitive.</param>
public sealed record ContactSnapshot(string Kind, [property: Sensitive] string Value);

/// <summary>
/// Informing: query (Wolverine mediator) for how to address a letter to clients: their e-mail addresses and the name
/// to greet. A system query: letters go out on events and on a schedule, with no caller. Unknown ids are left out.
/// </summary>
public sealed record GetClientContacts(IReadOnlyList<long> Ids);

public sealed record ClientContacts(IReadOnlyList<ClientContact> Clients);

/// <param name="Emails">ORG-9: sensitive; in the order of the card, the first one is the main address.</param>
/// <param name="ContactName">Whom the letter greets: the first and middle name of an individual, the head of an organization.</param>
public sealed record ClientContact(long Id, PartyType Type, string DisplayName, [property: Sensitive] IReadOnlyList<string> Emails, string? ContactName);

/// <summary>
/// The platform prepares a company (docs/platform.md): its first administrator gets a Keycloak account with the realm role
/// <c>reference-admin</c> in the company's organization and an invitation to set a password, and fills in their employee
/// card at the first sign-in. A command of the host, invoked as the new company; doing it again changes nothing.
/// </summary>
public sealed record PrepareCompanyAdministrator(string Email, string LastName, string FirstName, string? MiddleName, string? PersonnelNumber);
