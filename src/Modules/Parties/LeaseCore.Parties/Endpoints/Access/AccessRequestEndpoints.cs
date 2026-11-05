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

namespace LeaseCore.Parties.Endpoints.Access;

/// <summary>Design A9: the tabs of the requests.</summary>
public enum AccessRequestTab
{
    Pending,
    Decided,
}

/// <summary>ORG-20: what the caller may do with an access request.</summary>
public enum AccessRequestAction
{
    Approve,
    Reject,

    /// <summary>The requester withdraws a pending request.</summary>
    Cancel,
}

/// <summary>Design A9: a request for a role in a unit, as the requester and the one who decides see it.</summary>
/// <param name="RequesterUnitName">Where the requester worked when they asked.</param>
/// <param name="Decider">Who decides: «Гомельский Г. Г.», «руководитель не назначен → Козлов К. К.».</param>
/// <param name="Comment">Why it was rejected.</param>
public sealed record AccessRequestRow(
    long Id, long EmployeeId, string EmployeeName, string RequesterUnitName, long UnitId, string UnitName, long? RoleId, string? RoleName,
    DateOnly ValidTo, string Reason, UnitAccessRequestState State, DateTimeOffset RequestedAt, string Decider, string? DecidedByName,
    DateTimeOffset? DecidedAt, string? Comment, long? AssignmentId, IReadOnlyList<AccessRequestAction> Actions);

public sealed record AccessRequestCounts(int Pending, int Decided);

/// <summary>Design A9: the requests the caller decides (all of them for an administrator of access) and their own.</summary>
/// <param name="Decides">The caller decides any request at all.</param>
public sealed record AccessRequestPage(IReadOnlyList<AccessRequestRow> Items, AccessRequestCounts Counts, IReadOnlyList<AccessRequestRow> Mine, bool Decides);

/// <summary>A role that may be asked for: neither the base role nor one of the whole company.</summary>
public sealed record RequestableRoleDto(long Id, string Name, string Description);

/// <summary>ORG-22: <paramref name="RoleId"/> in <paramref name="UnitId"/> and below it up to <paramref name="ValidTo"/> inclusive.</summary>
public sealed record AskAccessRequest(long UnitId, long RoleId, DateOnly ValidTo, string Reason);

/// <param name="Comment">Required to reject.</param>
public sealed record DecideAccessRequest(string? Comment);

/// <summary>Design A9 «Настройки подразделений»: a unit, its head and how it takes requests.</summary>
public sealed record UnitAccessSettingsDto(long UnitId, string UnitName, string UnitPath, string? HeadName, bool AcceptsRequests, int MaxDays);

public sealed record SaveUnitAccessSettingsRequest(bool AcceptsRequests, int MaxDays);

public sealed class AskAccessRequestValidator : AbstractValidator<AskAccessRequest>
{
    public AskAccessRequestValidator()
    {
        RuleFor(r => r.UnitId).GreaterThan(0);
        RuleFor(r => r.RoleId).GreaterThan(0);
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class SaveUnitAccessSettingsRequestValidator : AbstractValidator<SaveUnitAccessSettingsRequest>
{
    public SaveUnitAccessSettingsRequestValidator() => RuleFor(r => r.MaxDays).InclusiveBetween(1, UnitAccessSettings.Limit);
}

/// <summary>
/// Design A9 (ORG-22): an employee asks for a role in another unit for a while; the head of that unit decides, if there is
/// none the nearest head above, otherwise the administrator of access; a holder of <c>access.approve</c> in the unit
/// decides too. An approval is an assignment with an end (design A7); the one who asked does not approve (ORG-21).
/// </summary>
[Tags("Access")]
public static class AccessRequestEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/requests")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<AccessRequestPage> List(
        AccessRequestTab? tab, PartiesDbContext db, CallerAccess access, UnitScope scope, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var deciding = await DecidingAsync(db, access, scope, ct);
        var subject = access.Subject!;
        var all = await db.UnitAccessRequests.AsNoTracking().OrderByDescending(r => r.Id).ToListAsync(ct);
        var mine = all.Where(r => r.RequestedBy == subject).Take(50).ToList();
        var mineDecided = all.Where(r => deciding.Decides(r) || r.DecidedBy == subject).ToList();
        var pending = mineDecided.Where(r => r.State == UnitAccessRequestState.Pending).OrderBy(r => r.Id).ToList();
        var decided = mineDecided.Where(r => r.State != UnitAccessRequestState.Pending).ToList();
        var items = tab == AccessRequestTab.Decided ? decided.Take(200).ToList() : pending;
        var rows = await RowsAsync(db, [.. items, .. mine], deciding, http, ct);
        return new AccessRequestPage(
            [.. items.Select(r => rows[r.Id])], new AccessRequestCounts(pending.Count, decided.Count), [.. mine.Select(r => rows[r.Id])],
            deciding.Everything || deciding.Units.Count > 0);
    }

