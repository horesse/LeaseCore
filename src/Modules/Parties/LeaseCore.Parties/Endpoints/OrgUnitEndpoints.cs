using System.Security.Claims;
using FluentValidation;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Parties.Endpoints;

public sealed record OrgUnitDto(long Id, long? ParentId, string Code, string Name, string Path, DateOnly ValidFrom, DateOnly? ValidTo)
{
    internal static OrgUnitDto From(OrgUnit u) => new(u.Id, u.ParentId, u.Code, u.Name, u.Path.ToString(), u.ValidFrom, u.ValidTo);
}

public sealed record CreateOrgUnitRequest(long? ParentId, string Code, string Name, DateOnly ValidFrom);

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

/// <summary>ORG-1: the org tree is shared by the tenant, so every employee can read it.</summary>
internal static class OrgUnitEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/org-units").WithTags("Org units");

        group.MapGet("/", async (PartiesDbContext db, CancellationToken ct) =>
                (await db.OrgUnits.AsNoTracking().OrderBy(u => u.Path).ToListAsync(ct)).Select(OrgUnitDto.From))
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/", async (CreateOrgUnitRequest request, PartiesDbContext db, CancellationToken ct) =>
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

                db.OrgUnits.Add(unit);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/org-units/{unit.Id}", OrgUnitDto.From(unit));
            })
            .Validate<CreateOrgUnitRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        // ORG-11: the tree moves in this request; the records of every module follow in a background job (UnitMoved).
        group.MapPost("/{id:long}/move", async Task<Results<Accepted<UnitMoveDto>, NotFound>> (
                long id, MoveOrgUnitRequest request, IDbContextOutbox<PartiesDbContext> outbox, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct) =>
            {
                var db = outbox.DbContext;
                var unit = await db.OrgUnits.FindAsync([id], ct);
                if (unit is null)
                {
                    return TypedResults.NotFound();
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
                await outbox.PublishAsync(new UnitMoved(from, to));
                await outbox.SaveChangesAndFlushMessagesAsync(ct);
                return TypedResults.Accepted($"/api/org-units/moves/{move.Id}", UnitMoveDto.From(move));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapGet("/moves", async (PartiesDbContext db, CancellationToken ct) =>
                (await db.UnitMoves.AsNoTracking().OrderByDescending(m => m.Id).Take(10).ToListAsync(ct)).Select(UnitMoveDto.From))
            .RequireAuthorization(Policies.Staff);
    }
}
