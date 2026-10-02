using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using static LeaseCore.Infrastructure.Authorization.AccessModel;

namespace LeaseCore.Parties.Access;

/// <summary>ORG-1, ORG-2, ORG-18: the account's tuples in OpenFGA follow its employee and grants. Sent after the change commits.</summary>
public sealed record SyncAccountAccess(string Subject);

/// <summary>ORG-1, ORG-11: the unit's tuples in OpenFGA (its company, its parent) follow the tree.</summary>
public sealed record SyncUnitAccess(long UnitId);

/// <summary>The background job that repairs the tuples of the whole module (docs/authorization.md).</summary>
public sealed record ReconcileAccess;

/// <summary>
/// The tuples the org structure means in OpenFGA (deploy/openfga/leasecore.fga), as pure functions of the data: a unit
/// belongs to the company and hangs under its parent; an employee who is not dismissed works in the company and is a
/// member of their unit; an active grant makes them a delegate of another unit until it expires.
/// </summary>
public static class AccessTuples
{
    /// <summary>The relations of the org structure: this module writes them and nobody else.</summary>
    public static readonly IReadOnlyCollection<(string Type, string Relation)> Owned =
    [
        ("company", CompanyRelations.Employee),
        (UnitType, UnitRelations.Company),
        (UnitType, UnitRelations.Parent),
        (UnitType, UnitRelations.Member),
        (UnitType, UnitRelations.Delegate),
    ];

    public static IEnumerable<AccessTuple> ForUnit(OrgUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        yield return new AccessTuple(Company, UnitRelations.Company, Unit(unit.Id));
        if (unit.ParentId is { } parent)
        {
            yield return new AccessTuple(Unit(parent), UnitRelations.Parent, Unit(unit.Id));
        }
    }

    /// <summary>The tuples of one account: <paramref name="employee"/> is the one bound to it, if any.</summary>
    public static IEnumerable<AccessTuple> ForAccount(string subject, Employee? employee, IEnumerable<UnitAccessGrant> grants, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(grants);
        if (employee is null || employee.DismissedOn is not null || employee.AccountSubject != subject)
        {
            yield break;
        }

        var user = User(subject);
        yield return new AccessTuple(user, CompanyRelations.Employee, Company);
        yield return new AccessTuple(user, UnitRelations.Member, Unit(employee.UnitId));

        // OpenFGA keeps one tuple per unit: of two grants to the same unit the longer counts.
        foreach (var grant in grants.Where(g => g.EmployeeId == employee.Id && g.IsActiveAt(now)).GroupBy(g => g.UnitId))
        {
            yield return new AccessTuple(user, UnitRelations.Delegate, Unit(grant.Key), grant.Max(g => g.ExpiresAt));
        }
    }
}

/// <summary>The org structure as a source of tuples for the reconciliation (<see cref="AccessReconciler"/>).</summary>
[SystemHandler("Reconciles the tuples of every unit and employee, whoever may see them.")]
internal sealed class PartiesAccessSource(TimeProvider clock) : IAccessTupleSource
{
    public string Name => "parties";

    public IReadOnlyCollection<(string Type, string Relation)> Owns => AccessTuples.Owned;

    public async Task<IReadOnlyCollection<AccessTuple>> DesiredAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PartiesDbContext>();
        var now = clock.GetUtcNow();
        var units = await db.OrgUnits.AsNoTracking().ToListAsync(cancellationToken);
        var employees = await db.Employees.IgnoreQueryFilters().AsNoTracking().Where(e => e.DismissedOn == null).ToListAsync(cancellationToken);
        var grants = await db.UnitAccessGrants.AsNoTracking().Where(g => g.RevokedAt == null && g.ExpiresAt > now).ToListAsync(cancellationToken);
        var byEmployee = grants.ToLookup(g => g.EmployeeId);
        return
        [
            .. units.SelectMany(AccessTuples.ForUnit),
            .. employees.SelectMany(e => AccessTuples.ForAccount(e.AccountSubject, e, byEmployee[e.Id], now)),
        ];
    }
}

/// <summary>
/// Brings the tuples of one account or one unit in line with the data: what OpenFGA holds for it is read, compared
/// with what the data says, and the difference applied. Order and repetition do not matter, so the messages run on
/// a durable local queue and a retry is harmless; the caches of the answers are dropped once OpenFGA has changed.
/// </summary>
[SystemHandler("Reads the employee bound to an account and its grants, whatever unit they are in.")]
public static class AccessSyncHandler
{
    public static async Task HandleAsync(
        SyncAccountAccess message, PartiesDbContext db, AccessStore store, AccessResolver resolver, TimeProvider clock, ILoggerFactory loggers,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var now = clock.GetUtcNow();
        var employee = await db.Employees.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(e => e.AccountSubject == message.Subject, ct);
        var grants = employee is null
            ? []
            : await db.UnitAccessGrants.AsNoTracking().Where(g => g.EmployeeId == employee.Id && g.RevokedAt == null).ToListAsync(ct);
        var user = User(message.Subject);
        var current = (await store.ReadAsync(user, CompanyRelations.Employee, Company, ct))
            .Concat((await store.ReadAsync(user, null, UnitType + ":", ct)).Where(t => t.Relation is UnitRelations.Member or UnitRelations.Delegate));
        var changes = AccessChanges.Between(current, AccessTuples.ForAccount(message.Subject, employee, grants, now));
        if (!changes.IsEmpty)
        {
            await store.ApplyAsync(changes, ct);
            PartiesLog.AccessSynced(loggers.CreateLogger(typeof(AccessSyncHandler)), "account", changes.Writes.Count, changes.Deletes.Count);
        }

        await resolver.InvalidateUserAsync(message.Subject, ct);
    }

    public static async Task HandleAsync(
        SyncUnitAccess message, PartiesDbContext db, AccessStore store, AccessResolver resolver, HybridCache cache, ILoggerFactory loggers,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == message.UnitId, ct);
        var current = (await store.ReadAsync(null, null, Unit(message.UnitId), ct))
            .Where(t => t.Relation is UnitRelations.Company or UnitRelations.Parent);
        var changes = AccessChanges.Between(current, unit is null ? [] : AccessTuples.ForUnit(unit));
        if (!changes.IsEmpty)
        {
            await store.ApplyAsync(changes, ct);
            PartiesLog.AccessSynced(loggers.CreateLogger(typeof(AccessSyncHandler)), "unit", changes.Writes.Count, changes.Deletes.Count);
        }

        // A new unit needs its path among the cached ones; during a move (ORG-11) the old paths stay until the records follow.
        if (!await db.UnitMoves.AnyAsync(m => m.CompletedAt == null, ct))
        {
            await cache.RemoveByTagAsync(UserUnitDirectory.Tag, ct);
        }

        await resolver.InvalidateTreeAsync(ct);
    }
}

/// <summary>The job: every tuple of the module against the data (<see cref="AccessReconciler"/>).</summary>
public static class ReconcileAccessHandler
{
    public static Task HandleAsync(ReconcileAccess message, AccessReconciler reconciler, CancellationToken ct) => reconciler.ReconcileAsync(ct);
}

/// <summary>The sync messages stay in process on a durable local queue, one at a time (docs/authorization.md).</summary>
internal sealed class PartiesAccessQueue : IWolverineExtension
{
    public const string Queue = "parties-access";

    public void Configure(WolverineOptions options)
    {
        options.PublishMessage<SyncAccountAccess>().ToLocalQueue(Queue);
        options.PublishMessage<SyncUnitAccess>().ToLocalQueue(Queue);
        options.LocalQueue(Queue).Sequential();
    }
}
