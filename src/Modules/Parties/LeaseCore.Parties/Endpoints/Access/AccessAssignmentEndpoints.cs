using FluentValidation;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints.Access;

/// <summary>Design A7: the tabs of the assignments.</summary>
public enum AssignmentTab
{
    /// <summary>In force or still to come.</summary>
    Active,

    /// <summary>In force and over within <see cref="AccessAssignmentEndpoints.ExpiringDays"/> days.</summary>
    Expiring,

    /// <summary>Closed or over.</summary>
    Closed,
}

public enum AssignmentState
{
    Active,

    /// <summary>Starts later.</summary>
    Upcoming,

    /// <summary>Its last day has passed.</summary>
    Expired,

    Closed,
}

/// <summary>What the caller may do with an assignment (ORG-20).</summary>
public enum AssignmentAction
{
    Close,
}

/// <summary>
/// Design A2, A7: an assignment of a role. <see cref="Id"/> is empty for the base role, which every employee holds in
/// their unit without one.
/// </summary>
/// <param name="Where">«Минский филиал, с дочерними», «Вся компания».</param>
/// <param name="ExpiresSoon">In force and over within two weeks.</param>
public sealed record AssignmentRow(
    long? Id, long EmployeeId, string EmployeeName, string PersonnelNumber, string EmployeeUnitName, long RoleId, string RoleName, long? UnitId,
    bool IncludeChildren, string Where, DateOnly StartsOn, DateOnly? EndsOn, string Basis, long? RequestId, AssignmentState State, bool ExpiresSoon,
    string? AssignedByName, DateTimeOffset? AssignedAt, string? ClosedByName, DateTimeOffset? ClosedAt, IReadOnlyList<AssignmentAction> Actions);

/// <summary>Design A7: how many assignments each tab has.</summary>
public sealed record AssignmentCounts(int Active, int Expiring, int Closed);

public sealed record AssignmentPage(IReadOnlyList<AssignmentRow> Items, int Total, int Page, int PageSize, AssignmentCounts Counts);

/// <summary>Design A8: a role for an employee, in a unit (with the units below or not) or in the whole company, for a period.</summary>
/// <param name="UnitId">The unit; <c>null</c> for the whole company.</param>
/// <param name="EndsOn">The last day; <c>null</c> for no end.</param>
public sealed record AssignRoleRequest(
    long EmployeeId, long RoleId, long? UnitId, bool IncludeChildren, DateOnly StartsOn, DateOnly? EndsOn, string Basis);

