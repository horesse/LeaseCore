namespace LeaseCore.Catalog.Domain;

/// <summary>
/// Validation rules of a characteristic (CHR-1). Which rules apply depends on the type: lengths and the
/// mask for strings, bounds for numbers and money, scale (digits after the point) for decimals and money.
/// </summary>
public sealed record CharacteristicRules
{
    public int? MinLength { get; init; }

    public int? MaxLength { get; init; }

    /// <summary>Regular expression the whole string must match, e.g. a VIN mask.</summary>
    public string? Pattern { get; init; }

    public decimal? Min { get; init; }

    public decimal? Max { get; init; }

    /// <summary>Maximum digits after the decimal point.</summary>
    public int? Scale { get; init; }

    /// <summary>CHR-7: a value may be in one open contract only, e.g. a VIN. Strings and integers.</summary>
    public bool Unique { get; init; }

    public static CharacteristicRules None { get; } = new();
}
