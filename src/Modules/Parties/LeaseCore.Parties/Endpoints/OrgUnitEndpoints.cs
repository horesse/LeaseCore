using System.Security.Claims;
using FluentValidation;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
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
using Wolverine.EntityFrameworkCore;
using Wolverine.Http;
using LeaseCore.SharedKernel.Tenancy;

namespace LeaseCore.Parties.Endpoints;

/// <param name="OwnPayment">ORG-16: the unit has payment methods of its own; otherwise it inherits them.</param>
/// <param name="HeadEmployeeId">The employee who heads the unit in the structure (design S6), if any.</param>
public sealed record OrgUnitDto(
    long Id, long? ParentId, string Code, string Name, string Path, DateOnly ValidFrom, DateOnly? ValidTo, bool OwnPayment = false,
    long? HeadEmployeeId = null)
{
    internal static OrgUnitDto From(OrgUnit u, bool ownPayment = false) =>
        new(u.Id, u.ParentId, u.Code, u.Name, u.Path.ToString(), u.ValidFrom, u.ValidTo, ownPayment, u.HeadEmployeeId);
}

public sealed record CreateOrgUnitRequest(long? ParentId, string Code, string Name, DateOnly ValidFrom, long? HeadEmployeeId = null);

/// <summary>Edits a unit (design S6): name, head and the period it is active; <paramref name="ValidTo"/> null keeps it open.</summary>
public sealed record UpdateOrgUnitRequest(string Name, DateOnly ValidFrom, DateOnly? ValidTo, long? HeadEmployeeId = null);

/// <summary>ORG-11: the new parent of the unit.</summary>
public sealed record MoveOrgUnitRequest(long ParentId);

/// <summary>ORG-11: a move and its background job; <see cref="CompletedAt"/> is null while the records are moving.</summary>
public sealed record UnitMoveDto(
    long Id, long UnitId, string UnitName, string FromPath, string ToPath, string? RequestedByName, DateTimeOffset RequestedAt, DateTimeOffset? CompletedAt,
    int? Records)
{
    internal static UnitMoveDto From(UnitMove m) => new(m.Id, m.UnitId, m.UnitName, m.FromPath, m.ToPath, m.RequestedByName, m.RequestedAt, m.CompletedAt, m.Records);
}

public sealed class CreateOrgUnitRequestValidator : AbstractValidator<CreateOrgUnitRequest>
{
    public CreateOrgUnitRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateOrgUnitRequestValidator : AbstractValidator<UpdateOrgUnitRequest>
{
    public UpdateOrgUnitRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.ValidTo).GreaterThan(r => r.ValidFrom).When(r => r.ValidTo is not null)
            .WithMessage("Дата «Действует по» должна быть позже даты «Действует с».");
    }
}

