using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using Microsoft.EntityFrameworkCore;
using LeaseCore.Platform.Contracts;
using Npgsql;
using Wolverine;

namespace LeaseCore.Platform.Api.Backups;

/// <summary>A day's sweep of what moves and restores left behind past their keeping (<see cref="BackupOptions.KeepDays"/>).</summary>
public sealed record PurgeLeftovers;

/// <summary>
/// Drops what moves and restores left past their keeping (docs/operations.md, «Что остаётся после переноса и
/// восстановления»): the source database of a move, read-only since the switch; the copy a restore raised beside, or the
/// database a replacement replaced. Never a database a company works on: the catalog is checked first.
/// </summary>
public static class PurgeLeftoversHandler
{
    public static async Task<OutgoingMessages> Handle(PurgeLeftovers message, PlatformDbContext db, ClusterDatabases clusters, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var now = clock.GetUtcNow();
        var used = await Leftovers.UsedAsync(db, ct);
        var cleanups = new OutgoingMessages();
        foreach (var move in await db.Moves.Where(m => m.Step == MoveStep.Done && m.PurgedAt == null && m.KeepUntil < now).ToListAsync(ct))
        {
            await Leftovers.DropMoveSourceAsync(db, clusters, move, used, "platform", "срок хранения после переноса истёк", now, cleanups, ct);
        }

        foreach (var restore in await db.Restores.Where(r => r.Step == RestoreStep.Done && r.PurgedAt == null && r.KeepUntil < now).ToListAsync(ct))
        {
            await Leftovers.DropRestoreLeftoverAsync(db, clusters, restore, used, "platform", "срок хранения после восстановления истёк", now, ct);
        }

        return cleanups;
    }
}

/// <summary>The databases moves and restores leave behind, and their dropping: by the day's sweep, by hand, with a deleted company.</summary>
public static class Leftovers
{
    /// <summary>The databases companies work on, by cluster: a leftover among them is a company's again (a later move or restore).</summary>
    public static async Task<HashSet<(string Cluster, string Database)>> UsedAsync(PlatformDbContext db, CancellationToken ct) =>
        (await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).Select(t => new { t.Cluster, t.Database }).ToListAsync(ct))
        .Select(t => (t.Cluster, t.Database)).ToHashSet();

    /// <summary>
    /// Drops the source of a finished move and asks LeaseCore to remove the company's files and index at the source's
    /// places of data (<see cref="TenantSiteCleanupRequested"/>, into <paramref name="cleanups"/>); LeaseCore keeps the
    /// places the company still uses. <see langword="false"/> when its cluster does not answer (the next sweep tries again).
    /// </summary>
    public static async Task<bool> DropMoveSourceAsync(
        PlatformDbContext db, ClusterDatabases clusters, TenantMove move, HashSet<(string Cluster, string Database)> used, string by, string why,
        DateTimeOffset now, OutgoingMessages cleanups, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cleanups);
        ArgumentNullException.ThrowIfNull(move);
        ArgumentNullException.ThrowIfNull(used);
        if (!used.Contains((move.FromCluster, move.Database)))
        {
            try
            {
                await clusters.DropAsync(move.FromCluster, move.Database, ct);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                return false;
            }

            db.Journal.Add(JournalEntry.Write(now, by, move.TenantId, "tenant.move.purged", $"Старая база {move.Database} на кластере {move.FromCluster} удалена: {why}"));
        }

        var bucket = await db.Tenants.AsNoTracking().Where(t => t.Id == move.TenantId).Select(t => t.Bucket).SingleAsync(ct);
        cleanups.Add(new TenantSiteCleanupRequested(move.TenantId, bucket, move.FromCluster));
        move.PurgedAt = now;
        return true;
    }

    /// <summary>Drops what a finished restore left; <see langword="false"/> when its cluster does not answer.</summary>
    public static async Task<bool> DropRestoreLeftoverAsync(
        PlatformDbContext db, ClusterDatabases clusters, TenantRestore restore, HashSet<(string Cluster, string Database)> used, string by, string why,
        DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(restore);
        ArgumentNullException.ThrowIfNull(used);
        if (!used.Contains((restore.Cluster, restore.Leftover)))
        {
            try
            {
                await clusters.DropAsync(restore.Cluster, restore.Leftover, ct);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
            {
                return false;
            }

            db.Journal.Add(JournalEntry.Write(now, by, restore.TenantId, "tenant.restore.purged", $"База {restore.Leftover} на кластере {restore.Cluster} удалена: {why}"));
        }

        restore.PurgedAt = now;
        return true;
    }
}
