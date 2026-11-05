using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Masking;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>An audit entry as the API gives it: sensitive values already masked for the caller (ORG-9).</summary>
/// <param name="Section">Design A10: the part of the system it is about.</param>
/// <param name="What">«Договор изменён», «Вход в систему».</param>
/// <param name="Detail">The record and a few of its changes, as masked as <paramref name="Changes"/>.</param>
/// <param name="IpAddress">Where the request came from; <c>null</c> for jobs and messages.</param>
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
    IReadOnlyList<AuditChange> Changes,
    AuditSection Section,
    string What,
    string Detail,
    string? IpAddress);

/// <summary>Design A10, the filter «Кто»: someone who changed something.</summary>
public sealed record AuditUserDto(string UserId, string? UserName);

public sealed record AuditPage(IReadOnlyList<AuditEntryDto> Items, int Total, int Page, int PageSize);

/// <param name="Entity">Exact entity name, e.g. <c>contracts.Contract</c>; with <paramref name="EntityId"/> also finds its parts.</param>
/// <param name="User">Part of the user's name or the exact subject.</param>
/// <param name="From">First local day, inclusive.</param>
/// <param name="To">Last local day, inclusive.</param>
/// <param name="Search">Design A10: a contract number, a person, a login: the name of who did it or any value of the change.</param>
public sealed record AuditFilter(
    string? Entity = null, long? EntityId = null, string? User = null, string? CorrelationId = null, DateOnly? From = null, DateOnly? To = null,
    AuditSection? Section = null, AuditAction? Action = null, string? Search = null);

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
        var query = Filtered(filter);
        var size = Math.Clamp(pageSize, 1, 200);
        var current = Math.Max(page, 1);
        var total = await query.CountAsync(ct);
        var entries = await query.OrderByDescending(e => e.Id).Skip((current - 1) * size).Take(size).ToListAsync(ct);
        return new AuditPage(entries.Select(ToDto).ToList(), total, current, size);
    }

    /// <summary>Design A10: the entries of <paramref name="filter"/> for the Excel file, newest first, at most <paramref name="limit"/>.</summary>
    public async Task<IReadOnlyList<AuditEntryDto>> ExportAsync(AuditFilter filter, int limit, CancellationToken ct)
    {
        var entries = await Filtered(filter).OrderByDescending(e => e.Id).Take(limit).ToListAsync(ct);
        return entries.Select(ToDto).ToList();
    }

    /// <summary>Who changed something in the last <paramref name="days"/> days that the caller sees, by name.</summary>
    public async Task<IReadOnlyList<AuditUserDto>> UsersAsync(int days, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-days);
        var users = await Visible(db.Entries.AsNoTracking())
            .Where(e => e.OccurredAt >= since)
            .GroupBy(e => e.UserId)
            .Select(g => new { UserId = g.Key, UserName = g.Max(e => e.UserName) })
            .Take(500)
            .ToListAsync(ct);
        return [.. users.Select(u => new AuditUserDto(u.UserId, u.UserName)).OrderBy(u => u.UserName ?? u.UserId, StringComparer.CurrentCulture)];
    }

    private IQueryable<AuditEntry> Visible(IQueryable<AuditEntry> entries)
    {
        LTree[] roots = [.. scope.Visible.Roots.Select(p => new LTree(p))];
        LTree[] exact = [.. scope.Visible.Exact.Select(e => new LTree(e.Path))];
        return entries.Where(e => e.OwnerUnitPath == null || roots.Any(p => p.IsAncestorOf(e.OwnerUnitPath.Value)) || exact.Contains(e.OwnerUnitPath.Value));
    }

    private IQueryable<AuditEntry> Filtered(AuditFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var source = db.Entries.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var text = filter.Search.Trim();
            var pattern = "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            // ORG-9: a sensitive value is not searched, or a match would tell a masked reader what it is.
            source = db.Entries.FromSql(
                    $"""
                     select * from audit.entries e
                     where e.user_name ilike {pattern} or e.user_id = {text} or e.entity_id::text = {text}
                        or exists (select 1 from jsonb_array_elements(e.changes) c
                                   where c->>'mask' is null and (c->>'new' ilike {pattern} or c->>'old' ilike {pattern}))
                     """)
                .AsNoTracking();
        }

        var query = Visible(source);
        if (filter.Section is { } section)
        {
            var (entities, schemas, except) = AuditSections.FilterOf(section);
            // `schema.%`: LIKE ANY over the section's schemas; the dot of an entity name is its schema's end.
            var prefixes = schemas.Select(s => s + ".%").ToArray();
            query = query.Where(e => entities.Contains(e.Entity)
                || (prefixes.Any(p => EF.Functions.Like(e.Entity, p)) && !except.Contains(e.Entity)));
        }

        if (filter.Action is { } action)
        {
            query = query.Where(e => e.Action == action);
        }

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

        return query;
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
        Shown(e),
        AuditSections.SectionOf(e.Entity),
        AuditSections.What(e.Entity, e.Action, e.Changes),
        AuditSections.Detail(e.Entity, e.EntityId, Shown(e)),
        e.IpAddress);

    private IReadOnlyList<AuditChange> Shown(AuditEntry e) =>
        masking.CanReadAt(e.OwnerUnitPath?.ToString()) ? e.Changes : e.Changes.Select(Masked).ToList();

    private static AuditChange Masked(AuditChange change) => change.Mask is { } mode
        ? change with { Old = change.Old is null ? null : Mask.Apply(change.Old, mode), New = change.New is null ? null : Mask.Apply(change.New, mode) }
        : change;
}