    [NonTransactional]
    [WolverineGet("/api/access/requestable-roles")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IReadOnlyList<RequestableRoleDto>> RequestableRoles(PartiesDbContext db, CancellationToken ct) =>
        [.. (await db.AccessRoles.AsNoTracking().Where(r => r.DeletedAt == null && r.Code != AccessRole.BaseCode).ToListAsync(ct))
            .Where(r => !r.CompanyOnly)
            .OrderBy(r => r.Name, StringComparer.CurrentCulture)
            .Select(r => new RequestableRoleDto(r.Id, r.Name, r.Description))];

    [WolverinePost("/api/access/requests")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Created<AccessRequestRow>> Ask(
        AskAccessRequest request, PartiesDbContext db, CallerAccess access, UnitScope scope, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var subject = access.Subject!;
        var employee = await AccessDirectory.Employees(db).SingleOrDefaultAsync(e => e.AccountSubject == subject && e.DismissedOn == null, ct)
            ?? throw new ForbiddenException("Доступ к подразделению запрашивает сотрудник компании: ваша учётная запись не привязана к сотруднику.");
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == request.UnitId, ct)
            ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
        var role = await db.AccessRoles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == request.RoleId && r.DeletedAt == null, ct)
            ?? throw new NotFoundException($"Роль {request.RoleId} не найдена.");
        if (await db.UnitAccessRequests.AnyAsync(r => r.EmployeeId == employee.Id && r.UnitId == unit.Id && r.State == UnitAccessRequestState.Pending, ct))
        {
            throw new ConflictException($"Запрос доступа к «{unit.Name}» уже ждёт решения.");
        }

        var today = AccessAssignmentEndpoints.Today(clock);
        if (await AccessDirectory.ActiveAssignments(db, today).AnyAsync(a => a.EmployeeId == employee.Id && a.RoleId == role.Id && a.UnitId == unit.Id, ct))
        {
            throw new ConflictException($"Роль «{role.Name}» в «{unit.Name}» у вас уже есть.");
        }

        var settings = await db.UnitAccessSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UnitId == unit.Id, ct);
        var asked = UnitAccessRequest.Ask(
            employee, unit, role, settings, request.ValidTo, request.Reason, subject, AccessRoleEndpoints.Name(http), clock.GetUtcNow(), today);
        db.UnitAccessRequests.Add(asked);
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequested(logger, employee.Id, asked.Id, unit.Id);

