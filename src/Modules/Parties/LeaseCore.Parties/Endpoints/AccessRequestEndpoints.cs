using FluentValidation;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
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

/// <summary>ORG-20: what the caller may do with an access request.</summary>
public enum AccessRequestAction
{
    Approve,
    Reject,

    /// <summary>The requester withdraws a pending request.</summary>
    Cancel,
}

/// <summary>ORG-22: a request for access to a unit, as the requester and the approver see it.</summary>
/// <param name="RequesterUnitName">Where the requester worked when they asked.</param>
/// <param name="Comment">Why it was rejected.</param>
public sealed record UnitAccessRequestDto(
    long Id, long UnitId, string UnitName, string UnitPath, string? RequestedByName, string RequesterUnitName, DateOnly ValidTo, string Reason,
    UnitAccessRequestState State, DateTimeOffset RequestedAt, string? DecidedByName, DateTimeOffset? DecidedAt, string? Comment,
    IReadOnlyList<AccessRequestAction> Actions);

/// <summary>ORG-22: the caller's own requests and the pending ones they decide; <paramref name="Approves"/> says they decide any.</summary>
public sealed record AccessRequestsDto(IReadOnlyList<UnitAccessRequestDto> Mine, IReadOnlyList<UnitAccessRequestDto> Incoming, bool Approves);

/// <summary>ORG-22: access to <paramref name="UnitId"/> and below it up to <paramref name="ValidTo"/> inclusive.</summary>
public sealed record AskUnitAccessRequest(long UnitId, DateOnly ValidTo, string Reason);

/// <param name="Comment">Required to reject.</param>
public sealed record DecideAccessRequest(string? Comment);

