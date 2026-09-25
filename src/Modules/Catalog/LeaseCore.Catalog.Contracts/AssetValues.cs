using System.Text.Json.Nodes;

namespace LeaseCore.Catalog.Contracts;

/// <summary>
/// Query (Wolverine mediator): validates characteristic values of an asset against a published schema version
/// on a date (CHR-4). Values are a JSON object keyed by characteristic code, e.g.
/// <c>{"color":"red","age":7,"owned":true,"price":{"amount":1000.50,"currency":"EUR"}}</c>.
/// </summary>
public sealed record ValidateAssetValues(long SchemaVersionId, DateOnly Date, JsonObject Values);

public sealed record AssetValuesValidation(IReadOnlyList<AssetValueError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <param name="Code">The characteristic code the error belongs to.</param>
public sealed record AssetValueError(string Code, string Message);
