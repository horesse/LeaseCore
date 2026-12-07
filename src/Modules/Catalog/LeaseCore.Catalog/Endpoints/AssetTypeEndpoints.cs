using System.Text.Json.Nodes;
using FluentValidation;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Persistence;
using LeaseCore.Catalog.Validation;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Catalog.Endpoints;

public sealed record AssetTypeDto(long Id, string Code, string Name, long? ParentId, int? PublishedVersion, long? PublishedVersionId, bool HasDraft);

public sealed record SchemaItemDto(
    long CharacteristicId,
    string Code,
    string Name,
    CharacteristicType Type,
    int Order,
    bool Required,
    string? Group,
    bool Inherited,
    string? VisibleWhen = null,
    string? RequiredWhen = null,
    string? Formula = null,
    string? DependsOn = null);

public sealed record SchemaVersionDto(
    long Id, long AssetTypeId, int Number, SchemaStatus Status, DateTimeOffset? PublishedAt, IReadOnlyList<SchemaItemDto> Items,
    AssetOperationsConfiguration? Operations = null);

public sealed record CreateAssetTypeRequest(string Code, string Name, long? ParentId);

/// <param name="VisibleWhen">CHR-6: Boolean formula over <c>[item.chr.*]</c> and <c>[app.date]</c>.</param>
/// <param name="RequiredWhen">CHR-6: Boolean formula; required when it holds.</param>
/// <param name="Formula">CHR-8: computed value.</param>
/// <param name="DependsOn">CHR-6: code of the parent dictionary characteristic.</param>
public sealed record DraftItemRequest(
    long CharacteristicId, bool Required, string? Group, string? VisibleWhen = null, string? RequiredWhen = null, string? Formula = null, string? DependsOn = null);

public sealed record SaveDraftRequest(IReadOnlyList<DraftItemRequest> Items, AssetOperationsConfiguration? Operations = null);

public sealed record ValidateValuesRequest(DateOnly Date, JsonObject Values);

public sealed class CreateAssetTypeRequestValidator : AbstractValidator<CreateAssetTypeRequest>
{
    public CreateAssetTypeRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class SaveDraftRequestValidator : AbstractValidator<SaveDraftRequest>
{
    public SaveDraftRequestValidator()
    {
        RuleFor(r => r.Items).NotNull();
        RuleForEach(r => r.Items).Must(i => i.Group is null || i.Group.Length <= 100).WithMessage("Группа: до 100 символов.");
    }
}

/// <summary>CHR-2 asset types with inheritance, CHR-3 schema versions, CHR-4 validation of values.</summary>
[Tags("Catalog")]
public static class AssetTypeEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/asset-types")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<IEnumerable<AssetTypeDto>> List(CatalogDbContext db, CancellationToken ct)
    {
        var types = await db.AssetTypes.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        var versions = await db.SchemaVersions.AsNoTracking()
            .Select(v => new { v.Id, v.AssetTypeId, v.Number, v.Status })
            .ToListAsync(ct);
        return types.Select(t =>
        {
            var published = versions.Where(v => v.AssetTypeId == t.Id && v.Status == SchemaStatus.Published).MaxBy(v => v.Number);
            var hasDraft = versions.Any(v => v.AssetTypeId == t.Id && v.Status == SchemaStatus.Draft);
            return new AssetTypeDto(t.Id, t.Code, t.Name, t.ParentId, published?.Number, published?.Id, hasDraft);
        });
    }

