namespace LeaseCore.Catalog.Contracts;

public enum AssetInspectionMode { None, General, Vehicle }

public enum PolicyFieldKind { Text, Number, Date, Boolean }

public sealed record PolicyField(string Code, string Name, PolicyFieldKind Kind, bool Required);

public sealed record AssetOperationsConfiguration(
    bool Insurance, bool InsuranceRequired, bool Registration, bool TechnicalInspection,
    AssetInspectionMode Inspection, string? IdentifierCharacteristic, IReadOnlyList<PolicyField> PolicyFields,
    int? InspectionIntervalMonths = 12)
{
    public static AssetOperationsConfiguration General { get; } = new(true, false, false, false, AssetInspectionMode.General, null, []);

    public static AssetOperationsConfiguration Legacy(IEnumerable<string> characteristicCodes)
    {
        var codes = characteristicCodes.ToList();
        return codes.Contains("vin", StringComparer.OrdinalIgnoreCase)
            ? new(true, true, true, true, AssetInspectionMode.Vehicle, "vin", [])
            : General with { IdentifierCharacteristic = codes.FirstOrDefault(c => c.Contains("serial", StringComparison.OrdinalIgnoreCase)) };
    }
}
