using System.Security.Claims;
using FluentValidation;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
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

namespace LeaseCore.Parties.Endpoints;

public enum UnitAccessGrantState
{
    Active,
    Expired,
    Revoked,
}

/// <summary>ORG-18: a grant as the employee card shows it.</summary>
public sealed record UnitAccessGrantDto(
    long Id, long UnitId, string UnitName, string UnitPath, DateOnly ValidTo, string Reason, string? GrantedByName, DateTimeOffset GrantedAt,
    DateTimeOffset? RevokedAt, string? RevokedByName, UnitAccessGrantState State)
{
    internal static UnitAccessGrantDto From(UnitAccessGrant g, OrgUnit unit, DateTimeOffset now) => new(
        g.Id, g.UnitId, unit.Name, unit.Path.ToString(), g.ValidTo, g.Reason, g.GrantedByName, g.GrantedAt, g.RevokedAt, g.RevokedByName,
        g.RevokedAt is not null ? UnitAccessGrantState.Revoked : g.IsActiveAt(now) ? UnitAccessGrantState.Active : UnitAccessGrantState.Expired);
}

/// <summary>A unit whose records, with everything below it, the employee sees.</summary>
public sealed record VisibleUnitDto(long Id, string Name, string Path);

/// <summary>
/// ORG-17, ORG-18: what the employee sees, as OpenFGA answers now (the roots of the visible subtrees), and the grants
/// given to them, newest first.
/// </summary>
public sealed record EmployeeAccessDto(long EmployeeId, IReadOnlyList<VisibleUnitDto> Sees, IReadOnlyList<UnitAccessGrantDto> Grants);

/// <summary>ORG-18: access to <paramref name="UnitId"/> and below it up to <paramref name="ValidTo"/> inclusive.</summary>
public sealed record GrantUnitAccessRequest(long UnitId, DateOnly ValidTo, string Reason);

public sealed class GrantUnitAccessRequestValidator : AbstractValidator<GrantUnitAccessRequest>
{
    public GrantUnitAccessRequestValidator()
    {
        RuleFor(r => r.UnitId).GreaterThan(0);
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>
/// ORG-18: access of an employee to another unit for a while (a stand-in, an audit), managed by the reference-data
/// administrator in the employee card. OpenFGA holds an active grant as a tuple that expires by itself.
/// </summary>
[Tags("Employees")]
public static class UnitAccessEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/employees/{id:long}/access")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<Results<Ok<EmployeeAccessDto>, NotFound>> Get(
        long id, PartiesDbContext db, AccessStore access, TimeProvider clock, CancellationToken ct)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        var visible = await access.VisibleUnitsAsync(employee.AccountSubject, now, ct);
        var paths = visible.Select(u => units.GetValueOrDefault(u)).OfType<OrgUnit>().ToDictionary(u => u.Path.ToString());
        var sees = UnitPaths.Roots(paths.Keys).Select(p => paths[p]).Select(u => new VisibleUnitDto(u.Id, u.Name, u.Path.ToString())).ToList();

        var grants = await db.UnitAccessGrants.AsNoTracking().Where(g => g.EmployeeId == id).OrderByDescending(g => g.Id).ToListAsync(ct);
        return TypedResults.Ok(new EmployeeAccessDto(id, sees, grants.Select(g => UnitAccessGrantDto.From(g, units[g.UnitId], now)).ToList()));
    }

    [WolverinePost("/api/employees/{id:long}/access-grants")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<(Results<Created<UnitAccessGrantDto>, NotFound>, OutgoingMessages)> Grant(
        long id, GrantUnitAccessRequest request, PartiesDbContext db, ClaimsPrincipal user, TimeProvider clock, ILogger<UnitAccessGrant> logger,
        CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var unit = await db.OrgUnits.FindAsync([request.UnitId], ct) ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
        if (UnitPaths.IsWithin(unit.Path.ToString(), employee.OwnerUnitPath.ToString()))
        {
            throw new DomainException($"Работник и так видит «{unit.Name}»: подразделение входит в его собственное.");
        }

        var now = clock.GetUtcNow();
        var current = await db.UnitAccessGrants.Where(g => g.EmployeeId == id && g.UnitId == unit.Id && g.RevokedAt == null && g.ExpiresAt > now).FirstOrDefaultAsync(ct);
        if (current is not null)
        {
            throw new ConflictException($"У работника уже есть доступ к «{unit.Name}» по {current.ValidTo:dd.MM.yyyy}: отзовите его, чтобы выдать новый.");
        }

        var grant = UnitAccessGrant.Grant(
            employee, unit, request.ValidTo, request.Reason, user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name,
            now, DateOnly.FromDateTime(clock.GetLocalNow().Date), clock.LocalTimeZone);
        db.UnitAccessGrants.Add(grant);
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessGranted(logger, employee.Id, grant.Id, unit.Id, grant.ValidTo);

        // The tuple is written once the grant is committed; until then the employee sees what they saw.
        return (
            TypedResults.Created($"/api/employees/{id}/access", UnitAccessGrantDto.From(grant, unit, now)),
            [new SyncAccountAccess(employee.AccountSubject)]);
    }

    [WolverinePost("/api/employees/{id:long}/access-grants/{grantId:long}/revoke")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<(Results<Ok<UnitAccessGrantDto>, NotFound>, OutgoingMessages)> Revoke(
        long id, long grantId, PartiesDbContext db, ClaimsPrincipal user, TimeProvider clock, ILogger<UnitAccessGrant> logger, CancellationToken ct)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
        var grant = employee is null ? null : await db.UnitAccessGrants.SingleOrDefaultAsync(g => g.Id == grantId && g.EmployeeId == id, ct);
        if (employee is null || grant is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var now = clock.GetUtcNow();
        grant.Revoke(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name, now);
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRevoked(logger, employee.Id, grant.Id);

        var unit = await db.OrgUnits.AsNoTracking().SingleAsync(u => u.Id == grant.UnitId, ct);
        return (TypedResults.Ok(UnitAccessGrantDto.From(grant, unit, now)), [new SyncAccountAccess(employee.AccountSubject)]);
    }
}