    [WolverinePost("/api/asset-types")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<Created<AssetTypeDto>> Create(
        CreateAssetTypeRequest request, CatalogDbContext db, CancellationToken ct)
    {
        AssetType? parent = null;
        if (request.ParentId is { } parentId)
        {
            parent = await db.AssetTypes.SingleOrDefaultAsync(t => t.Id == parentId, ct)
                ?? throw new NotFoundException($"Родительский вид {parentId} не найден.");
        }

        var type = AssetType.Create(request.Code, request.Name, parent);
        if (await db.AssetTypes.AnyAsync(t => t.Code == type.Code, ct))
        {
            throw new ConflictException($"Вид имущества с кодом «{type.Code}» уже есть.");
        }

        // The draft needs the type's id; both saves are in the request's transaction.
        db.AssetTypes.Add(type);
        await db.SaveChangesAsync(ct);
        db.SchemaVersions.Add(AssetSchemaVersion.Draft(type, 1, [], new Dictionary<long, CharacteristicDefinition>()));
        await db.SaveChangesAsync(ct);

        return TypedResults.Created($"/api/asset-types/{type.Id}", new AssetTypeDto(type.Id, type.Code, type.Name, type.ParentId, null, null, true));
    }

    [NonTransactional]
    [WolverineGet("/api/asset-types/{id:long}/versions")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<List<SchemaVersionDto>> Versions(long id, CatalogDbContext db, CancellationToken ct)
    {
        var versions = await db.SchemaVersions.AsNoTracking().Where(v => v.AssetTypeId == id).OrderBy(v => v.Number).ToListAsync(ct);
        return await ToDtosAsync(versions, db, ct);
    }

    [NonTransactional]
    [WolverineGet("/api/asset-types/{id:long}/versions/{number:int}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<SchemaVersionDto>, NotFound>> GetVersion(
        long id, int number, CatalogDbContext db, CancellationToken ct)
    {
        var version = await db.SchemaVersions.AsNoTracking().SingleOrDefaultAsync(v => v.AssetTypeId == id && v.Number == number, ct);
        return version is null ? TypedResults.NotFound() : TypedResults.Ok((await ToDtosAsync([version], db, ct))[0]);
    }

    // CHR-3: a new draft starts from the latest published version.
    [WolverinePost("/api/asset-types/{id:long}/draft")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<Created<SchemaVersionDto>> OpenDraft(long id, CatalogDbContext db, CancellationToken ct)
    {
        var type = await db.AssetTypes.SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException($"Вид {id} не найден.");
        var versions = await db.SchemaVersions.Where(v => v.AssetTypeId == id).ToListAsync(ct);
        if (versions.Any(v => v.Status == SchemaStatus.Draft))
        {
            throw new ConflictException($"У вида «{type.Name}» уже есть черновик схемы.");
        }

        var latest = versions.MaxBy(v => v.Number)!;
        var definitions = await LoadDefinitionsAsync(db, latest.Items.Select(i => i.CharacteristicId), ct);
        var draft = AssetSchemaVersion.Draft(type, latest.Number + 1, latest.Items, definitions,
            latest.Operations ?? AssetOperationsConfiguration.Legacy(latest.Items.Select(i => i.Code)));
        db.SchemaVersions.Add(draft);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/asset-types/{id}/versions/{draft.Number}", (await ToDtosAsync([draft], db, ct))[0]);
    }

    [WolverinePut("/api/asset-types/{id:long}/draft")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<SchemaVersionDto> SaveDraft(
        long id, SaveDraftRequest request, CatalogDbContext db, CancellationToken ct)
    {
        var draft = await FindDraftAsync(db, id, ct);
        var definitions = await LoadDefinitionsAsync(db, request.Items.Select(i => i.CharacteristicId), ct);
        draft.SetItems(request.Items.Select(i => new SchemaItem(i.CharacteristicId, string.Empty, 0, i.Required, i.Group, false, i.VisibleWhen, i.RequiredWhen, i.Formula, i.DependsOn)).ToList(), definitions);
        if (request.Operations is { } operations) draft.SetOperations(operations);
        await db.SaveChangesAsync(ct);
        return (await ToDtosAsync([draft], db, ct))[0];
    }

    [WolverinePost("/api/asset-types/{id:long}/draft/publish")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<SchemaVersionDto> PublishDraft(
        long id, CatalogDbContext db, TimeProvider clock, ILogger<AssetSchemaVersion> logger, CancellationToken ct)
    {
        var type = await db.AssetTypes.SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException($"Вид {id} не найден.");
        var draft = await FindDraftAsync(db, id, ct);

        IReadOnlyList<SchemaItem> inherited = [];
        AssetOperationsConfiguration? inheritedOperations = null;
        if (type.ParentId is { } parentId)
        {
            var parentVersion = await db.SchemaVersions
                .Where(v => v.AssetTypeId == parentId && v.Status == SchemaStatus.Published)
                .OrderByDescending(v => v.Number)
                .FirstOrDefaultAsync(ct)
                ?? throw new DomainException("У родительского вида нет опубликованной схемы: сначала опубликуйте его.");
            inherited = parentVersion.Items;
            inheritedOperations = parentVersion.Operations ?? AssetOperationsConfiguration.Legacy(inherited.Select(i => i.Code));
        }

        var definitions = await LoadDefinitionsAsync(db, draft.Items.Concat(inherited).Select(i => i.CharacteristicId), ct);
        draft.Publish(inherited, definitions, clock.GetUtcNow(), inheritedOperations);
        await db.SaveChangesAsync(ct);
        CatalogLog.SchemaPublished(logger, type.Code, type.Id, draft.Number);
        return (await ToDtosAsync([draft], db, ct))[0];
    }

    // Objects keep the schema version id they were filled in by (CHR-3), so the schema is also served by id.
    [NonTransactional]
    [WolverineGet("/api/asset-schemas/{versionId:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<SchemaVersionDto>, NotFound>> GetSchema(
        long versionId, CatalogDbContext db, CancellationToken ct)
    {
        var version = await db.SchemaVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == versionId, ct);
        return version is null ? TypedResults.NotFound() : TypedResults.Ok((await ToDtosAsync([version], db, ct))[0]);
    }

    [WolverinePost("/api/asset-schemas/{versionId:long}/validate")]
    [Authorize(Policy = Policies.Workspace)]
    public static Task<AssetValuesValidation> ValidateValues(
        long versionId, ValidateValuesRequest request, AssetValuesValidationService validation, CancellationToken ct) =>
        validation.ValidateAsync(versionId, request.Date, request.Values ?? [], ct);

    // CHR-6, CHR-8: the form asks which fields to show and require and what the computed ones are.
    [WolverinePost("/api/asset-schemas/{versionId:long}/resolve")]
    [Authorize(Policy = Policies.Workspace)]
    public static Task<ResolvedAssetValues> ResolveValues(
        long versionId, ValidateValuesRequest request, AssetValuesValidationService validation, CancellationToken ct) =>
        validation.ResolveAsync(versionId, request.Date, request.Values ?? [], ct);

    private static async Task<AssetSchemaVersion> FindDraftAsync(CatalogDbContext db, long typeId, CancellationToken ct) =>
        await db.SchemaVersions.SingleOrDefaultAsync(v => v.AssetTypeId == typeId && v.Status == SchemaStatus.Draft, ct)
            ?? throw new NotFoundException("У вида нет черновика схемы: создайте его из последней опубликованной версии.");

    private static async Task<Dictionary<long, CharacteristicDefinition>> LoadDefinitionsAsync(
        CatalogDbContext db, IEnumerable<long> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        var definitions = await db.Characteristics.Where(c => wanted.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var missing = wanted.FirstOrDefault(id => !definitions.ContainsKey(id));
        return missing == 0 && wanted.Count == definitions.Count
            ? definitions
            : throw new NotFoundException($"Характеристика {missing} не найдена.");
    }

    private static async Task<List<SchemaVersionDto>> ToDtosAsync(IReadOnlyList<AssetSchemaVersion> versions, CatalogDbContext db, CancellationToken ct)
    {
        var ids = versions.SelectMany(v => v.Items).Select(i => i.CharacteristicId).Distinct().ToList();
        var definitions = await db.Characteristics.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        return versions.Select(v => new SchemaVersionDto(
                v.Id,
                v.AssetTypeId,
                v.Number,
                v.Status,
                v.PublishedAt,
                v.Items.OrderBy(i => i.Order)
                    .Select(i =>
                    {
                        var d = definitions[i.CharacteristicId];
                        return new SchemaItemDto(
                            i.CharacteristicId, d.Code, d.Name, d.Type, i.Order, i.Required, i.Group, i.Inherited, i.VisibleWhen, i.RequiredWhen, i.Formula, i.DependsOn);
                    })
                    .ToList(),
                v.Operations ?? (v.Status == SchemaStatus.Published ? AssetOperationsConfiguration.Legacy(v.Items.Select(i => i.Code)) : null)))
            .ToList();
    }
}
