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

/// <summary>ORG-1, ORG-2, ORG-17: the account's tuples in OpenFGA follow its employee and their assignments. Sent after the change commits.</summary>
public sealed record SyncAccountAccess(string Subject);

/// <summary>The messages that bring the tuples of an employee's account in line; none while no account is bound.</summary>
public static class EmployeeAccess
{
    public static OutgoingMessages Sync(Employee employee)
    {
        ArgumentNullException.ThrowIfNull(employee);
        return employee.AccountSubject is { } subject ? [new SyncAccountAccess(subject)] : [];
    }
}

/// <summary>ORG-1, ORG-11: the unit's tuples in OpenFGA (its company, its parent) follow the tree.</summary>
public sealed record SyncUnitAccess(long UnitId);

/// <summary>Design A6: the permissions of a role in OpenFGA follow the role; its holders get them at once.</summary>
public sealed record SyncRoleAccess(long RoleId);

/// <summary>The background job that repairs the tuples of the whole module (docs/authorization.md).</summary>
public sealed record ReconcileAccess;

/// <summary>
/// The tuples the org structure and the access means in OpenFGA (deploy/openfga/leasecore.fga), as pure functions of
/// the data: a unit belongs to the company and hangs under its parent; a role holds its permissions; an employee who is
/// not dismissed works in the company, holds the base role in their unit and every assignment that is not closed or
/// over, for its period, where it was made (a unit with the units below, the unit only, the company).
/// </summary>
public static class AccessTuples
{
    /// <summary>The relations of the org structure and the access: this module writes them and nobody else.</summary>
    public static readonly IReadOnlyCollection<(string Type, string Relation)> Owned =
    [
        ("company", CompanyRelations.Employee),
        ("company", CompanyRelations.Granted),
        (UnitType, UnitRelations.Company),
        (UnitType, UnitRelations.Parent),
        (UnitType, UnitRelations.Granted),
        (UnitType, UnitRelations.GrantedHere),
        (AccountType, AccountRelations.Held),
        (AssignmentType, AssignmentRelations.Role),
        (AssignmentType, AssignmentRelations.Holder),
        .. SharedKernel.Security.Permissions.All.Select(p => (RoleType, p.Relation)),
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

    /// <summary>The permissions of a role: every holder of the role holds them (<c>user:*</c>). None once it is deleted.</summary>
    public static IEnumerable<AccessTuple> ForRole(AccessRole role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return role.DeletedAt is not null
            ? []
            : role.Permissions.Select(p => new AccessTuple(Everyone, RelationOf(p), AccessRole(role.Id)));
    }

    /// <summary>
    /// The tuples of one account: <paramref name="employee"/> is the one bound to it, if any; <paramref name="baseRoleId"/>
    /// is the system role «Базовый доступ»; <paramref name="assignments"/> are the employee's, closed or not.
    /// </summary>
    /// <param name="today">Today in <paramref name="zone"/>, the company's time zone.</param>
    public static IEnumerable<AccessTuple> ForAccount(
        string subject, Employee? employee, long? baseRoleId, IEnumerable<AccessAssignment> assignments, TimeZoneInfo zone, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        if (employee is null || employee.DismissedOn is not null || employee.AccountSubject != subject)
        {
            yield break;
        }

        var user = User(subject);
        var account = Account(subject);
        yield return new AccessTuple(user, CompanyRelations.Employee, Company);

        if (baseRoleId is { } baseRole)
        {
            var assignment = BaseAssignment(employee.Id);
            yield return new AccessTuple(AccessRole(baseRole), AssignmentRelations.Role, assignment);
            yield return new AccessTuple(user, AssignmentRelations.Holder, assignment);
            yield return new AccessTuple(assignment, UnitRelations.Granted, Unit(employee.UnitId));
            yield return new AccessTuple(assignment, AccountRelations.Held, account);
        }

        foreach (var a in assignments.Where(a => a.EmployeeId == employee.Id && a.IsOpenOn(today)))
        {
            var assignment = Assignment(a.Id);
            var (startsAt, endsAt) = a.PeriodIn(zone);
            yield return new AccessTuple(AccessRole(a.RoleId), AssignmentRelations.Role, assignment);
            yield return new AccessTuple(user, AssignmentRelations.Holder, assignment, new AccessPeriod(startsAt, endsAt ?? Forever));
            yield return a.UnitId is { } unit
                ? new AccessTuple(assignment, a.IncludeChildren ? UnitRelations.Granted : UnitRelations.GrantedHere, Unit(unit))
                : new AccessTuple(assignment, CompanyRelations.Granted, Company);
            yield return new AccessTuple(assignment, AccountRelations.Held, account);
        }
    }

    /// <summary>The object of an assignment, from <c>assignment:…</c> as a user of a tuple; <c>null</c> for anything else.</summary>
    internal static bool IsAssignment(string user) => user.StartsWith(AssignmentType + ":", StringComparison.Ordinal);
}

/// <summary>The org structure and the access as a source of tuples for the reconciliation (<see cref="AccessReconciler"/>).</summary>
[SystemHandler("Reconciles the tuples of every unit, role and employee, whoever may see them.")]
internal sealed class PartiesAccessSource(TimeProvider clock) : IAccessTupleSource
{
    public string Name => "parties";

