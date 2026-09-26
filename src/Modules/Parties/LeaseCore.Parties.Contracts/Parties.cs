namespace LeaseCore.Parties.Contracts;

/// <summary>Subtype of a party (PER-1), as other modules see it.</summary>
public enum PartyType
{
    Individual = 1,
    Entrepreneur = 2,
    Organization = 3,
}

/// <summary>
/// Query (Wolverine mediator): short cards of parties by id, as <paramref name="ViewerUnitPath"/> sees them (ORG-4).
/// A handler runs in a scope of its own, so the caller passes its org-unit path; unknown and invisible parties are
/// left out of the answer.
/// </summary>
public sealed record GetPartySummaries(IReadOnlyList<long> Ids, long ViewerUnitId, string ViewerUnitPath);

public sealed record PartySummaries(IReadOnlyList<PartySummary> Parties);

/// <param name="IsClient">Has the client role (PER-2).</param>
/// <param name="IsSupplier">Has the partner role of subtype supplier.</param>
/// <param name="IsAgent">Has the partner role of subtype agent.</param>
/// <param name="Compliance">PER-6: the client's compliance status.</param>
public sealed record PartySummary(
    long Id, PartyType Type, string DisplayName, string? Unp, bool IsClient, bool IsSupplier, bool IsAgent, ClientComplianceStatus Compliance);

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
public sealed record GetPartySnapshots(IReadOnlyList<long> Ids, long ViewerUnitId, string ViewerUnitPath);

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
    ClientComplianceStatus Compliance);

/// <param name="DocumentType">Code in the dictionary <c>document-types</c>.</param>
public sealed record PersonSnapshot(string LastName, string FirstName, string? MiddleName, DateOnly BirthDate, string DocumentType, string DocumentNumber);

public sealed record OrganizationSnapshot(string Name, string LegalForm, string? HeadName);

/// <param name="Kind"><c>Legal</c>, <c>Actual</c> or <c>Residence</c>.</param>
public sealed record AddressSnapshot(string Kind, string CountryCode, string City, string Line, string? PostalCode);

public sealed record BankAccountSnapshot(string Iban, string CurrencyCode, string BankBic);

/// <param name="Kind"><c>Phone</c> or <c>Email</c>.</param>
public sealed record ContactSnapshot(string Kind, string Value);
