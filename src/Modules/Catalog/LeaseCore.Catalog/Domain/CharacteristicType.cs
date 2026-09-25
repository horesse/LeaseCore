namespace LeaseCore.Catalog.Domain;

/// <summary>CHR-1 value types. The stored JSON shape of each is described in <see cref="Validation.AssetValueValidator"/>.</summary>
public enum CharacteristicType
{
    String = 1,
    Integer = 2,
    Decimal = 3,
    Boolean = 4,
    Date = 5,
    Dictionary = 6,
    MultiDictionary = 7,
    Money = 8,
}