/// <summary>ORG-1: the org tree is shared by the tenant, so every employee can read it.</summary>
[Tags("Org units")]
public static class OrgUnitEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/org-units")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IEnumerable<OrgUnitDto>> List(PartiesDbContext db, CancellationToken ct)
    {
        var own = (await db.UnitPaymentSettings.Select(s => s.UnitId).ToListAsync(ct)).ToHashSet();
        return (await db.OrgUnits.AsNoTracking().OrderBy(u => u.Path).ToListAsync(ct)).Select(u => OrgUnitDto.From(u, own.Contains(u.Id)));
    }

    [WolverinePost("/api/org-units")]
    [RequiresFeature(Features.OrgStructure)]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<(Created<OrgUnitDto>, OutgoingMessages)> Create(
        CreateOrgUnitRequest request, PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        OrgUnit unit;
        if (request.ParentId is { } parentId)
        {
            var parent = await db.OrgUnits.FindAsync([parentId], ct)
                ?? throw new NotFoundException($"Подразделение {parentId} не найдено.");
            unit = parent.CreateChild(request.Code, request.Name, request.ValidFrom);
        }
        else if (await db.OrgUnits.AnyAsync(ct))
        {
            throw new DomainException("Головная организация уже создана: укажите родительское подразделение.");
        }
        else
        {
            unit = OrgUnit.CreateRoot(request.Code, request.Name, request.ValidFrom);
        }

        if (await db.OrgUnits.AnyAsync(u => u.Code == unit.Code, ct))
        {
            throw new ConflictException($"Подразделение с кодом «{unit.Code}» уже есть.");
        }

        unit.SetHead(await HeadAsync(request.HeadEmployeeId, db, ct), DateOnly.FromDateTime(clock.GetLocalNow().Date));
        db.OrgUnits.Add(unit);
        await db.SaveChangesAsync(ct);

        // ORG-17: the unit enters OpenFGA under its parent once it is committed.
        return (TypedResults.Created($"/api/org-units/{unit.Id}", OrgUnitDto.From(unit)), [new SyncUnitAccess(unit.Id)]);
    }

    // Вне ТЗ: rename and set the period; a unit closes after its children and once nobody works in it.
    [WolverinePut("/api/org-units/{id:long}")]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<Results<Ok<OrgUnitDto>, NotFound>> Update(
        long id, UpdateOrgUnitRequest request, PartiesDbContext db, TimeProvider clock, ILogger<OrgUnit> logger, CancellationToken ct)
    {
        var unit = await db.OrgUnits.FindAsync([id], ct);
        if (unit is null)
        {
            return TypedResults.NotFound();
        }

        var parent = unit.ParentId is { } parentId ? await db.OrgUnits.FindAsync([parentId], ct) : null;
        var children = await db.OrgUnits.Where(u => u.ParentId == id).ToListAsync(ct);

        // Employees of the unit: nobody may have started in it before it opens or still work in it when it closes.
        var assignments = await db.Employees.AsNoTracking()
            .SelectMany(e => e.Assignments.Where(a => a.UnitId == id).Select(a => new { a.From, a.To, e.DismissedOn, e.PersonnelNumber }))
            .ToListAsync(ct);
        if (assignments.OrderBy(a => a.From).FirstOrDefault(a => a.From < request.ValidFrom) is { } early)
        {
            throw new DomainException($"Сотрудник {early.PersonnelNumber} числится в подразделении с {early.From:dd.MM.yyyy}: «Действует с» не позже этой даты.");
        }

        if (request.ValidTo is { } until
            && assignments.FirstOrDefault(a => (a.To ?? a.DismissedOn) is not { } left || left > until) is { } staying)
        {
            throw new DomainException($"В подразделении работает сотрудник {staying.PersonnelNumber}: переведите его или оформите увольнение не позже {until:dd.MM.yyyy}.");
        }

        unit.Change(request.Name, request.ValidFrom, request.ValidTo, parent, children);
        if (request.HeadEmployeeId != unit.HeadEmployeeId)
        {
            unit.SetHead(await HeadAsync(request.HeadEmployeeId, db, ct), DateOnly.FromDateTime(clock.GetLocalNow().Date));
        }

        await db.SaveChangesAsync(ct);
        PartiesLog.OrgUnitChanged(logger, unit.Id, unit.ValidTo);
        return TypedResults.Ok(OrgUnitDto.From(unit));
    }

    // ORG-11: the tree moves in this request; the records of every module follow in a background job (UnitMoved).
    [WolverinePost("/api/org-units/{id:long}/move")]
    [RequiresFeature(Features.OrgStructure)]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    public static async Task<(Results<Accepted<UnitMoveDto>, NotFound>, OutgoingMessages)> Move(
        long id, MoveOrgUnitRequest request, PartiesDbContext db, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct)
    {
        var unit = await db.OrgUnits.FindAsync([id], ct);
        if (unit is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var parent = await db.OrgUnits.FindAsync([request.ParentId], ct) ?? throw new NotFoundException($"Подразделение {request.ParentId} не найдено.");
        if (await db.UnitMoves.AnyAsync(m => m.CompletedAt == null, ct))
        {
            throw new ConflictException("Идёт пересчёт путей после предыдущего переноса: дождитесь его окончания.");
        }

        var from = unit.Path.ToString();
        var now = clock.GetUtcNow();
        unit.MoveUnder(parent, DateOnly.FromDateTime(clock.GetLocalNow().Date));
        var to = unit.Path.ToString();
        var below = await db.OrgUnits.Where(u => u.Id != unit.Id && u.Path.IsDescendantOf(new LTree(from))).ToListAsync(ct);
        foreach (var child in below)
        {
            child.Rebase(from, to);
        }

        var move = UnitMove.Start(unit, from, user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name, now);
        db.UnitMoves.Add(move);
        await db.SaveChangesAsync(ct);

        // The tree and the event commit together (Wolverine's transactional middleware): the modules follow only a saved move.
        // OpenFGA hangs the unit under its new parent at once (ORG-17); the paths the filters compare with follow the records.
        return (TypedResults.Accepted($"/api/org-units/moves/{move.Id}", UnitMoveDto.From(move)), [new UnitMoved(from, to), new SyncUnitAccess(unit.Id)]);
    }

    private static async Task<Employee?> HeadAsync(long? employeeId, PartiesDbContext db, CancellationToken ct) => employeeId is { } id
        ? await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException($"Сотрудник {id} не найден.")
        : null;

    [NonTransactional]
    [WolverineGet("/api/org-units/moves")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IEnumerable<UnitMoveDto>> Moves(PartiesDbContext db, CancellationToken ct) =>
        (await db.UnitMoves.AsNoTracking().OrderByDescending(m => m.Id).Take(10).ToListAsync(ct)).Select(UnitMoveDto.From);
}
