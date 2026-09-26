using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;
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

    /// <param name="allTables">FRM-10: every lookup table, for the formula editor; otherwise only those the formulas read.</param>
    public async Task<ProductReferences> LoadAsync(ProductVersion version, DateOnly date, CancellationToken ct, bool allTables = false)
    {
        var schemas = await bus.InvokeAsync<PublishedAssetSchemas>(new GetPublishedAssetSchemas(version.Terms.AssetTypeIds), ct);
        var extra = await bus.InvokeAsync<CharacteristicsInfo>(
            new GetCharacteristics(version.Form.ExtraFields.Select(f => f.CharacteristicId).ToList()), ct);
        var currencies = await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(CurrencyDictionary, date), ct);
        var codes = ProductCheck.Formulas(version.Terms, version.Rules)
            .SelectMany(f => FormulaEngine.LookupTables(f.Expression))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var tables = new List<LookupTable>();
        if (allTables)
        {
            var all = await bus.InvokeAsync<LookupTables>(new GetLookupTables(null, date), ct);
            tables.AddRange(all.Tables.Select(t => new LookupTable(t.Code, t.Name, t.Rows)));
        }

        // A table a formula names is known to the check even before it has coefficients.
        var missing = codes.Where(c => tables.All(t => t.Code != c)).ToList();
        if (missing.Count > 0)
        {
            var named = await bus.InvokeAsync<LookupTables>(new GetLookupTables(missing, date), ct);
            tables.AddRange(named.Tables.Select(t => new LookupTable(t.Code, t.Name, t.Rows)));
        }

        return new ProductReferences(
            schemas.Schemas, extra.Characteristics, currencies.Entries.Select(e => e.Code).ToHashSet(StringComparer.Ordinal), tables);
    }
}
