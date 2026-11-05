using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <summary>
/// ORG-13: the client's card for every employee, whatever unit serves the client. The fields are a closed list (the
/// view <c>parties.client_directory</c>); <paramref name="Own"/> says the caller also sees the full card (ORG-4).
/// </summary>
public sealed record ClientCardDto(
    long Id, PartyKind Kind, string Name, string? Unp, bool ChecksPassed, bool ViaPartner, long UnitId, string UnitName, bool Own);

public sealed record ClientDirectoryPage(IReadOnlyList<ClientCardDto> Items, int Total, int Page, int PageSize);

/// <summary>
/// ORG-13: all clients of the company for every employee, as cards: who the client is and which unit serves them. The
/// full card, contracts and documents stay with the serving unit and the units above it (ORG-4). Partners have no
/// directory: they see the clients they brought in (ORG-8).
/// </summary>
[Tags("Parties")]
public static class ClientDirectoryEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/parties/directory")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<ClientDirectoryPage> List(
        PartiesDbContext db, UnitScope scope, string? search, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 20, 1, 200);
        var number = Math.Max(page ?? 1, 1);
        var query = db.ClientDirectory.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => EF.Functions.ILike(c.Name, $"%{term}%") || c.Unp == term.ToUpperInvariant());
        }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Skip((number - 1) * size).Take(size).ToListAsync(ct);
        var units = await UnitNamesAsync(db, rows.Select(r => r.UnitId), ct);
        return new ClientDirectoryPage(rows.Select(r => ToDto(r, units, scope)).ToList(), total, number, size);
    }

    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/card")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<ClientCardDto>, NotFound>> Card(long id, PartiesDbContext db, UnitScope scope, CancellationToken ct)
    {
        var row = await db.ClientDirectory.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (row is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(ToDto(row, await UnitNamesAsync(db, [row.UnitId], ct), scope));
    }

    private static ClientCardDto ToDto(Directory.ClientDirectoryRow row, IReadOnlyDictionary<long, string> units, UnitScope scope) => new(
        row.Id, row.Kind, row.Name, row.Unp, row.ChecksPassed, row.ViaPartner, row.UnitId, units.GetValueOrDefault(row.UnitId, string.Empty),
        scope.Sees(Permissions.PartyRead, row.UnitPath));

    private static async Task<IReadOnlyDictionary<long, string>> UnitNamesAsync(PartiesDbContext db, IEnumerable<long> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        return await db.OrgUnits.AsNoTracking().Where(u => wanted.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
    }
}
