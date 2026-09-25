using FluentValidation;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Endpoints;

public sealed record OrgUnitDto(long Id, long? ParentId, string Code, string Name, string Path, DateOnly ValidFrom, DateOnly? ValidTo)
{
    internal static OrgUnitDto From(OrgUnit u) => new(u.Id, u.ParentId, u.Code, u.Name, u.Path.ToString(), u.ValidFrom, u.ValidTo);
}

public sealed record CreateOrgUnitRequest(long? ParentId, string Code, string Name, DateOnly ValidFrom);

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
    }
}