public sealed class AskUnitAccessRequestValidator : AbstractValidator<AskUnitAccessRequest>
{
    public AskUnitAccessRequestValidator()
    {
        RuleFor(r => r.UnitId).GreaterThan(0);
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>
/// ORG-22: an employee asks for access to another unit for a while; the head of that unit (or of a unit above it) or
/// the reference-data administrator approves, which is an ordinary grant (ORG-18), or rejects with a reason. The one who
/// asked does not approve (ORG-21). Who heads which unit is a unit role in OpenFGA (<c>approve_access</c>).
/// </summary>
[Tags("AccessRequests")]
public static class AccessRequestEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access-requests")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<AccessRequestsDto> List(PartiesDbContext db, CallerAccess access, AccessResolver resolver, HttpContext http, CancellationToken ct)
    {
        var subject = access.Subject!;
        var approvable = await ApprovableAsync(access, resolver, ct);
        var mine = await db.UnitAccessRequests.AsNoTracking().Where(r => r.RequestedBy == subject).OrderByDescending(r => r.Id).Take(50).ToListAsync(ct);
        var pending = db.UnitAccessRequests.AsNoTracking().Where(r => r.State == UnitAccessRequestState.Pending);
        var incoming = approvable is null
            ? await pending.OrderBy(r => r.Id).ToListAsync(ct)
            : approvable.Count == 0 ? [] : await pending.Where(r => approvable.Contains(r.UnitId)).OrderBy(r => r.Id).ToListAsync(ct);
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return new AccessRequestsDto(
            mine.Select(r => ToDto(r, units, approvable, http)).ToList(),
            incoming.Select(r => ToDto(r, units, approvable, http)).ToList(),
            approvable is null || approvable.Count > 0);
    }

    [WolverinePost("/api/access-requests")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Created<UnitAccessRequestDto>> Ask(
        AskUnitAccessRequest request, PartiesDbContext db, CallerAccess access, AccessResolver resolver, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var subject = access.Subject!;
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.AccountSubject == subject, ct)
            ?? throw new ForbiddenException("Доступ к подразделению запрашивает работник компании: ваша учётная запись не привязана к работнику.");
        var unit = await db.OrgUnits.FindAsync([request.UnitId], ct) ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
        if (UnitPaths.IsWithin(unit.Path.ToString(), employee.OwnerUnitPath.ToString()))
        {
            throw new DomainException($"Вы и так видите «{unit.Name}»: подразделение входит в ваше собственное.");
        }

        var now = clock.GetUtcNow();
        if (await db.UnitAccessGrants.AnyAsync(g => g.EmployeeId == employee.Id && g.UnitId == unit.Id && g.RevokedAt == null && g.ExpiresAt > now, ct))
        {
            throw new ConflictException($"У вас уже есть доступ к «{unit.Name}».");
        }

        if (await db.UnitAccessRequests.AnyAsync(r => r.EmployeeId == employee.Id && r.UnitId == unit.Id && r.State == UnitAccessRequestState.Pending, ct))
        {
            throw new ConflictException($"Запрос доступа к «{unit.Name}» уже ждёт решения.");
        }

        var asked = UnitAccessRequest.Ask(
            employee, unit, request.ValidTo, request.Reason, subject, Name(http), now, DateOnly.FromDateTime(clock.GetLocalNow().Date));
        db.UnitAccessRequests.Add(asked);
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequested(logger, employee.Id, asked.Id, unit.Id);

        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return TypedResults.Created("/api/access-requests", ToDto(asked, units, await ApprovableAsync(access, resolver, ct), http));
    }

    [WolverinePost("/api/access-requests/{id:long}/approve")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<(Results<Ok<UnitAccessRequestDto>, NotFound>, OutgoingMessages)> Approve(
        long id, PartiesDbContext db, CallerAccess access, AccessResolver resolver, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var approvable = await ApprovableAsync(access, resolver, ct);
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (request is null || !Decides(approvable, request))
        {
            return (TypedResults.NotFound(), []);
        }

        // ORG-21: the one who asked does not approve their own access.
        SeparationOfDuties.Of(http).Ensure(
            access.Subject, [request.RequestedBy], "Свой запрос доступа одобряет руководитель подразделения или администратор НСИ.");
        var employee = await AccessRequestDirectory.RequesterAsync(db, request.EmployeeId, ct);
        var unit = await db.OrgUnits.SingleAsync(u => u.Id == request.UnitId, ct);
        var now = clock.GetUtcNow();
        if (await db.UnitAccessGrants.AnyAsync(g => g.EmployeeId == employee.Id && g.UnitId == unit.Id && g.RevokedAt == null && g.ExpiresAt > now, ct))
        {
            throw new ConflictException($"У работника уже есть доступ к «{unit.Name}»: отклоните запрос или дождитесь конца доступа.");
        }

        var grant = UnitAccessGrant.Grant(
            employee, unit, request.ValidTo, $"По запросу: {request.Reason}", access.Subject, Name(http), now, DateOnly.FromDateTime(clock.GetLocalNow().Date),
            clock.LocalTimeZone);
        db.UnitAccessGrants.Add(grant);
        await db.SaveChangesAsync(ct);
        request.Approve(grant, access.Subject, Name(http), now);
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessGranted(logger, employee.Id, grant.Id, unit.Id, grant.ValidTo);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);

        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return (TypedResults.Ok(ToDto(request, units, approvable, http)), [new SyncAccountAccess(employee.AccountSubject)]);
    }

    [WolverinePost("/api/access-requests/{id:long}/reject")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<UnitAccessRequestDto>, NotFound>> Reject(
        long id, DecideAccessRequest decision, PartiesDbContext db, CallerAccess access, AccessResolver resolver, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var approvable = await ApprovableAsync(access, resolver, ct);
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (request is null || !Decides(approvable, request))
        {
            return TypedResults.NotFound();
        }

        request.Reject(decision.Comment, access.Subject, Name(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);
        return TypedResults.Ok(ToDto(request, await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct), approvable, http));
    }

    [WolverinePost("/api/access-requests/{id:long}/cancel")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<UnitAccessRequestDto>, NotFound>> Cancel(
        long id, PartiesDbContext db, CallerAccess access, AccessResolver resolver, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id && r.RequestedBy == access.Subject, ct);
        if (request is null)
        {
            return TypedResults.NotFound();
        }

        request.Cancel(access.Subject, Name(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return TypedResults.Ok(ToDto(request, units, await ApprovableAsync(access, resolver, ct), http));
    }

    /// <summary>The units whose requests the caller decides: <c>null</c> for all of them (the reference-data administrator).</summary>
    private static async Task<IReadOnlySet<long>?> ApprovableAsync(CallerAccess access, AccessResolver resolver, CancellationToken ct) =>
        access.Has(AccessModel.CompanyRelations.ReferenceAdmin)
            ? null
            : access.Has(AccessModel.CompanyRelations.UnitHead)
                ? (await resolver.RoleUnitsAsync(access.Subject!, AccessModel.HeadRole, ct)).ToHashSet()
                : new HashSet<long>();

    private static bool Decides(IReadOnlySet<long>? approvable, UnitAccessRequest request) => approvable is null || approvable.Contains(request.UnitId);

    private static UnitAccessRequestDto ToDto(UnitAccessRequest r, IReadOnlyDictionary<long, OrgUnit> units, IReadOnlySet<long>? approvable, HttpContext http)
    {
        var unit = units[r.UnitId];
        var subject = CallerAccess.Of(http).Subject;
        var pending = r.State == UnitAccessRequestState.Pending;
        var deciding = pending && Decides(approvable, r);
        return new UnitAccessRequestDto(
            r.Id, r.UnitId, unit.Name, unit.Path.ToString(), r.RequestedByName, units.GetValueOrDefault(r.RequesterUnitId)?.Name ?? string.Empty,
            r.ValidTo, r.Reason, r.State, r.RequestedAt, r.DecidedByName, r.DecidedAt, r.Comment,
            RecordActions.Of(
                (AccessRequestAction.Approve, deciding && SeparationOfDuties.Of(http).Allows(subject, [r.RequestedBy])),
                (AccessRequestAction.Reject, deciding),
                (AccessRequestAction.Cancel, pending && r.RequestedBy == subject)));
    }

    private static string? Name(HttpContext http) => http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name;
}

/// <summary>ORG-22: the approver of a request may not see the unit the requester works in.</summary>
[SystemHandler("Reads the employee who asked for access, whatever unit they work in, to grant it.")]
internal static class AccessRequestDirectory
{
    public static async Task<Employee> RequesterAsync(PartiesDbContext db, long employeeId, CancellationToken ct) =>
        await db.Employees.IgnoreQueryFilters().SingleAsync(e => e.Id == employeeId, ct);
}
