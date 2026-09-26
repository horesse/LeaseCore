namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// Query (Wolverine mediator), CHR-7: open contracts whose latest revision has an item with the characteristic
/// <paramref name="Code"/> equal to <paramref name="Value"/> (a string or a whole number as text), e.g. a VIN.
/// </summary>
/// <param name="ExceptContractId">The contract being edited, not counted.</param>
public sealed record FindContractsByCharacteristic(string Code, string Value, long? ExceptContractId = null);

public sealed record ContractsByCharacteristic(IReadOnlyList<long> ContractIds);
