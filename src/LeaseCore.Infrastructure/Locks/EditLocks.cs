using System.Collections.Concurrent;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LeaseCore.Infrastructure.Locks;

/// <summary>
/// APP-7, CTR-8: a pessimistic edit lock on one record, e.g. <c>application:42</c>. It is a row in the <c>locks</c>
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

/// <summary>
/// Takes, extends and releases edit locks. Each call is one statement on a connection of its own, outside the caller's
/// transaction: a lock is not part of the record it guards, and an endpoint that changes a Marten stream or a DbContext
/// keeps exactly one transaction of its own (docs/marten.md).
/// </summary>
public sealed class EditLocks(CurrentTenant tenant) : IAsyncDisposable
{
    /// <summary>How long a lock lives without a heartbeat. The web app extends it every minute while the form is open.</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    // The locks of each tenant are in the tenant's database.
    private readonly ConcurrentDictionary<string, NpgsqlDataSource> _dataSources = new(StringComparer.Ordinal);

    private NpgsqlDataSource DataSource
    {
        get
        {
            var current = tenant.Required;
            return _dataSources.GetOrAdd(current.Id, _ => NpgsqlDataSource.Create(current.ConnectionString));
        }
    }

    /// <summary>The lock in force, or <c>null</c> when nobody holds one.</summary>
    public async Task<EditLockState?> GetAsync(string resource, string? callerId, DateTimeOffset now, CancellationToken ct)
    {
        await using var command = DataSource.CreateCommand(
            "select holder_id, holder_name, acquired_at, expires_at from locks.edit_locks where resource = $1 and expires_at > $2");
        command.Parameters.Add(new NpgsqlParameter { Value = resource });
        command.Parameters.Add(new NpgsqlParameter { Value = now });
        return await ReadAsync(command, callerId, ct);
    }

    /// <summary>
    /// Takes or extends the lock. When someone else holds it, nothing changes and their lock is returned
    /// (<see cref="EditLockState.Mine"/> is false); with <paramref name="force"/> the caller takes it over.
    /// </summary>
    public async Task<EditLockState> AcquireAsync(string resource, string holderId, string holderName, DateTimeOffset now, bool force, CancellationToken ct)
    {
        // One statement, so two people opening the form at once cannot both get the lock. The row in force comes back
        // whoever holds it: the upsert's own when it took the lock, the other holder's when the WHERE refused it.
        await using var command = DataSource.CreateCommand("""
            with taken as (
                insert into locks.edit_locks (resource, holder_id, holder_name, acquired_at, expires_at)
                values ($1, $2, $3, $4, $5)
                on conflict (resource) do update set
                    holder_id = excluded.holder_id,
                    holder_name = excluded.holder_name,
                    acquired_at = case when edit_locks.holder_id = excluded.holder_id and edit_locks.expires_at > excluded.acquired_at
                                       then edit_locks.acquired_at else excluded.acquired_at end,
                    expires_at = excluded.expires_at
                where edit_locks.holder_id = excluded.holder_id or edit_locks.expires_at <= excluded.acquired_at or $6
                returning holder_id, holder_name, acquired_at, expires_at)
            select holder_id, holder_name, acquired_at, expires_at from taken
            union all
            select holder_id, holder_name, acquired_at, expires_at from locks.edit_locks
            where resource = $1 and not exists (select 1 from taken)
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = resource });
        command.Parameters.Add(new NpgsqlParameter { Value = holderId });
        command.Parameters.Add(new NpgsqlParameter { Value = holderName });
        command.Parameters.Add(new NpgsqlParameter { Value = now });
        command.Parameters.Add(new NpgsqlParameter { Value = now + Ttl });
        command.Parameters.Add(new NpgsqlParameter { Value = force });
        return await ReadAsync(command, holderId, ct) ?? throw new InvalidOperationException($"The lock {resource} vanished while it was taken.");
    }

    /// <summary>Releases the caller's own lock; a lock of someone else stays.</summary>
    public async Task ReleaseAsync(string resource, string holderId, CancellationToken ct)
    {
        await using var command = DataSource.CreateCommand("delete from locks.edit_locks where resource = $1 and holder_id = $2");
        command.Parameters.Add(new NpgsqlParameter { Value = resource });
        command.Parameters.Add(new NpgsqlParameter { Value = holderId });
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>A save is refused while someone else holds the lock.</summary>
    public async Task EnsureNotLockedByOtherAsync(string resource, string? callerId, DateTimeOffset now, CancellationToken ct)
    {
        if (await GetAsync(resource, callerId, now, ct) is { Mine: false } other)
        {
            throw new ConflictException(
                $"Сейчас редактирует {other.HolderName}: изменения не сохранены. Дождитесь окончания правки или снимите блокировку.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var dataSource in _dataSources.Values)
        {
            await dataSource.DisposeAsync();
        }
    }

    private static async Task<EditLockState?> ReadAsync(NpgsqlCommand command, string? callerId, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var holder = reader.GetString(0);
        return new EditLockState(
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            callerId is not null && holder == callerId);
    }
}

public static class EditLockModel
{
    /// <summary>The table of <see cref="EditLocks"/>: its migrations live with <see cref="EditLocksDbContext"/>.</summary>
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
}
