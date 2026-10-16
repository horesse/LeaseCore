using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LeaseCore.Platform.Api.Backups;

/// <summary>
/// Drops what restores left past their keeping (docs/operations.md, «Восстановление на момент времени»): the copy raised
/// beside, or the database a replacement replaced. Never a database a company works on: the catalog is checked first.
/// </summary>
public static class PurgeRestoreLeftoversHandler
{
    public static async Task Handle(PurgeRestoreLeftovers message, PlatformDbContext db, ClusterDatabases clusters, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var now = clock.GetUtcNow();
        var due = await db.Restores.Where(r => r.Step == RestoreStep.Done && r.PurgedAt == null && r.KeepUntil < now).ToListAsync(ct);
        var used = (await db.Tenants.AsNoTracking().Select(t => new { t.Cluster, t.Database }).ToListAsync(ct))
            .Select(t => (t.Cluster, t.Database)).ToHashSet();
        foreach (var restore in due)
        {
            if (used.Contains((restore.Cluster, restore.Leftover)))
            {
                // A later restore or move made it a company's database again.
                restore.PurgedAt = now;
                continue;
            }

            try
            {
                await clusters.DropAsync(restore.Cluster, restore.Leftover, ct);
            }
            catch (NpgsqlException)
            {
                // The cluster does not answer: the next day's run drops it.
                continue;
            }

            restore.PurgedAt = now;
            db.Journal.Add(JournalEntry.Write(now, "platform", restore.TenantId, "tenant.restore.purged", $"База {restore.Leftover} на кластере {restore.Cluster} удалена: срок хранения после восстановления истёк"));
        }
    }
}
