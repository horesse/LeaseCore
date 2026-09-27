using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace LeaseCore.Parties.Handlers;

/// <summary>
/// ORG-11: the records have moved, so the users of the moved units may now get the new path: the cached units are
/// dropped and the next request reads them again. The open assignments of the employees follow the tree too; closed
/// ones say where the employee was then.
/// </summary>
public static class UnitMoveCompletedHandler
{
    public static async Task HandleAsync(UnitMoveCompleted message, PartiesDbContext db, HybridCache cache, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var (from, to) = (message.From, message.To);
        await db.Database.ExecuteSqlAsync(
            $"""
             update parties.employee_assignments
             set unit_path = case when unit_path = {from}::ltree then {to}::ltree else {to}::ltree || subpath(unit_path, nlevel({from}::ltree)) end
             where "to" is null and unit_path <@ {from}::ltree
             """,
            ct);

        var move = await db.UnitMoves.OrderByDescending(m => m.Id).FirstOrDefaultAsync(m => m.FromPath == from && m.ToPath == to, ct);
        if (move is not null && move.Complete(message.Records, clock.GetUtcNow()))
        {
            await db.SaveChangesAsync(ct);
        }

        await cache.RemoveByTagAsync(UserUnitDirectory.Tag, ct);
    }
}
