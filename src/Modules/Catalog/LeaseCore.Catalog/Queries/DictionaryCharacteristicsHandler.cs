using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Catalog.Queries;

/// <summary>Wolverine handler: which characteristics take their values from a dictionary (вне ТЗ).</summary>
[NonTransactional]
public static class DictionaryCharacteristicsHandler
{
    public static async Task<DictionaryCharacteristics> Handle(GetDictionaryCharacteristics query, CatalogDbContext db, CancellationToken ct)
    {
        var definitions = await db.Characteristics.AsNoTracking()
            .Where(c => c.DictionaryCode == query.DictionaryCode)
            .OrderBy(c => c.Name)
            .ToListAsync(ct);
        if (definitions.Count == 0)
        {
            return new DictionaryCharacteristics([]);
        }

        // Schema items are jsonb: few versions, so they are matched in memory.
        var ids = definitions.Select(d => d.Id).ToHashSet();
        var versions = await db.SchemaVersions.AsNoTracking().ToListAsync(ct);
        var types = await db.AssetTypes.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var typesByCharacteristic = versions
            .SelectMany(v => v.Items.Where(i => ids.Contains(i.CharacteristicId)).Select(i => (i.CharacteristicId, v.AssetTypeId)))
            .Distinct()
            .ToLookup(x => x.CharacteristicId, x => types[x.AssetTypeId]);

        return new DictionaryCharacteristics(definitions
            .Select(d => new DictionaryCharacteristicUse(
                d.Id, d.Code, d.Name, d.IsArchived, d.IsInUse, typesByCharacteristic[d.Id].Order(StringComparer.CurrentCulture).ToList()))
            .ToList());
    }
}
