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
        db.ViewAs(query.ViewerUnitId, new LTree(query.ViewerUnitPath));
        var ids = query.Ids.Distinct().ToList();
        var parties = await db.Parties.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return new PartySummaries(parties
            .Select(p => new PartySummary(
                p.Id,
                (PartyType)p.Kind,
                p.DisplayName,
                p.Unp,
                p.HasRole(PartyRoleKind.Client),
                p.Roles.Contains(new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)),
                p.Roles.Contains(new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent))))
            .ToList());
    }
}
