using LeaseCore.Infrastructure.Persistence;
using LeaseCore.SharedKernel.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// ORG-11: a unit moved in the tree from <paramref name="From"/> to <paramref name="To"/>. The tree itself has moved by
/// the time this is sent; the records of every module follow in the background (<see cref="UnitMovedHandler"/>), and
/// until they have, the users of the unit keep the old path, so they see what they saw before. One move runs at a time.
/// </summary>
public sealed record UnitMoved(string From, string To) : IIntegrationEvent;

/// <summary>ORG-11: every module database has followed a <see cref="UnitMoved"/>.</summary>
public sealed record UnitMoveCompleted(string From, string To, int Records) : IIntegrationEvent;

public static class UnitPaths
{
    /// <summary>
    /// Rewrites <c>owner_unit_path</c> of every entity in the context that has one: <paramref name="from"/> itself
    /// becomes <paramref name="to"/>, a path below it keeps its tail. One statement per table, in one transaction; a
    /// second run finds nothing left under <paramref name="from"/>, so a retried message is harmless. History tables
    /// are left as they are: they record where the record belonged then.
    /// </summary>
    public static async Task<int> RewriteAsync(DbContext db, string from, string to, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var tables = db.Model.GetEntityTypes()
            .Where(e => !e.IsPropertyBag && !e.IsOwned() && e.FindProperty(nameof(IUnitScoped.OwnerUnitPath)) is { } p && (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(LTree))
            .Select(e => (Table: StoreObjectIdentifier.Table(e.GetTableName()!, e.GetSchema() ?? e.Model.GetDefaultSchema()), Entity: e))
            .Select(t => (t.Table, Column: t.Entity.FindProperty(nameof(IUnitScoped.OwnerUnitPath))!.GetColumnName(t.Table)!))
            .Distinct()
            .ToList();
        if (tables.Count == 0)
        {
            return 0;
        }

        var rows = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var (table, column) in tables)
        {
            // Identifiers come from the EF model, never from input; the paths are parameters.
            var sql = $$"""
                        update "{{table.Schema}}"."{{table.Name}}"
                        set "{{column}}" = case when "{{column}}" = {0}::ltree then {1}::ltree else {1}::ltree || subpath("{{column}}", nlevel({0}::ltree)) end
                        where "{{column}}" <@ {0}::ltree
                        """;
            rows += await db.Database.ExecuteSqlRawAsync(sql, [from, to], ct);
        }

        await transaction.CommitAsync(ct);
        return rows;
    }

    /// <summary><paramref name="path"/> is <paramref name="root"/> or below it (<c>1.2</c> and <c>1.2.*</c>, never <c>1.23</c>).</summary>
    public static bool IsWithin(string path, string root)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(root);
        return path == root || path.StartsWith(root + ".", StringComparison.Ordinal);
    }

    /// <summary>
    /// The paths that are not below another one of <paramref name="paths"/>, in order: the units OpenFGA lists for a viewer
    /// come with their subtrees, and the roots of those subtrees are all a filter on <c>owner_unit_path</c> needs. A pure function.
    /// </summary>
    public static IReadOnlyList<string> Roots(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var roots = new List<string>();
        foreach (var path in paths.Distinct().OrderBy(p => p.Count(c => c == '.')).ThenBy(p => p, StringComparer.Ordinal))
        {
            if (!roots.Any(root => IsWithin(path, root)))
            {
                roots.Add(path);
            }
        }

        return roots.Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary><paramref name="path"/> moved from under <paramref name="from"/> to under <paramref name="to"/>.</summary>
    public static string Rebase(string path, string from, string to) =>
        path == from ? to : path.StartsWith(from + ".", StringComparison.Ordinal) ? to + path[from.Length..] : path;
}

/// <summary>ORG-11: the background half of a move: every module database, the audit journal and the notifications.</summary>
public static partial class UnitMovedHandler
{
    public static async Task<UnitMoveCompleted> HandleAsync(UnitMoved message, IEnumerable<IModuleDatabase> databases, ILoggerFactory loggers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var total = 0;
        foreach (var database in databases)
        {
            total += await database.MoveUnitAsync(message.From, message.To, ct);
        }

        Moved(loggers.CreateLogger(typeof(UnitPaths)), message.From, message.To, total);
        return new UnitMoveCompleted(message.From, message.To, total);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Unit {From} moved to {To}: {Rows} records rewritten")]
    private static partial void Moved(ILogger logger, string from, string to, int rows);
}
