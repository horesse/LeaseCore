using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Catalog.Queries;

/// <summary>Wolverine handlers for the cross-module schema queries.</summary>
[NonTransactional]
public static class AssetSchemaQueryHandler
{
    public static async Task<PublishedAssetSchemas> Handle(GetPublishedAssetSchemas query, CatalogDbContext db, CancellationToken ct)
    {
        var ids = query.AssetTypeIds.Distinct().ToList();
        var types = await db.AssetTypes.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        var versions = await db.SchemaVersions.AsNoTracking()
            .Where(v => ids.Contains(v.AssetTypeId) && v.Status == SchemaStatus.Published)
            .ToListAsync(ct);
        var latest = versions.GroupBy(v => v.AssetTypeId).ToDictionary(g => g.Key, g => g.MaxBy(v => v.Number)!);

        var characteristicIds = latest.Values.SelectMany(v => v.Items).Select(i => i.CharacteristicId).Distinct().ToList();
        var definitions = await db.Characteristics.AsNoTracking()
            .Where(c => characteristicIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        var schemas = types
            .OrderBy(t => ids.IndexOf(t.Id))
            .Select(t => latest.TryGetValue(t.Id, out var version)
                ? new AssetSchemaInfo(t.Id, t.Code, t.Name, version.Id, version.Number, version.Items
                    .OrderBy(i => i.Order)
                    .Select(i => Field(i, definitions))
                    .ToList(), version.Operations)
                : new AssetSchemaInfo(t.Id, t.Code, t.Name, null, null, []))
            .ToList();
        return new PublishedAssetSchemas(schemas);
    }

    public static async Task<AssetSchemaVersions> Handle(GetAssetSchemaVersions query, CatalogDbContext db, CancellationToken ct)
    {
        var ids = query.SchemaVersionIds.Distinct().ToList();
        var versions = await db.SchemaVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).ToListAsync(ct);
        var typeIds = versions.Select(v => v.AssetTypeId).Distinct().ToList();
        var types = await db.AssetTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var characteristicIds = versions.SelectMany(v => v.Items).Select(i => i.CharacteristicId).Distinct().ToList();
        var definitions = await db.Characteristics.AsNoTracking()
            .Where(c => characteristicIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, ct);

        return new AssetSchemaVersions(versions
            .OrderBy(v => ids.IndexOf(v.Id))
            .Select(v => new AssetSchemaInfo(v.AssetTypeId, types[v.AssetTypeId].Code, types[v.AssetTypeId].Name, v.Id, v.Number, v.Items
                .OrderBy(i => i.Order)
                .Select(i => Field(i, definitions))
                .ToList(), v.Operations))
            .ToList());
    }

    public static async Task<CharacteristicsInfo> Handle(GetCharacteristics query, CatalogDbContext db, CancellationToken ct)
    {
        var ids = query.Ids.Distinct().ToList();
        var definitions = await db.Characteristics.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        return new CharacteristicsInfo(definitions.Select(ToInfo).ToList());
    }

    public static async Task<CharacteristicsInfo> Handle(GetAllCharacteristics query, CatalogDbContext db, CancellationToken ct)
    {
        var definitions = await db.Characteristics.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct);
        return new CharacteristicsInfo(definitions.Select(ToInfo).ToList());
    }

    internal static CharacteristicInfo ToInfo(CharacteristicDefinition d) => new(
        d.Id, d.Code, d.Name, (CharacteristicKind)(int)d.Type, d.DictionaryCode, d.Unit, d.Hint, d.IsSensitive, d.IsArchived,
        d.Rules.MinLength, d.Rules.MaxLength, d.Rules.Pattern, d.Rules.Min, d.Rules.Max, d.Rules.Scale, d.Rules.Unique);

    private static SchemaFieldInfo Field(SchemaItem i, IReadOnlyDictionary<long, CharacteristicDefinition> definitions) => new(
        ToInfo(definitions[i.CharacteristicId]), i.Order, i.Required, i.Group, i.Inherited, i.VisibleWhen, i.RequiredWhen, i.Formula, i.DependsOn);
}
