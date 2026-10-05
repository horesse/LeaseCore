using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Persistence;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Catalog.Validation;

/// <summary>
/// CHR-4 on real data: loads a published schema version and the dictionary entries in force on the date
/// (from Reference through the mediator), resolves the conditions and formulas (CHR-6, CHR-8), then runs
/// <see cref="AssetValueValidator"/> and checks unique values against open contracts (CHR-7).
/// </summary>
public sealed class AssetValuesValidationService(CatalogDbContext db, IMessageBus bus)
{
    public async Task<AssetValuesValidation> ValidateAsync(
        long schemaVersionId, DateOnly date, JsonObject values, CancellationToken ct, long? contractId = null)
    {
        var items = await LoadAsync(schemaVersionId, ct);
        var resolution = SchemaConditions.Resolve(items, values, date);
        var fields = items
            .Where(i => !resolution.Hidden.Contains(i.Definition.Code))
            .Select(i => new SchemaField(i.Item with { Required = resolution.Required.Contains(i.Definition.Code) }, i.Definition))
            .ToList();

        var dictionaryCodes = fields
            .SelectMany(f => f.Definition.Type switch
            {
                CharacteristicType.Dictionary or CharacteristicType.MultiDictionary => [f.Definition.DictionaryCode!],
                CharacteristicType.Money => [AssetValueValidator.CurrencyDictionary],
                _ => Array.Empty<string>(),
            })
            .Distinct();
        var dependent = fields.Where(f => f.Item.DependsOn is not null).Select(f => f.Definition.DictionaryCode!).ToHashSet(StringComparer.Ordinal);

        var activeCodes = new Dictionary<string, IReadOnlySet<string>>();
        var parents = new Dictionary<string, IReadOnlyDictionary<string, string?>>();
        foreach (var code in dictionaryCodes)
        {
            var entries = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, date), ct);
            if (entries.DictionaryExists)
            {
                activeCodes[code] = entries.Entries.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
                if (dependent.Contains(code))
                {
                    parents[code] = entries.Entries.DistinctBy(e => e.Code).ToDictionary(e => e.Code, e => e.ParentCode, StringComparer.Ordinal);
                }
            }
        }

        var errors = AssetValueValidator.Validate(fields, resolution.Values, activeCodes, parents).ToList();
        foreach (var field in fields.Where(f => f.Definition.Rules.Unique && errors.All(e => e.Code != f.Definition.Code)))
        {
            if (resolution.Values[field.Definition.Code] is not JsonValue value)
            {
                continue;
            }

            var text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
            var found = await bus.InvokeAsync<ContractsByCharacteristic>(new FindContractsByCharacteristic(field.Definition.Code, text, contractId), ct);
            if (found.ContractIds.Count > 0)
            {
                errors.Add(new AssetValueError(field.Definition.Code, $"«{field.Definition.Name}»: значение «{text}» уже есть в действующем договоре."));
            }
        }

        return new AssetValuesValidation(errors, resolution.Values);
    }

    /// <summary>CHR-6, CHR-8: what the form shows and what is stored, without validating.</summary>
    public async Task<ResolvedAssetValues> ResolveAsync(long schemaVersionId, DateOnly date, JsonObject values, CancellationToken ct)
    {
        var resolution = SchemaConditions.Resolve(await LoadAsync(schemaVersionId, ct), values, date);
        return new ResolvedAssetValues(resolution.Values, [.. resolution.Hidden], [.. resolution.Required], [.. resolution.Computed]);
    }

    private async Task<List<(SchemaItem Item, CharacteristicDefinition Definition)>> LoadAsync(long schemaVersionId, CancellationToken ct)
    {
        var version = await db.SchemaVersions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == schemaVersionId, ct)
            ?? throw new NotFoundException($"Версия схемы {schemaVersionId} не найдена.");
        if (version.Status != SchemaStatus.Published)
        {
            throw new DomainException($"Версия {version.Number} ещё черновик: значения заполняются только по опубликованной схеме.");
        }

        var ids = version.Items.Select(i => i.CharacteristicId).ToList();
        var definitions = await db.Characteristics.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        return version.Items.OrderBy(i => i.Order).Select(i => (i, definitions[i.CharacteristicId])).ToList();
    }
}

/// <summary>Wolverine handler for the cross-module queries.</summary>
[NonTransactional]
public static class ValidateAssetValuesHandler
{
    public static Task<AssetValuesValidation> Handle(ValidateAssetValues query, AssetValuesValidationService service, CancellationToken ct) =>
        service.ValidateAsync(query.SchemaVersionId, query.Date, query.Values, ct, query.ContractId);

    public static Task<ResolvedAssetValues> Handle(ResolveAssetValues query, AssetValuesValidationService service, CancellationToken ct) =>
        service.ResolveAsync(query.SchemaVersionId, query.Date, query.Values, ct);
}
