using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties;

/// <summary>
/// The responsible employees of parties (design P4, P7): their names for a card and a register, and whether one still
/// works; and the partner who brought a client (design P8). A party's manager or its partner may sit in a unit the
/// caller does not see (a head office manager of a branch client, an agent bringing a client), so the lookup reads
/// past the visibility filter and returns only the name.
/// </summary>
[SystemHandler("The manager and the introducing partner of a visible party are named even when their own unit is not visible to the caller.")]
public sealed class Managers(PartiesDbContext db)
{
    /// <summary>The names by employee id.</summary>
    public async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<long>().Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        return await (from e in db.Employees.IgnoreQueryFilters().AsNoTracking()
                      join p in db.Parties.IgnoreQueryFilters().AsNoTracking() on e.PartyId equals p.Id
                      where wanted.Contains(e.Id)
                      select new { e.Id, p.DisplayName })
            .ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
    }

    /// <summary>The employee works on <paramref name="today"/>: hired and not dismissed.</summary>
    public Task<bool> WorksAsync(long employeeId, DateOnly today, CancellationToken ct) =>
        db.Employees.IgnoreQueryFilters().AnyAsync(e => e.Id == employeeId && (e.DismissedOn == null || e.DismissedOn > today), ct);

    /// <summary>The name of the partner, or <see langword="null"/> when the party is not a partner.</summary>
    public async Task<string?> PartnerNameAsync(long partyId, CancellationToken ct)
    {
        var party = await db.Parties.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(p => p.Id == partyId, ct);
        return party is not null && party.HasRole(PartyRoleKind.Partner) ? party.DisplayName : null;
    }
}
