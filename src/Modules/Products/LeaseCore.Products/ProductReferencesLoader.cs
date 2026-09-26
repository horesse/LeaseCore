using LeaseCore.Catalog.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using LeaseCore.Reference.Contracts;
using Wolverine;

namespace LeaseCore.Products;

/// <summary>Collects what a product version refers to in other modules, through the mediator.</summary>
public sealed class ProductReferencesLoader(IMessageBus bus)
{
    /// <summary>REF-2 dictionary of currencies.</summary>
    public const string CurrencyDictionary = "currencies";

    public async Task<ProductReferences> LoadAsync(ProductVersion version, DateOnly date, CancellationToken ct)
    {
        var schemas = await bus.InvokeAsync<PublishedAssetSchemas>(new GetPublishedAssetSchemas(version.Terms.AssetTypeIds), ct);
        var extra = await bus.InvokeAsync<CharacteristicsInfo>(
            new GetCharacteristics(version.Form.ExtraFields.Select(f => f.CharacteristicId).ToList()), ct);
        var currencies = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(CurrencyDictionary, date), ct);
        return new ProductReferences(
            schemas.Schemas, extra.Characteristics, currencies.Entries.Select(e => e.Code).ToHashSet(StringComparer.Ordinal));
    }
}
