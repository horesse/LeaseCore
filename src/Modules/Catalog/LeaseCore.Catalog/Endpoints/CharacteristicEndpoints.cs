using FluentValidation;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Persistence;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Catalog.Endpoints;

public sealed record CharacteristicDto(
    long Id,
    string Code,
    string Name,
    CharacteristicType Type,
    string? DictionaryCode,
    string? Unit,
    string? Hint,
    bool IsSensitive,
    CharacteristicRules Rules,
    bool IsInUse,
    bool IsArchived)
{
    internal static CharacteristicDto From(CharacteristicDefinition c) =>
        new(c.Id, c.Code, c.Name, c.Type, c.DictionaryCode, c.Unit, c.Hint, c.IsSensitive, c.Rules, c.IsInUse, c.IsArchived);
}

public sealed record SaveCharacteristicRequest(
    string Code,
    string Name,
    CharacteristicType Type,
    string? DictionaryCode,
    string? Unit,
    string? Hint,
    bool IsSensitive,
    CharacteristicRules? Rules);

public sealed class SaveCharacteristicRequestValidator : AbstractValidator<SaveCharacteristicRequest>
{
    public SaveCharacteristicRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Type).IsInEnum();
        RuleFor(r => r.Unit).MaximumLength(40);
        RuleFor(r => r.Hint).MaximumLength(1000);
    }
}

/// <summary>CHR-1 and CHR-5. Maintained by the reference-data administrator, readable by all staff.</summary>
internal static class CharacteristicEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/characteristics").WithTags("Catalog");

        group.MapGet("/", async (bool? includeArchived, CatalogDbContext db, CancellationToken ct) =>
                (await db.Characteristics.AsNoTracking()
                    .Where(c => includeArchived == true || !c.IsArchived)
                    .OrderBy(c => c.Name)
                    .ToListAsync(ct))
                .Select(CharacteristicDto.From))
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}", async Task<Results<Ok<CharacteristicDto>, NotFound>> (long id, CatalogDbContext db, CancellationToken ct) =>
                await db.Characteristics.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } c
                    ? TypedResults.Ok(CharacteristicDto.From(c))
                    : TypedResults.NotFound())
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/", async (SaveCharacteristicRequest request, CatalogDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct) =>
            {
                await EnsureDictionaryExistsAsync(request.DictionaryCode, null, bus, clock, ct);
                var definition = CharacteristicDefinition.Create(
                    request.Code, request.Name, request.Type, request.DictionaryCode, request.Rules ?? CharacteristicRules.None,
                    request.Unit, request.Hint, request.IsSensitive);
                if (await db.Characteristics.AnyAsync(c => c.Code == definition.Code, ct))
                {
                    throw new ConflictException($"Характеристика с кодом «{definition.Code}» уже есть.");
                }

                db.Characteristics.Add(definition);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/characteristics/{definition.Id}", CharacteristicDto.From(definition));
            })
            .Validate<SaveCharacteristicRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        // The code is the key values are stored under, so it never changes; the request's code is ignored.
        group.MapPut("/{id:long}", async Task<Results<Ok<CharacteristicDto>, NotFound>> (
                long id, SaveCharacteristicRequest request, CatalogDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct) =>
            {
                var definition = await db.Characteristics.SingleOrDefaultAsync(c => c.Id == id, ct);
                if (definition is null)
                {
                    return TypedResults.NotFound();
                }

                await EnsureDictionaryExistsAsync(request.DictionaryCode, definition.DictionaryCode, bus, clock, ct);

                definition.Update(
                    request.Name, request.Type, request.DictionaryCode, request.Rules ?? CharacteristicRules.None,
                    request.Unit, request.Hint, request.IsSensitive);
                await db.SaveChangesAsync(ct);
                return TypedResults.Ok(CharacteristicDto.From(definition));
            })
            .Validate<SaveCharacteristicRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapDelete("/{id:long}", async Task<Results<NoContent, NotFound>> (long id, CatalogDbContext db, CancellationToken ct) =>
            {
                var definition = await db.Characteristics.SingleOrDefaultAsync(c => c.Id == id, ct);
                if (definition is null)
                {
                    return TypedResults.NotFound();
                }

                definition.EnsureCanBeDeleted();
                var inDraft = await db.SchemaVersions.Where(v => v.Status == SchemaStatus.Draft).ToListAsync(ct);
                if (inDraft.Any(v => v.Items.Any(i => i.CharacteristicId == id)))
                {
                    throw new ConflictException($"Характеристика «{definition.Name}» есть в черновике схемы: сначала уберите её оттуда.");
                }

                db.Characteristics.Remove(definition);
                await db.SaveChangesAsync(ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        // CHR-5: a used characteristic is withdrawn from new schema versions instead of being deleted.
        group.MapPost("/{id:long}/archive", (long id, CatalogDbContext db, CancellationToken ct) => SetArchived(id, true, db, ct))
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/{id:long}/restore", (long id, CatalogDbContext db, CancellationToken ct) => SetArchived(id, false, db, ct))
            .RequireAuthorization(Policies.ReferenceAdmin);
    }

    /// <param name="current">The characteristic's dictionary so far: it may stay even when archived since.</param>
    private static async Task EnsureDictionaryExistsAsync(
        string? dictionaryCode, string? current, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(dictionaryCode))
        {
            return;
        }

        var code = dictionaryCode.Trim();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var dictionary = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, today), ct);
        if (!dictionary.DictionaryExists)
        {
            throw new DomainException($"Справочника «{dictionaryCode}» нет в НСИ.");
        }

        if (dictionary.IsArchived && code != current)
        {
            throw new DomainException($"Справочник «{dictionaryCode}» в архиве: новые характеристики его не берут.");
        }
    }

    private static async Task<Results<Ok<CharacteristicDto>, NotFound>> SetArchived(long id, bool archived, CatalogDbContext db, CancellationToken ct)
    {
        var definition = await db.Characteristics.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (definition is null)
        {
            return TypedResults.NotFound();
        }

        if (archived)
        {
            definition.Archive();
        }
        else
        {
            definition.Restore();
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(CharacteristicDto.From(definition));
    }
}
