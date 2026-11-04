using FluentValidation;
using LeaseCore.Infrastructure.Auditing;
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

/// <summary>A permission of the constructor (design A6): its group, the label and hint, where it holds and what it implies.</summary>
public sealed record PermissionDto(string Code, string Group, string Label, string? Hint, PermissionScope Scope, string? Implies);

/// <summary>Two permissions no role holds together, with why (ORG-21).</summary>
public sealed record PermissionConflictDto(string A, string B, string Why);

/// <summary>Design A6: the permissions in catalog order and the pairs no role may hold.</summary>
public sealed record PermissionCatalogDto(IReadOnlyList<PermissionDto> Permissions, IReadOnlyList<PermissionConflictDto> Conflicts);

/// <summary>What the caller may do with a role (ORG-20).</summary>
public enum AccessRoleAction
{
    Edit,
    Delete,
}

/// <summary>Design A5: a role in the list.</summary>
/// <param name="Holders">Employees who hold it now; for the base role, every employee.</param>
public sealed record AccessRoleRow(
    long Id, string? Code, string Name, string Description, int Permissions, bool CompanyOnly, bool IsSystem, int Holders, DateTimeOffset ChangedAt);

/// <summary>Design A6: a role in the editor.</summary>
/// <param name="Units">Units where it is held now; the whole company counts as one.</param>
public sealed record AccessRoleDto(
    long Id, string? Code, string Name, string Description, IReadOnlyList<string> Permissions, bool CompanyOnly, bool IsSystem, int Holders, int Units,
    DateTimeOffset ChangedAt, string? ChangedByName, IReadOnlyList<AccessRoleAction> Actions);

public sealed record SaveAccessRoleRequest(string Name, string? Description, string[] Permissions);

public sealed class SaveAccessRoleRequestValidator : AbstractValidator<SaveAccessRoleRequest>
{
    public SaveAccessRoleRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Description).MaximumLength(500);
        RuleFor(r => r.Permissions).NotNull();
    }
}