public sealed class AssignRoleRequestValidator : AbstractValidator<AssignRoleRequest>
{
    public AssignRoleRequestValidator()
    {
        RuleFor(r => r.EmployeeId).GreaterThan(0);
        RuleFor(r => r.RoleId).GreaterThan(0);
        RuleFor(r => r.Basis).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Design A2, S2: what an employee holds: the base role in their unit and the assignments, newest first.</summary>
public sealed record EmployeeAccessDto(long EmployeeId, IReadOnlyList<AssignmentRow> Assignments);

/// <summary>
/// Design A7, A8 (ORG-17): the roles of employees, where and for how long. An assignment is never edited: it is closed,
/// and another one is made. OpenFGA holds each with its period, so it starts and ends by itself.
/// </summary>
[Tags("Access")]
public static class AccessAssignmentEndpoints
{
    /// <summary>Design A7 «Истекают в 14 дней».</summary>
    public const int ExpiringDays = 14;

    [NonTransactional]
    [WolverineGet("/api/access/assignments")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<AssignmentPage> List(
        PartiesDbContext db, TimeProvider clock, AssignmentTab? tab, string? search, long? roleId, long? unitId, string? basis, long? employeeId,
        int? page, int? pageSize, CancellationToken ct)
    {
        var today = Today(clock);
        var soon = today.AddDays(ExpiringDays);
        var all = db.AccessAssignments.AsNoTracking();
        var open = all.Where(a => a.ClosedAt == null && (a.EndsOn == null || a.EndsOn >= today));
        var expiring = open.Where(a => a.StartsOn <= today && a.EndsOn != null && a.EndsOn <= soon);
        var closed = all.Where(a => a.ClosedAt != null || a.EndsOn < today);
        var counts = new AssignmentCounts(await open.CountAsync(ct), await expiring.CountAsync(ct), await closed.CountAsync(ct));

        var query = (tab ?? AssignmentTab.Active) switch
        {
            AssignmentTab.Expiring => expiring,
            AssignmentTab.Closed => closed,
            _ => open,
        };
        if (roleId is { } role)
        {
            query = query.Where(a => a.RoleId == role);
        }

        if (unitId is { } unit)
        {
            query = query.Where(a => a.UnitId == unit);
        }

        if (employeeId is { } employee)
        {
            query = query.Where(a => a.EmployeeId == employee);
        }

        if (!string.IsNullOrWhiteSpace(basis))
        {
            var pattern = $"%{basis.Trim()}%";
            query = query.Where(a => EF.Functions.ILike(a.Basis, pattern));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            var found = from e in AccessDirectory.Employees(db)
                        join p in AccessDirectory.Parties(db) on e.PartyId equals p.Id
                        where EF.Functions.ILike(p.DisplayName, pattern) || EF.Functions.ILike(e.PersonnelNumber, pattern)
                        select e.Id;
            query = query.Where(a => found.Contains(a.EmployeeId));
        }

        var number = Math.Max(page ?? 1, 1);
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var total = await query.CountAsync(ct);
        var rows = await (tab == AssignmentTab.Expiring ? query.OrderBy(a => a.EndsOn).ThenBy(a => a.Id) : query.OrderByDescending(a => a.Id))
            .Skip((number - 1) * size).Take(size).ToListAsync(ct);
        return new AssignmentPage(await RowsAsync(db, rows, today, ct), total, number, size, counts);
    }

    [NonTransactional]
    [WolverineGet("/api/employees/{id:long}/access")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<EmployeeAccessDto>, NotFound>> Employee(long id, PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var employee = await AccessDirectory.Employees(db).SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        var today = Today(clock);
        var assignments = await db.AccessAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == id && a.ClosedAt == null && (a.EndsOn == null || a.EndsOn >= today))
            .OrderBy(a => a.StartsOn).ThenBy(a => a.Id)
            .ToListAsync(ct);
        var rows = (await RowsAsync(db, assignments, today, ct)).ToList();
        if (employee.DismissedOn is null && await db.AccessRoles.AsNoTracking().SingleOrDefaultAsync(r => r.Code == AccessRole.BaseCode, ct) is { } baseRole)
        {
            var names = await AccessDirectory.NamesAsync(db, [id], ct);
            var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
            var name = names[id];
            rows.Insert(0, new AssignmentRow(
                null, id, name.ShortName, name.PersonnelNumber, units[employee.UnitId].Name, baseRole.Id, baseRole.Name, employee.UnitId, true,
                PathName(units, employee.UnitId), employee.HiredOn, null, "Сотрудник подразделения", null, AssignmentState.Active, false, null, null, null, null, []));
        }

        return TypedResults.Ok(new EmployeeAccessDto(id, rows));
    }

    [WolverinePost("/api/access/assignments")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Created<AssignmentRow>, OutgoingMessages)> Assign(
        AssignRoleRequest request, PartiesDbContext db, HttpContext http, TimeProvider clock, ILogger<AccessAssignment> logger, CancellationToken ct)
    {
        var employee = await AccessDirectory.Employees(db).SingleOrDefaultAsync(e => e.Id == request.EmployeeId, ct)
            ?? throw new NotFoundException($"Сотрудник {request.EmployeeId} не найден.");
        var role = await db.AccessRoles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == request.RoleId && r.DeletedAt == null, ct)
            ?? throw new NotFoundException($"Роль {request.RoleId} не найдена.");
        var unit = request.UnitId is { } unitId
            ? await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId, ct) ?? throw new NotFoundException($"Подразделение {unitId} не найдено.")
            : null;
        var today = Today(clock);
        if (await db.AccessAssignments.AnyAsync(
                a => a.EmployeeId == employee.Id && a.RoleId == role.Id && a.UnitId == request.UnitId && a.ClosedAt == null
                    && (a.EndsOn == null || a.EndsOn >= today),
                ct))
        {
            throw new ConflictException($"Роль «{role.Name}» здесь у сотрудника уже есть: закройте прежнее назначение, чтобы назначить заново.");
        }

        var assignment = AccessAssignment.Assign(
            employee, role, unit, request.IncludeChildren, request.StartsOn, request.EndsOn, request.Basis,
            AccessRoleEndpoints.Subject(http), AccessRoleEndpoints.Name(http), clock.GetUtcNow(), today);
        db.AccessAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        PartiesLog.AssignmentMade(logger, employee.Id, assignment.Id, role.Id, assignment.UnitId);
        return (
            TypedResults.Created($"/api/access/assignments/{assignment.Id}", (await RowsAsync(db, [assignment], today, ct))[0]),
            EmployeeAccess.Sync(employee));
    }

    [WolverinePost("/api/access/assignments/{id:long}/close")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<Ok<AssignmentRow>, NotFound>, OutgoingMessages)> Close(
        long id, PartiesDbContext db, HttpContext http, TimeProvider clock, ILogger<AccessAssignment> logger, CancellationToken ct)
    {
        var assignment = await db.AccessAssignments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (assignment is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var today = Today(clock);
        assignment.Close(AccessRoleEndpoints.Subject(http), AccessRoleEndpoints.Name(http), clock.GetUtcNow(), today);
        await db.SaveChangesAsync(ct);
        PartiesLog.AssignmentClosed(logger, assignment.EmployeeId, assignment.Id);
        var employee = await AccessDirectory.Employees(db).SingleAsync(e => e.Id == assignment.EmployeeId, ct);
        return (TypedResults.Ok((await RowsAsync(db, [assignment], today, ct))[0]), EmployeeAccess.Sync(employee));
    }

    internal static async Task<IReadOnlyList<AssignmentRow>> RowsAsync(
        PartiesDbContext db, IReadOnlyCollection<AccessAssignment> assignments, DateOnly today, CancellationToken ct)
    {
        if (assignments.Count == 0)
        {
            return [];
        }

        var names = await AccessDirectory.NamesAsync(db, assignments.Select(a => a.EmployeeId), ct);
        var roleIds = assignments.Select(a => a.RoleId).Distinct().ToList();
        var roles = await db.AccessRoles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return [.. assignments.Select(a =>
        {
            var name = names[a.EmployeeId];
            var state = a.ClosedAt is not null ? AssignmentState.Closed
                : a.EndsOn < today ? AssignmentState.Expired
                : a.StartsOn > today ? AssignmentState.Upcoming
                : AssignmentState.Active;
            return new AssignmentRow(
                a.Id, a.EmployeeId, name.ShortName, name.PersonnelNumber, units.GetValueOrDefault(name.UnitId)?.Name ?? string.Empty, a.RoleId,
                roles.GetValueOrDefault(a.RoleId) ?? string.Empty, a.UnitId, a.IncludeChildren, AccessDirectory.Where(a.UnitId, a.IncludeChildren, units),
                a.StartsOn, a.EndsOn, a.Basis, a.RequestId, state,
                state == AssignmentState.Active && a.EndsOn is { } end && end <= today.AddDays(ExpiringDays),
                a.AssignedByName, a.AssignedAt, a.ClosedByName, a.ClosedAt,
                RecordActions.Of((AssignmentAction.Close, state is AssignmentState.Active or AssignmentState.Upcoming)));
        })];
    }

    internal static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);

    /// <summary>«Минский филиал › Отдел продаж»: the unit under its parent.</summary>
    private static string PathName(IReadOnlyDictionary<long, OrgUnit> units, long unitId) =>
        units.GetValueOrDefault(unitId) is { } unit
            ? unit.ParentId is { } parent && units.GetValueOrDefault(parent) is { ParentId: not null } above ? $"{above.Name} › {unit.Name}" : unit.Name
            : string.Empty;
}
