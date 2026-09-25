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
    public async Task<string?> FindServingUnitAsync(string? unp, string? documentType, string? documentNumber, long? exceptPartyId, CancellationToken ct)
    {
        var query = db.Parties.IgnoreQueryFilters().Where(p => p.Id != exceptPartyId);

        long? unitId = null;
        if (!string.IsNullOrWhiteSpace(unp))
        {
            var normalized = unp.Trim().ToUpperInvariant();
            unitId = await query.Where(p => p.Unp == normalized).Select(p => (long?)p.OwnerUnitId).FirstOrDefaultAsync(ct);
        }

        if (unitId is null && !string.IsNullOrWhiteSpace(documentType) && !string.IsNullOrWhiteSpace(documentNumber))
        {
            var number = documentNumber.Trim().ToUpperInvariant();
            unitId = await query
                .Where(p => p.Person!.DocumentType == documentType && p.Person.DocumentNumber == number)
                .Select(p => (long?)p.OwnerUnitId)
                .FirstOrDefaultAsync(ct);
        }

        return unitId is null
            ? null
            : await db.OrgUnits.Where(u => u.Id == unitId).Select(u => u.Name).SingleAsync(ct);
    }
}