/// <summary>
/// Design A5, A6 (ORG-17): the roles of the constructor. A role is a named set of permissions; an edit holds for everyone
/// with the role at once (OpenFGA keeps the permissions on the role). The access administrator keeps them.
/// </summary>
[Tags("Access")]
public static class AccessRoleEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/permissions")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static PermissionCatalogDto Catalog() => new(
        [.. Permissions.All.Select(p => new PermissionDto(p.Code, p.Group, p.Label, p.Hint, p.Scope, p.Implies))],
        [.. AccessRole.SeparationOfDuties.Conflicts.Select(c => new PermissionConflictDto(c.A, c.B, c.Why))]);

    [NonTransactional]
    [WolverineGet("/api/access/roles")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<AccessRoleRow>> List(PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var holders = await HoldersAsync(db, clock, ct);
        var roles = await db.AccessRoles.AsNoTracking().Where(r => r.DeletedAt == null).ToListAsync(ct);
        return [.. roles
            .OrderBy(r => r.IsSystem ? 0 : 1).ThenBy(r => r.CompanyOnly).ThenBy(r => r.Name, StringComparer.CurrentCulture)
            .Select(r => new AccessRoleRow(
                r.Id, r.Code, r.Name, r.Description, r.Permissions.Count, r.CompanyOnly, r.IsSystem, holders.GetValueOrDefault(r.Id).Employees, r.ChangedAt))];
    }

    [NonTransactional]
    [WolverineGet("/api/access/roles/{id:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<AccessRoleDto>, NotFound>> Get(long id, PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var role = await db.AccessRoles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, ct);
        return role is null ? TypedResults.NotFound() : TypedResults.Ok(ToDto(role, (await HoldersAsync(db, clock, ct)).GetValueOrDefault(role.Id)));
    }

    /// <summary>Design A6 «История»: every saved version of the role, newest first.</summary>
    [NonTransactional]
    [WolverineGet("/api/access/roles/{id:long}/history")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<IReadOnlyList<AuditEntryDto>>, NotFound>> History(long id, PartiesDbContext db, AuditLog log, CancellationToken ct) =>
        await db.AccessRoles.AnyAsync(r => r.Id == id, ct)
            ? TypedResults.Ok(await log.ForRootAsync($"{PartiesModule.Schema}.{nameof(AccessRole)}", id, ct))
            : TypedResults.NotFound();

    [WolverinePost("/api/access/roles")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Created<AccessRoleDto>, OutgoingMessages)> Create(
        SaveAccessRoleRequest request, PartiesDbContext db, HttpContext http, TimeProvider clock, ILogger<AccessRole> logger, CancellationToken ct)
    {
        await EnsureNameFreeAsync(db, request.Name, null, ct);
        var role = AccessRole.Create(request.Name, request.Description, request.Permissions, Subject(http), Name(http), clock.GetUtcNow());
        db.AccessRoles.Add(role);
        await db.SaveChangesAsync(ct);
        PartiesLog.RoleSaved(logger, role.Id, role.Permissions.Count);
        return (TypedResults.Created($"/api/access/roles/{role.Id}", ToDto(role, default)), [new SyncRoleAccess(role.Id)]);
    }

    [WolverinePut("/api/access/roles/{id:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<Ok<AccessRoleDto>, NotFound>, OutgoingMessages)> Update(
        long id, SaveAccessRoleRequest request, PartiesDbContext db, HttpContext http, TimeProvider clock, ILogger<AccessRole> logger, CancellationToken ct)
    {
        var role = await db.AccessRoles.SingleOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, ct);
        if (role is null)
        {
            return (TypedResults.NotFound(), []);
        }

        await EnsureNameFreeAsync(db, request.Name, id, ct);
        role.Change(request.Name, request.Description, request.Permissions, Subject(http), Name(http), clock.GetUtcNow());

        // A role with a company permission holds only for the whole company (design A6): its unit assignments would not.
        if (role.CompanyOnly && await db.AccessAssignments.AnyAsync(a => a.RoleId == id && a.ClosedAt == null && a.UnitId != null, ct))
        {
            throw new DomainException(
                "Роль назначена на подразделения: разрешения всей компании в неё не добавить. Закройте эти назначения или создайте отдельную роль.");
        }

        await db.SaveChangesAsync(ct);
        PartiesLog.RoleSaved(logger, role.Id, role.Permissions.Count);
        return (TypedResults.Ok(ToDto(role, (await HoldersAsync(db, clock, ct)).GetValueOrDefault(role.Id))), [new SyncRoleAccess(role.Id)]);
    }

    [WolverineDelete("/api/access/roles/{id:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<NoContent, NotFound>, OutgoingMessages)> Delete(
        long id, PartiesDbContext db, HttpContext http, TimeProvider clock, ILogger<AccessRole> logger, CancellationToken ct)
    {
        var role = await db.AccessRoles.SingleOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, ct);
        if (role is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var open = await db.AccessAssignments.CountAsync(a => a.RoleId == id && a.ClosedAt == null && (a.EndsOn == null || a.EndsOn >= today), ct);
        role.Delete(open, Subject(http), Name(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        PartiesLog.RoleDeleted(logger, role.Id);
        return (TypedResults.NoContent(), [new SyncRoleAccess(role.Id)]);
    }

    private static async Task EnsureNameFreeAsync(PartiesDbContext db, string name, long? id, CancellationToken ct)
    {
        var trimmed = name.Trim();
        if (await db.AccessRoles.AnyAsync(r => r.DeletedAt == null && r.Name == trimmed && r.Id != id, ct))
        {
            throw new ConflictException($"Роль «{trimmed}» уже есть.");
        }
    }

    /// <summary>Who holds each role now: employees and units (the whole company counts as one).</summary>
    internal static async Task<Dictionary<long, (int Employees, int Units)>> HoldersAsync(PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var active = await AccessDirectory.ActiveAssignments(db, today)
            .Select(a => new { a.RoleId, a.EmployeeId, a.UnitId })
            .ToListAsync(ct);
        var result = active.GroupBy(a => a.RoleId)
            .ToDictionary(g => g.Key, g => (g.Select(a => a.EmployeeId).Distinct().Count(), g.Select(a => a.UnitId).Distinct().Count()));
        if (await db.AccessRoles.AsNoTracking().Where(r => r.Code == AccessRole.BaseCode).Select(r => (long?)r.Id).SingleOrDefaultAsync(ct) is { } baseRole)
        {
            var employees = await AccessDirectory.Employees(db).Where(e => e.DismissedOn == null).Select(e => e.UnitId).ToListAsync(ct);
            result[baseRole] = (employees.Count, employees.Distinct().Count());
        }

        return result;
    }

    private static AccessRoleDto ToDto(AccessRole role, (int Employees, int Units) holders) => new(
        role.Id, role.Code, role.Name, role.Description, role.Permissions, role.CompanyOnly, role.IsSystem, holders.Employees, holders.Units,
        role.ChangedAt, role.ChangedByName,
        RecordActions.Of((AccessRoleAction.Edit, true), (AccessRoleAction.Delete, !role.IsSystem)));

    internal static string? Subject(HttpContext http) => http.User.FindFirst("sub")?.Value;

    internal static string? Name(HttpContext http) => http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name;
}
