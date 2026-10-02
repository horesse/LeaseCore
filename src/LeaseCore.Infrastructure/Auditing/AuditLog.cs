using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Masking;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>An audit entry as the API gives it: sensitive values already masked for the caller (ORG-9).</summary>
public sealed record AuditEntryDto(
    long Id,
    DateTimeOffset OccurredAt,
    string UserId,
    string? UserName,
    string? CorrelationId,
    string Entity,
    long? EntityId,
    AuditAction Action,
    string? RootEntity,
    long? RootId,
    IReadOnlyList<AuditChange> Changes);

public sealed record AuditPage(IReadOnlyList<AuditEntryDto> Items, int Total, int Page, int PageSize);

/// <param name="Entity">Exact entity name, e.g. <c>contracts.Contract</c>; with <paramref name="EntityId"/> also finds its parts.</param>
/// <param name="User">Part of the user's name or the exact subject.</param>
/// <param name="From">First local day, inclusive.</param>
/// <param name="To">Last local day, inclusive.</param>
public sealed record AuditFilter(
    string? Entity = null, long? EntityId = null, string? User = null, string? CorrelationId = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// CMN-3: reads the audit journal. The journal shows an employee the entries of shared data and of records owned by
/// their unit and below, like the records themselves (ORG-4); history of one aggregate is read after the caller has
/// been shown the aggregate itself.
/// </summary>
public sealed class AuditLog(AuditDbContext db, UnitScope scope, SensitiveDataMasking masking, TimeProvider clock)
{
    /// <summary>
    /// Every entry of an aggregate and its parts, newest first. The caller must have checked that the aggregate is
    /// visible: this does not filter by unit.
    /// </summary>
    public async Task<IReadOnlyList<AuditEntryDto>> ForRootAsync(string rootEntity, long rootId, CancellationToken ct)
    {
        var entries = await db.Entries.AsNoTracking()
            .Where(e => e.RootEntity == rootEntity && e.RootId == rootId)
            .OrderByDescending(e => e.Id)
            .Take(500)
            .ToListAsync(ct);
        return entries.Select(ToDto).ToList();
    }

    public async Task<AuditPage> SearchAsync(AuditFilter filter, int page, int pageSize, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        LTree[] paths = [.. scope.Paths];
        var query = db.Entries.AsNoTracking().Where(e => e.OwnerUnitPath == null || paths.Any(p => p.IsAncestorOf(e.OwnerUnitPath.Value)));
        if (!string.IsNullOrWhiteSpace(filter.Entity))
        {
            var entity = filter.Entity.Trim();
            query = filter.EntityId is { } id
                ? query.Where(e => (e.Entity == entity && e.EntityId == id) || (e.RootEntity == entity && e.RootId == id))
                : query.Where(e => e.Entity == entity || e.RootEntity == entity);
        }

        if (!string.IsNullOrWhiteSpace(filter.User))
        {
            var user = filter.User.Trim();
            query = query.Where(e => e.UserId == user || EF.Functions.ILike(e.UserName!, $"%{user}%"));
        }

        if (!string.IsNullOrWhiteSpace(filter.CorrelationId))
        {
            var correlation = filter.CorrelationId.Trim();
            query = query.Where(e => e.CorrelationId == correlation);
        }

        if (filter.From is { } from)
        {
            var start = LocalMidnight(from);
            query = query.Where(e => e.OccurredAt >= start);
        }

        if (filter.To is { } to)
        {
            var end = LocalMidnight(to.AddDays(1));
            query = query.Where(e => e.OccurredAt < end);
        }

        var size = Math.Clamp(pageSize, 1, 200);
        var current = Math.Max(page, 1);
        var total = await query.CountAsync(ct);
        var entries = await query.OrderByDescending(e => e.Id).Skip((current - 1) * size).Take(size).ToListAsync(ct);
        return new AuditPage(entries.Select(ToDto).ToList(), total, current, size);
    }

    private DateTimeOffset LocalMidnight(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, clock.LocalTimeZone.GetUtcOffset(local)).ToUniversalTime();
    }

    private AuditEntryDto ToDto(AuditEntry e) => new(
        e.Id,
        e.OccurredAt,
        e.UserId,
        e.UserName,
        e.CorrelationId,
        e.Entity,
        e.EntityId,
        e.Action,
        e.RootEntity,
        e.RootId,
        masking.CanRead ? e.Changes : e.Changes.Select(Masked).ToList());

    private static AuditChange Masked(AuditChange change) => change.Mask is { } mode
        ? change with { Old = change.Old is null ? null : Mask.Apply(change.Old, mode), New = change.New is null ? null : Mask.Apply(change.New, mode) }
        : change;
}