        var rows = await RowsAsync(db, [asked], await DecidingAsync(db, access, scope, ct), http, ct);
        return TypedResults.Created("/api/access/requests", rows[asked.Id]);
    }

    [WolverinePost("/api/access/requests/{id:long}/approve")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<(Results<Ok<AccessRequestRow>, NotFound>, OutgoingMessages)> Approve(
        long id, PartiesDbContext db, CallerAccess access, UnitScope scope, HttpContext http, TimeProvider clock, ILogger<UnitAccessRequest> logger,
        CancellationToken ct)
    {
        var deciding = await DecidingAsync(db, access, scope, ct);
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (request is null || !deciding.Decides(request))
        {
            return (TypedResults.NotFound(), []);
        }

        // ORG-21: the one who asked does not approve their own access.
        SeparationOfDuties.Of(http).Ensure(access.Subject, [request.RequestedBy], "Свой запрос доступа одобряет руководитель подразделения или администратор доступа.");
        var employee = await AccessDirectory.Employees(db).SingleAsync(e => e.Id == request.EmployeeId, ct);
        var unit = await db.OrgUnits.AsNoTracking().SingleAsync(u => u.Id == request.UnitId, ct);
        var now = clock.GetUtcNow();
        var today = AccessAssignmentEndpoints.Today(clock);
        request.Approve(access.Subject, AccessRoleEndpoints.Name(http), now);
        var role = await db.AccessRoles.AsNoTracking().SingleAsync(r => r.Id == request.RoleId, ct);
        var assignment = AccessAssignment.Assign(
            employee, role, unit, includeChildren: true, today, request.ValidTo, $"Запрос №{request.Id}: {request.Reason}", access.Subject,
            AccessRoleEndpoints.Name(http), now, today, request.Id);
        db.AccessAssignments.Add(assignment);
        await db.SaveChangesAsync(ct);
        request.Link(assignment);
        await db.SaveChangesAsync(ct);
        PartiesLog.AssignmentMade(logger, employee.Id, assignment.Id, role.Id, unit.Id);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);

        var rows = await RowsAsync(db, [request], deciding, http, ct);
        return (TypedResults.Ok(rows[request.Id]), EmployeeAccess.Sync(employee));
    }

    [WolverinePost("/api/access/requests/{id:long}/reject")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<AccessRequestRow>, NotFound>> Reject(
        long id, DecideAccessRequest decision, PartiesDbContext db, CallerAccess access, UnitScope scope, HttpContext http, TimeProvider clock,
        ILogger<UnitAccessRequest> logger, CancellationToken ct)
    {
        var deciding = await DecidingAsync(db, access, scope, ct);
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
        if (request is null || !deciding.Decides(request))
        {
            return TypedResults.NotFound();
        }

        request.Reject(decision.Comment, access.Subject, AccessRoleEndpoints.Name(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);
        return TypedResults.Ok((await RowsAsync(db, [request], deciding, http, ct))[request.Id]);
    }

    [WolverinePost("/api/access/requests/{id:long}/cancel")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<AccessRequestRow>, NotFound>> Cancel(
        long id, PartiesDbContext db, CallerAccess access, UnitScope scope, HttpContext http, TimeProvider clock, ILogger<UnitAccessRequest> logger,
        CancellationToken ct)
    {
        var request = await db.UnitAccessRequests.SingleOrDefaultAsync(r => r.Id == id && r.RequestedBy == access.Subject, ct);
        if (request is null)
        {
            return TypedResults.NotFound();
        }

        request.Cancel(access.Subject, AccessRoleEndpoints.Name(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        PartiesLog.AccessRequestDecided(logger, request.Id, request.State);
        return TypedResults.Ok((await RowsAsync(db, [request], await DecidingAsync(db, access, scope, ct), http, ct))[request.Id]);
    }

    [NonTransactional]
    [WolverineGet("/api/access/unit-settings")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<UnitAccessSettingsDto>> Settings(PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = AccessAssignmentEndpoints.Today(clock);
        var units = await db.OrgUnits.AsNoTracking().ToListAsync(ct);
        var settings = await db.UnitAccessSettings.AsNoTracking().ToDictionaryAsync(s => s.UnitId, ct);
        var names = await AccessDirectory.NamesAsync(db, units.Select(u => u.HeadEmployeeId).OfType<long>(), ct);
        return [.. units.Where(u => u.IsActiveOn(today)).OrderBy(u => u.Path.ToString(), StringComparer.Ordinal).Select(u =>
        {
            var s = settings.GetValueOrDefault(u.Id);
            return new UnitAccessSettingsDto(
                u.Id, u.Name, u.Path.ToString(), u.HeadEmployeeId is { } head ? names.GetValueOrDefault(head)?.ShortName : null,
                s?.AcceptsRequests ?? true, s?.MaxDays ?? UnitAccessSettings.DefaultMaxDays);
        })];
    }

    [WolverinePut("/api/access/unit-settings/{unitId:long}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<UnitAccessSettingsDto>, NotFound>> SaveSettings(
        long unitId, SaveUnitAccessSettingsRequest request, PartiesDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var unit = await db.OrgUnits.AsNoTracking().SingleOrDefaultAsync(u => u.Id == unitId, ct);
        if (unit is null)
        {
            return TypedResults.NotFound();
        }

        var settings = await db.UnitAccessSettings.SingleOrDefaultAsync(s => s.UnitId == unitId, ct);
        if (settings is null)
        {
            settings = UnitAccessSettings.For(unitId);
            db.UnitAccessSettings.Add(settings);
        }

        settings.Change(request.AcceptsRequests, request.MaxDays, AccessRoleEndpoints.Subject(http), clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        var head = unit.HeadEmployeeId is { } id ? (await AccessDirectory.NamesAsync(db, [id], ct)).GetValueOrDefault(id)?.ShortName : null;
        return TypedResults.Ok(new UnitAccessSettingsDto(unit.Id, unit.Name, unit.Path.ToString(), head, settings.AcceptsRequests, settings.MaxDays));
    }

    /// <summary>
    /// Whose requests the caller decides: every one for an administrator of access; otherwise those of the units they head
    /// as the nearest head (<see cref="Deciders"/>) and of the units where they hold <c>access.approve</c>.
    /// </summary>
    private static async Task<Deciding> DecidingAsync(PartiesDbContext db, CallerAccess access, UnitScope scope, CancellationToken ct)
    {
        if (access.Holds(Permissions.AccessAdmin))
        {
            return new Deciding(true, new HashSet<long>());
        }

        var units = await db.OrgUnits.AsNoTracking().ToListAsync(ct);
        var me = await AccessDirectory.Employees(db).Where(e => e.AccountSubject == access.Subject).Select(e => (long?)e.Id).SingleOrDefaultAsync(ct);
        var deciders = await DecidersAsync(db, units, ct);
        var decided = units
            .Where(u => (me is { } id && deciders.GetValueOrDefault(u.Id).Head == id) || scope.Holds(Permissions.AccessApprove, u.Path.ToString()))
            .Select(u => u.Id)
            .ToHashSet();
        return new Deciding(false, decided);
    }

    /// <summary>The nearest head of each unit, up the tree, and whether it is the unit's own.</summary>
    private static async Task<Dictionary<long, (long? Head, bool Own)>> DecidersAsync(PartiesDbContext db, IReadOnlyList<OrgUnit> units, CancellationToken ct)
    {
        var working = (await AccessDirectory.Employees(db).Where(e => e.DismissedOn == null).Select(e => e.Id).ToListAsync(ct)).ToHashSet();
        var byId = units.ToDictionary(u => u.Id);
        var result = new Dictionary<long, (long? Head, bool Own)>();
        foreach (var unit in units)
        {
            var own = true;
            for (var u = unit; u is not null; u = u.ParentId is { } parent ? byId.GetValueOrDefault(parent) : null)
            {
                if (u.HeadEmployeeId is { } head && working.Contains(head))
                {
                    result[unit.Id] = (head, own);
                    break;
                }

                own = false;
            }
        }

        return result;
    }

    private static async Task<Dictionary<long, AccessRequestRow>> RowsAsync(
        PartiesDbContext db, IReadOnlyCollection<UnitAccessRequest> requests, Deciding deciding, HttpContext http, CancellationToken ct)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var units = await db.OrgUnits.AsNoTracking().ToListAsync(ct);
        var byId = units.ToDictionary(u => u.Id);
        var deciders = await DecidersAsync(db, units, ct);
        var names = await AccessDirectory.NamesAsync(
            db, requests.Select(r => r.EmployeeId).Concat(deciders.Values.Select(d => d.Head).OfType<long>()), ct);
        var roleIds = requests.Select(r => r.RoleId).OfType<long>().Distinct().ToList();
        var roles = await db.AccessRoles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Name, ct);
        var subject = CallerAccess.Of(http).Subject;
        var duties = SeparationOfDuties.Of(http);
        return requests.DistinctBy(r => r.Id).ToDictionary(r => r.Id, r =>
        {
            var pending = r.State == UnitAccessRequestState.Pending;
            var decides = pending && deciding.Decides(r);
            var decider = deciders.GetValueOrDefault(r.UnitId);
            var head = decider.Head is { } id ? names.GetValueOrDefault(id)?.ShortName : null;
            return new AccessRequestRow(
                r.Id, r.EmployeeId, names.GetValueOrDefault(r.EmployeeId)?.FullName ?? r.RequestedByName ?? string.Empty,
                byId.GetValueOrDefault(r.RequesterUnitId)?.Name ?? string.Empty, r.UnitId, byId.GetValueOrDefault(r.UnitId)?.Name ?? string.Empty,
                r.RoleId, r.RoleId is { } role ? roles.GetValueOrDefault(role) : null, r.ValidTo, r.Reason, r.State, r.RequestedAt,
                head is null ? "руководитель не назначен → администратор доступа" : decider.Own ? head : $"руководитель не назначен → {head}",
                r.DecidedByName, r.DecidedAt, r.Comment, r.AssignmentId,
                RecordActions.Of(
                    (AccessRequestAction.Approve, decides && r.RoleId is not null && duties.Allows(subject, [r.RequestedBy])),
                    (AccessRequestAction.Reject, decides),
                    (AccessRequestAction.Cancel, pending && r.RequestedBy == subject)));
        });
    }

    private sealed record Deciding(bool Everything, IReadOnlySet<long> Units)
    {
        public bool Decides(UnitAccessRequest request) => Everything || Units.Contains(request.UnitId);
    }
}