    public IReadOnlyCollection<(string Type, string Relation)> Owns => AccessTuples.Owned;

    public async Task<IReadOnlyCollection<AccessTuple>> DesiredAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<PartiesDbContext>();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var units = await db.OrgUnits.AsNoTracking().ToListAsync(cancellationToken);
        var roles = await db.AccessRoles.AsNoTracking().Where(r => r.DeletedAt == null).ToListAsync(cancellationToken);
        var baseRole = roles.FirstOrDefault(r => r.IsSystem)?.Id;
        var employees = await db.Employees.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.DismissedOn == null && e.AccountSubject != null)
            .ToListAsync(cancellationToken);
        var assignments = (await db.AccessAssignments.AsNoTracking().Where(a => a.ClosedAt == null).ToListAsync(cancellationToken))
            .ToLookup(a => a.EmployeeId);
        return
        [
            .. units.SelectMany(AccessTuples.ForUnit),
            .. roles.SelectMany(AccessTuples.ForRole),
            .. employees.SelectMany(e => AccessTuples.ForAccount(e.AccountSubject!, e, baseRole, assignments[e.Id], clock.LocalTimeZone, today)),
        ];
    }
}

/// <summary>
/// Brings the tuples of one account, one unit or one role in line with the data: what OpenFGA holds for it is read,
/// compared with what the data says, and the difference applied. Order and repetition do not matter, so the messages run
/// on a durable local queue and a retry is harmless; the caches of the answers are dropped once OpenFGA has changed.
/// </summary>
[SystemHandler("Reads the employee bound to an account and its assignments, whatever unit they are in.")]
public static class AccessSyncHandler
{
    public static async Task HandleAsync(
        SyncAccountAccess message, PartiesDbContext db, AccessStore store, AccessResolver resolver, TimeProvider clock, ILoggerFactory loggers,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var employee = await db.Employees.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(e => e.AccountSubject == message.Subject, ct);
        var assignments = employee is null
            ? []
            : await db.AccessAssignments.AsNoTracking().Where(a => a.EmployeeId == employee.Id && a.ClosedAt == null).ToListAsync(ct);
        var baseRole = await db.AccessRoles.AsNoTracking().Where(r => r.Code == Domain.AccessRole.BaseCode).Select(r => (long?)r.Id).SingleOrDefaultAsync(ct);
        var desired = AccessTuples.ForAccount(message.Subject, employee, baseRole, assignments, clock.LocalTimeZone, today).ToList();

        // What OpenFGA holds for the account: its employment, its assignments and each assignment's role, holder and place.
        var user = User(message.Subject);
        var current = new List<AccessTuple>();
        current.AddRange(await store.ReadAsync(user, CompanyRelations.Employee, Company, ct));
        current.AddRange(await store.ReadAsync(null, AccountRelations.Held, Account(message.Subject), ct));
        var ids = current.Select(t => t.User).Concat(desired.Select(t => t.Object)).Where(AccessTuples.IsAssignment).Distinct().ToList();
        foreach (var assignment in ids)
        {
            current.AddRange(await store.ReadAsync(null, null, assignment, ct));
            current.AddRange(await store.ReadAsync(assignment, null, UnitType + ":", ct));
            current.AddRange(await store.ReadAsync(assignment, CompanyRelations.Granted, Company, ct));
        }

        var owned = current.Where(t => AccessTuples.Owned.Contains((t.Object[..t.Object.IndexOf(':', StringComparison.Ordinal)], t.Relation)));
        var changes = AccessChanges.Between(owned, desired);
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

    public static async Task HandleAsync(
        SyncRoleAccess message, PartiesDbContext db, AccessStore store, AccessResolver resolver, ILoggerFactory loggers, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var role = await db.AccessRoles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == message.RoleId, ct);
        var current = await store.ReadAsync(null, null, AccessRole(message.RoleId), ct);
        var changes = AccessChanges.Between(current, role is null ? [] : AccessTuples.ForRole(role));
        if (!changes.IsEmpty)
        {
            await store.ApplyAsync(changes, ct);
            PartiesLog.AccessSynced(loggers.CreateLogger(typeof(AccessSyncHandler)), "role", changes.Writes.Count, changes.Deletes.Count);
        }

        // Every holder's answers change; a role edit is rare.
        await resolver.InvalidateAllAsync(ct);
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
        options.PublishMessage<SyncRoleAccess>().ToLocalQueue(Queue);
        options.LocalQueue(Queue).Sequential();
    }
}
