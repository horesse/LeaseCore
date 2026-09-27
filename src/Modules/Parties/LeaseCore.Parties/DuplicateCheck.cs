using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties;

/// <summary>
/// PER-5 and ORG-7: duplicates are searched across the whole tenant, but the answer names only the
/// unit that already serves the party, never the party's data.
/// </summary>
[SystemHandler("Duplicate check must see parties of every unit; it returns only the owning unit's name.")]
internal sealed class DuplicateCheck(PartiesDbContext db)
{
    public async Task<string?> FindServingUnitAsync(string? unp, string? documentType, string? documentNumber, long? exceptPartyId, CancellationToken ct) =>
        (await FindAsync(unp, documentType, documentNumber, exceptPartyId, ct))?.UnitName;

    /// <summary>The existing party's id and the name of the unit serving it; the caller decides what it may show.</summary>
    public async Task<(long PartyId, string UnitName)?> FindAsync(
        string? unp, string? documentType, string? documentNumber, long? exceptPartyId, CancellationToken ct)
    {
        var query = db.Parties.IgnoreQueryFilters().Where(p => p.Id != exceptPartyId);

        var found = !string.IsNullOrWhiteSpace(unp)
            ? await query.Where(p => p.Unp == unp.Trim().ToUpperInvariant()).Select(p => new { p.Id, p.OwnerUnitId }).FirstOrDefaultAsync(ct)
            : null;

        if (found is null && !string.IsNullOrWhiteSpace(documentType) && !string.IsNullOrWhiteSpace(documentNumber))
        {
            var number = documentNumber.Trim().ToUpperInvariant();
            found = await query
                .Where(p => p.Person!.DocumentType == documentType && p.Person.DocumentNumber == number)
                .Select(p => new { p.Id, p.OwnerUnitId })
                .FirstOrDefaultAsync(ct);
        }

        if (found is null)
        {
            return null;
        }

        var name = await db.OrgUnits.Where(u => u.Id == found.OwnerUnitId).Select(u => u.Name).SingleAsync(ct);
        return (found.Id, name);
    }
}
