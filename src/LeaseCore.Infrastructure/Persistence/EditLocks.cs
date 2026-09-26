using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// APP-7, CTR-8: a pessimistic edit lock on one record, e.g. <c>application:42</c>. It is a row in the module's own
/// schema, not a Redis key: the API does not connect to Redis, and a row is seen by every API instance, survives a
/// restart and needs no second store in tests. A lock expires after <see cref="EditLocks.Ttl"/> unless its holder
/// extends it; anyone who may edit the record can take it over by force.
/// </summary>
public sealed class EditLock
{
    public string Resource { get; set; } = null!;

    public string HolderId { get; set; } = null!;

    public string HolderName { get; set; } = null!;

    public DateTimeOffset AcquiredAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <param name="Mine">The caller holds it.</param>
public sealed record EditLockState(string HolderName, DateTimeOffset AcquiredAt, DateTimeOffset ExpiresAt, bool Mine);

public static class EditLocks
{
    /// <summary>How long a lock lives without a heartbeat. The web app extends it every minute while the form is open.</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    public static void MapEditLocks(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<EditLock>(b =>
        {
            b.ToTable("edit_locks");
            b.HasKey(l => l.Resource);
            b.Property(l => l.Resource).HasMaxLength(100);
            b.Property(l => l.HolderId).HasMaxLength(100);
            b.Property(l => l.HolderName).HasMaxLength(200);
        });
    }

    /// <summary>The lock in force, or <c>null</c> when nobody holds one.</summary>
    public static async Task<EditLockState?> GetAsync(ModuleDbContext db, string resource, string? callerId, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var row = await db.Set<EditLock>().AsNoTracking().SingleOrDefaultAsync(l => l.Resource == resource && l.ExpiresAt > now, ct);
        return row is null ? null : State(row, callerId);
    }

    /// <summary>
    /// Takes or extends the lock. When someone else holds it, nothing changes and their lock is returned
    /// (<see cref="EditLockState.Mine"/> is false); with <paramref name="force"/> the caller takes it over.
    /// </summary>
    public static async Task<EditLockState> AcquireAsync(
        ModuleDbContext db, string resource, string holderId, string holderName, DateTimeOffset now, bool force, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var expires = now + Ttl;

        // One statement, so two people opening the form at once cannot both get the lock.
        // The schema is the module's own constant, not input; the values go as parameters.
        var sql = $$"""
                INSERT INTO "{{db.Schema}}".edit_locks (resource, holder_id, holder_name, acquired_at, expires_at)
                VALUES ({0}, {1}, {2}, {3}, {4})
                ON CONFLICT (resource) DO UPDATE SET
                    holder_id = excluded.holder_id,
                    holder_name = excluded.holder_name,
                    acquired_at = CASE WHEN edit_locks.holder_id = excluded.holder_id AND edit_locks.expires_at > excluded.acquired_at
                                       THEN edit_locks.acquired_at ELSE excluded.acquired_at END,
                    expires_at = excluded.expires_at
                WHERE edit_locks.holder_id = excluded.holder_id OR edit_locks.expires_at <= excluded.acquired_at OR {5}
                RETURNING holder_id AS "Value"
                """;
        _ = await db.Database.SqlQueryRaw<string>(
                sql,
                resource, holderId, holderName, now, expires, force)
            .ToListAsync(ct);
        var row = await db.Set<EditLock>().AsNoTracking().SingleAsync(l => l.Resource == resource, ct);
        return State(row, holderId);
    }

    /// <summary>Releases the caller's own lock; a lock of someone else stays.</summary>
    public static Task ReleaseAsync(ModuleDbContext db, string resource, string holderId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Set<EditLock>().Where(l => l.Resource == resource && l.HolderId == holderId).ExecuteDeleteAsync(ct);
    }

    /// <summary>A save is refused while someone else holds the lock.</summary>
    public static async Task EnsureNotLockedByOtherAsync(ModuleDbContext db, string resource, string? callerId, DateTimeOffset now, CancellationToken ct)
    {
        if (await GetAsync(db, resource, callerId, now, ct) is { Mine: false } other)
        {
            throw new ConflictException(
                $"Сейчас редактирует {other.HolderName}: изменения не сохранены. Дождитесь окончания правки или снимите блокировку.");
        }
    }

    private static EditLockState State(EditLock row, string? callerId) =>
        new(row.HolderName, row.AcquiredAt, row.ExpiresAt, callerId is not null && row.HolderId == callerId);
}
