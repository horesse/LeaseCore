using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Masking;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>
/// CMN-3: writes an <see cref="AuditEntry"/> per added, changed or deleted record of a module DbContext into
/// <c>audit.entries</c>, in the transaction of the change. A save outside a transaction gets one from here, so the change
/// and its audit commit or roll back together. <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> and raw SQL are not seen:
/// modules change audited records through the change tracker only.
/// </summary>
public sealed class AuditInterceptor(IHttpContextAccessor httpContextAccessor, TimeProvider clock) : SaveChangesInterceptor
{
    public const string SystemUser = "system";

    /// <summary>Longer text is cut: the journal shows what changed, it is not a copy of the data.</summary>
    private const int MaxValueLength = 500;

    private readonly ConditionalWeakTable<DbContext, PendingAudit> _pending = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && Collect(context) is { } pending)
        {
            pending.Transaction = context.Database.CurrentTransaction is null ? context.Database.BeginTransaction() : null;
            _pending.AddOrUpdate(context, pending);
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && Collect(context) is { } pending)
        {
            pending.Transaction = context.Database.CurrentTransaction is null ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
            _pending.AddOrUpdate(context, pending);
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            using var transaction = pending.Transaction;
            var (sql, parameter) = InsertCommand(context, pending, (entity, id) => FindOwnerPath(context, entity, id));
            context.Database.ExecuteSqlRaw(sql, parameter);
            transaction?.Commit();
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is { } context && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            await using var transaction = pending.Transaction;
            var paths = new Dictionary<(IEntityType, long), string?>();
            foreach (var (entity, id) in pending.Records.Where(r => r.OwnerUnitPath is null).Select(RootOf).OfType<(IEntityType, long)>().Distinct())
            {
                paths[(entity, id)] = await FindOwnerPathAsync(context, entity, id, cancellationToken);
            }

            var (sql, parameter) = InsertCommand(context, pending, (entity, id) => paths[(entity, id)]);
            await context.Database.ExecuteSqlRawAsync(sql, [parameter], cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => Abandon(eventData?.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default) =>
        AbandonAsync(eventData?.Context);

    public override void SaveChangesCanceled(DbContextEventData eventData) => Abandon(eventData?.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default) =>
        AbandonAsync(eventData?.Context);

    private void Abandon(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            pending.Transaction?.Dispose();
        }
    }

    private async Task AbandonAsync(DbContext? context)
    {
        if (context is not null && _pending.TryGetValue(context, out var pending))
        {
            _pending.Remove(context);
            if (pending.Transaction is { } transaction)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Takes what is about to be saved. Changed and deleted values are read now, before the save accepts them; added
    /// records are read after it, when their keys are known.
    /// </summary>
    private PendingAudit? Collect(DbContext context)
    {
        if (context.ChangeTracker.AutoDetectChangesEnabled)
        {
            context.ChangeTracker.DetectChanges();
        }

        var records = new List<PendingRecord>();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted) || !IsAudited(entry.Metadata))
            {
                continue;
            }

            var action = entry.State switch
            {
                EntityState.Added => AuditAction.Added,
                EntityState.Deleted => AuditAction.Deleted,
                _ => AuditAction.Modified,
            };
            var changes = action switch
            {
                AuditAction.Modified => ModifiedValues(entry),
                AuditAction.Deleted => [.. Values(entry.Properties, entry.ComplexProperties, prefix: null, original: true)],
                _ => null,
            };
            if (action == AuditAction.Modified && changes!.Count == 0)
            {
                continue;
            }

            // A deleted record is detached by the save, and its shadow keys go with it: read what is needed now.
            records.Add(action == AuditAction.Deleted
                ? new PendingRecord(entry, action, changes, Key(entry), Root(entry), Owner(entry))
                : new PendingRecord(entry, action, changes));
        }

        if (records.Count == 0)
        {
            return null;
        }

        var user = httpContextAccessor.HttpContext?.User;
        return new PendingAudit(
            records,
            clock.GetUtcNow(),
            user?.FindFirst("sub")?.Value ?? SystemUser,
            user?.FindFirst("name")?.Value ?? user?.FindFirst("preferred_username")?.Value,
            Correlation.Current(httpContextAccessor.HttpContext),
            httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString());
    }

    /// <summary>Hindsight history (property bags) and records marked <see cref="NotAuditedAttribute"/> are left out.</summary>
    public static bool IsAudited(IEntityType entityType)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        return !entityType.HasSharedClrType
            && entityType.ClrType != typeof(AuditEntry)
            && entityType.ClrType.GetCustomAttribute<NotAuditedAttribute>() is null;
    }

    private static List<AuditChange> ModifiedValues(EntityEntry entry)
    {
        var changes = new List<AuditChange>();
        AddModified(entry.Properties, entry.ComplexProperties, prefix: null, changes);
        return changes;
    }

    private static void AddModified(IEnumerable<PropertyEntry> properties, IEnumerable<ComplexPropertyEntry> complex, string? prefix, List<AuditChange> changes)
    {
        foreach (var property in properties)
        {
            if (property.IsModified && !property.Metadata.IsConcurrencyToken && !Equals(property.OriginalValue, property.CurrentValue)
                && Change(property.Metadata, prefix, property.OriginalValue, property.CurrentValue) is { } change)
            {
                changes.Add(change);
            }
        }

        foreach (var nested in complex)
        {
            if (nested.Metadata.IsCollection)
            {
                continue;
            }

            // A party's kind is fixed, so a nullable complex value (a person, an organization) never appears or goes.
            if (nested.CurrentValue is null)
            {
                continue;
            }

            AddModified(nested.Properties, nested.ComplexProperties, Path(prefix, nested.Metadata.Name), changes);
        }
    }

    private static IEnumerable<AuditChange> Values(IEnumerable<PropertyEntry> properties, IEnumerable<ComplexPropertyEntry> complex, string? prefix, bool original)
    {
        foreach (var property in properties)
        {
            var value = original ? property.OriginalValue : property.CurrentValue;
            if (value is not null && !property.Metadata.IsConcurrencyToken
                && Change(property.Metadata, prefix, original ? value : null, original ? null : value) is { } change)
            {
                yield return change;
            }
        }

        foreach (var nested in complex)
        {
            if (!nested.Metadata.IsCollection && nested.CurrentValue is not null)
            {
                foreach (var change in Values(nested.Properties, nested.ComplexProperties, Path(prefix, nested.Metadata.Name), original))
                {
                    yield return change;
                }
            }
        }
    }

    private static AuditChange? Change(IProperty property, string? prefix, object? old, object? current)
    {
        if (property.IsShadowProperty() && property.IsForeignKey())
        {
            return null;
        }

        var field = Path(prefix, property.Name);
        var mask = property.PropertyInfo?.GetCustomAttribute<SensitiveAttribute>() is { } sensitive ? sensitive.Mode : (MaskMode?)null;
        return field != "Person.DocumentNumber" && IsReadable(property)
            ? new AuditChange(field, Format(old), Format(current), mask)
            : new AuditChange(field, null, null, mask, Opaque: true);
    }

    private static string Path(string? prefix, string name) => prefix is null ? name : $"{prefix}.{name}";

    /// <summary>A value a person can read in one line; JSON columns and blobs are not.</summary>
    private static bool IsReadable(IProperty property)
    {
        if (property.GetColumnType() is { } column && column.StartsWith("json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateOnly)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeOnly) || type == typeof(Guid)
            || type == typeof(LTree) || type == typeof(long[]);
    }

    private static string? Format(object? value)
    {
        var text = value switch
        {
            null => null,
            string s => s,
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset t => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            DateTime t => t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            long[] ids => string.Join(", ", ids),
            IEnumerable => null,
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
        return text is { Length: > MaxValueLength } ? string.Concat(text.AsSpan(0, MaxValueLength), "…") : text;
    }

    /// <summary>Unit-owned records are their own root; parts and owned types name theirs; shared data has none.</summary>
    private static (IEntityType Entity, long Id)? RootOf(PendingRecord record) =>
        record.Action == AuditAction.Deleted ? record.DeletedRoot : Root(record.Entry);

    private static (IEntityType Entity, long Id)? Root(EntityEntry entry)
    {
        if (entry.Entity is IUnitScoped)
        {
            return Key(entry) is { } id ? (entry.Metadata, id) : null;
        }

        if (entry.Entity is IAuditedPart part)
        {
            var root = entry.Context.Model.FindEntityType(part.AuditRootType)
                ?? throw new InvalidOperationException($"{entry.Metadata.ClrType.Name}: audit root {part.AuditRootType.Name} is not in the model.");
            return (root, part.AuditRootId);
        }

        if (entry.Metadata.FindOwnership() is { } ownership && ownership.Properties is [var foreignKey]
            && entry.Property(foreignKey.Name).CurrentValue is long ownerId)
        {
            return (ownership.PrincipalEntityType, ownerId);
        }

        return null;
    }

    private static long? Key(EntityEntry entry) =>
        entry.Metadata.FindPrimaryKey()?.Properties is [var key] && entry.Property(key.Name).CurrentValue is long id ? id : null;

    private static string? Owner(EntityEntry entry) => entry.Entity is IUnitScoped scoped ? scoped.OwnerUnitPath.ToString() : null;

    private static string Name(DbContext context, IEntityType entity) =>
        $"{entity.GetSchema() ?? context.Model.GetDefaultSchema()}.{entity.ClrType.Name}";

    /// <summary>The owner unit of an aggregate root: from the tracker if it is there, else from its row (raw SQL is not filtered).</summary>
    private static string? TrackedOwnerPath(DbContext context, IEntityType entity, long id) => context.ChangeTracker.Entries()
        .Where(e => e.Metadata == entity && e.Entity is IUnitScoped && Key(e) == id)
        .Select(e => ((IUnitScoped)e.Entity).OwnerUnitPath.ToString())
        .FirstOrDefault();

    private static string? FindOwnerPath(DbContext context, IEntityType entity, long id) =>
        TrackedOwnerPath(context, entity, id) ?? (OwnerPathQuery(context, entity, id) is { } query ? query.AsEnumerable().FirstOrDefault() : null);

    private static async Task<string?> FindOwnerPathAsync(DbContext context, IEntityType entity, long id, CancellationToken ct) =>
        TrackedOwnerPath(context, entity, id)
        ?? (OwnerPathQuery(context, entity, id) is { } query ? (await query.ToListAsync(ct)).FirstOrDefault() : null);

    private static IQueryable<string>? OwnerPathQuery(DbContext context, IEntityType entity, long id)
    {
        if (!typeof(IUnitScoped).IsAssignableFrom(entity.ClrType) || entity.FindPrimaryKey()?.Properties is not [var key])
        {
            return null;
        }

        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema() ?? context.Model.GetDefaultSchema());
        var path = entity.FindProperty(nameof(IUnitScoped.OwnerUnitPath))!.GetColumnName(table)!;
        var sql = $"""select "{path}"::text as "Value" from "{table.Schema}"."{table.Name}" where "{key.GetColumnName(table)}" = @id""";
        return context.Database.SqlQueryRaw<string>(sql, new NpgsqlParameter("id", id));
    }

    private static (string Sql, NpgsqlParameter Rows) InsertCommand(DbContext context, PendingAudit pending, Func<IEntityType, long, string?> ownerPath)
    {
        var rows = pending.Records.Select(record =>
        {
            var entry = record.Entry;
            var root = RootOf(record);
            return new
            {
                occurred_at = pending.OccurredAt,
                user_id = pending.UserId,
                user_name = pending.UserName,
                correlation_id = pending.CorrelationId,
                ip_address = pending.IpAddress,
                entity = Name(context, entry.Metadata),
                entity_id = record.Action == AuditAction.Deleted ? record.DeletedKey : Key(entry),
                action = record.Action.ToString(),
                root_entity = root is { } r ? Name(context, r.Entity) : null,
                root_id = root?.Id,
                owner_unit_path = record.OwnerUnitPath ?? (root is { } o ? ownerPath(o.Entity, o.Id) : null),
                changes = record.Changes ?? [.. Values(entry.Properties, entry.ComplexProperties, prefix: null, original: false)],
            };
        }).ToList();

        const string sql = """
            insert into audit.entries
                (occurred_at, user_id, user_name, correlation_id, ip_address, entity, entity_id, action, root_entity, root_id, owner_unit_path, changes)
            select occurred_at, user_id, user_name, correlation_id, ip_address, entity, entity_id, action, root_entity, root_id, owner_unit_path::ltree, changes
            from jsonb_to_recordset(@rows) as r(
                occurred_at timestamptz, user_id text, user_name text, correlation_id text, ip_address text, entity text, entity_id bigint, action text,
                root_entity text, root_id bigint, owner_unit_path text, changes jsonb)
            """;
        return (sql, new NpgsqlParameter("rows", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(rows, AuditJson.Options) });
    }

    private sealed record PendingRecord(
        EntityEntry Entry,
        AuditAction Action,
        List<AuditChange>? Changes,
        long? DeletedKey = null,
        (IEntityType Entity, long Id)? DeletedRoot = null,
        string? OwnerUnitPath = null);

    private sealed record PendingAudit(
        List<PendingRecord> Records, DateTimeOffset OccurredAt, string UserId, string? UserName, string? CorrelationId, string? IpAddress)
    {
        public IDbContextTransaction? Transaction { get; set; }
    }
}
