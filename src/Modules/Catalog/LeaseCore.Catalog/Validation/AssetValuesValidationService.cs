using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Catalog.Validation;

/// <summary>
/// CHR-4 on real data: loads a published schema version and the dictionary entries in force on the date
/// (from Reference through the mediator), then runs <see cref="AssetValueValidator"/>.
/// </summary>
public sealed class AssetValuesValidationService(CatalogDbContext db, IMessageBus bus)
{
    public async Task<AssetValuesValidation> ValidateAsync(long schemaVersionId, DateOnly date, JsonObject values, CancellationToken ct)
    {
        var version = await db.SchemaVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == schemaVersionId, ct)
            ?? throw new NotFoundException($"Версия схемы {schemaVersionId} не найдена.");
        if (version.Status != SchemaStatus.Published)
        {
            throw new DomainException($"Версия {version.Number} ещё черновик: значения заполняются только по опубликованной схеме.");
        }

        var ids = version.Items.Select(i => i.CharacteristicId).ToList();
        var definitions = await db.Characteristics.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var fields = version.Items.Select(i => new SchemaField(i, definitions[i.CharacteristicId])).ToList();

        var dictionaryCodes = fields
            .SelectMany(f => f.Definition.Type switch
            {
                CharacteristicType.Dictionary or CharacteristicType.MultiDictionary => [f.Definition.DictionaryCode!],
                CharacteristicType.Money => [AssetValueValidator.CurrencyDictionary],
                _ => Array.Empty<string>(),
            })
            .Distinct();

        var activeCodes = new Dictionary<string, IReadOnlySet<string>>();
        foreach (var code in dictionaryCodes)
        {
            var entries = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, date), ct);
            if (entries.DictionaryExists)
            {
                activeCodes[code] = entries.Entries.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
            }
        }

        return new AssetValuesValidation(AssetValueValidator.Validate(fields, values, activeCodes));
    }
}

/// <summary>Wolverine handler for the cross-module query.</summary>
public static class ValidateAssetValuesHandler
{
    public static Task<AssetValuesValidation> Handle(ValidateAssetValues query, AssetValuesValidationService service, CancellationToken ct) =>
        service.ValidateAsync(query.SchemaVersionId, query.Date, query.Values, ct);
}
