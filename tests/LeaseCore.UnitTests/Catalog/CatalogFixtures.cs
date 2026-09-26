using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Validation;

namespace LeaseCore.UnitTests.Catalog;

internal static class CatalogFixtures
{
    private static long _nextId = 1;

    public static CharacteristicDefinition Definition(
        string code, CharacteristicType type, CharacteristicRules? rules = null, string? dictionary = null)
    {
        var definition = CharacteristicDefinition.Create(code, code, type, dictionary, rules ?? CharacteristicRules.None, null, null, false);
        typeof(CharacteristicDefinition).GetProperty(nameof(CharacteristicDefinition.Id))!.SetValue(definition, Interlocked.Increment(ref _nextId));
        return definition;
    }

    public static AssetType Type(string code, AssetType? parent = null)
    {
        var type = AssetType.Create(code, code, parent);
        typeof(AssetType).GetProperty(nameof(AssetType.Id))!.SetValue(type, Interlocked.Increment(ref _nextId));
        return type;
    }

    public static SchemaField Field(CharacteristicDefinition definition, bool required = false) =>
        new(new SchemaItem(definition.Id, definition.Code, 1, required, null), definition);
}
