using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Queries;

/// <summary>Wolverine handlers for the cross-module party queries.</summary>
public static class PartyQueryHandler
{
    /// <summary>ORG-4: the visibility filter applies with the caller's unit, passed in the query.</summary>
    public static async Task<PartySummaries> Handle(GetPartySummaries query, PartiesDbContext db, CancellationToken ct)
    {
        var parties = await LoadAsync(db, query.Ids, query.ViewerUnitId, query.ViewerUnitPath, ct);
        return new PartySummaries(parties
            .Select(p => new PartySummary(
                p.Id,
                (PartyType)p.Kind,
                p.DisplayName,
                p.Unp,
                p.HasRole(PartyRoleKind.Client),
                p.Roles.Contains(new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)),
                p.Roles.Contains(new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent)),
                (ClientComplianceStatus)p.Compliance))
            .ToList());
    }

    /// <summary>CTR-1: the full cards for a contract snapshot, with the caller's visibility (ORG-4).</summary>
    public static async Task<PartySnapshots> Handle(GetPartySnapshots query, PartiesDbContext db, CancellationToken ct)
    {
        var parties = await LoadAsync(db, query.Ids, query.ViewerUnitId, query.ViewerUnitPath, ct);
        return new PartySnapshots(parties.Select(ToSnapshot).ToList());
    }

    internal static PartySnapshot ToSnapshot(Party p) => new(
        p.Id,
        (PartyType)p.Kind,
        p.DisplayName,
        p.Unp,
        p.Person is { } person
            ? new PersonSnapshot(person.LastName, person.FirstName, person.MiddleName, person.BirthDate, person.DocumentType, person.DocumentNumber)
            : null,
        p.Organization is { } organization ? new OrganizationSnapshot(organization.Name, organization.LegalForm, organization.HeadName) : null,
        p.Addresses.Select(a => new AddressSnapshot(a.Kind.ToString(), a.CountryCode, a.City, a.Line, a.PostalCode)).ToList(),
        p.BankAccounts.Select(a => new BankAccountSnapshot(a.Iban, a.CurrencyCode, a.BankBic)).ToList(),
        p.Contacts.Select(c => new ContactSnapshot(c.Kind.ToString(), c.Value)).ToList(),
        (ClientComplianceStatus)p.Compliance);

    private static async Task<List<Party>> LoadAsync(PartiesDbContext db, IReadOnlyList<long> ids, long unitId, string unitPath, CancellationToken ct)
    {
        db.ViewAs(unitId, new LTree(unitPath));
        var distinct = ids.Distinct().ToList();
        return await db.Parties.AsNoTracking().Where(p => distinct.Contains(p.Id)).ToListAsync(ct);
    }
}
