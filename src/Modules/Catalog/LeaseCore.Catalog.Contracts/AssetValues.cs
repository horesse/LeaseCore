using System.Text.Json.Nodes;

namespace LeaseCore.Catalog.Contracts;

/// <summary>
/// Query (Wolverine mediator): validates characteristic values of an asset against a published schema version
/// on a date (CHR-4). Values are a JSON object keyed by characteristic code, e.g.
/// <c>{"color":"red","age":7,"owned":true,"price":{"amount":1000.50,"currency":"EUR"}}</c>.
/// </summary>
/// <param name="ContractId">CHR-7: the contract the values belong to, left out of the uniqueness check.</param>
public sealed record ValidateAssetValues(long SchemaVersionId, DateOnly Date, JsonObject Values, long? ContractId = null);

/// <param name="Values">The values as they are stored: computed characteristics set, hidden ones removed (CHR-6, CHR-8).</param>
public sealed record AssetValuesValidation(IReadOnlyList<AssetValueError> Errors, JsonObject? Values = null)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Query (Wolverine mediator), CHR-6 and CHR-8: the values of an object as they are stored, and what the form shows:
/// computed characteristics are set, fields hidden by their condition are removed, conditional ones are required.
/// </summary>
public sealed record ResolveAssetValues(long SchemaVersionId, DateOnly Date, JsonObject Values);

public sealed record ResolvedAssetValues(JsonObject Values, IReadOnlyList<string> Hidden, IReadOnlyList<string> Required, IReadOnlyList<string> Computed);

/// <param name="Code">The characteristic code the error belongs to.</param>
public sealed record AssetValueError(string Code, string Message);
