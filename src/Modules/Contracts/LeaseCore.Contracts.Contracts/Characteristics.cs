namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// Query (Wolverine mediator), CHR-7: open contracts whose latest revision has an item with the characteristic
/// <paramref name="Code"/> equal to <paramref name="Value"/> (a string or a whole number as text), e.g. a VIN.
/// </summary>
/// <param name="ExceptContractId">The contract being edited, not counted.</param>
public sealed record FindContractsByCharacteristic(string Code, string Value, long? ExceptContractId = null);

public sealed record ContractsByCharacteristic(IReadOnlyList<long> ContractIds);

/// <summary>
/// Query (Wolverine mediator), design R4: how many open contracts hold any of the characteristic values in their latest
/// revision, each as <c>code=value</c> (the brand SHACMAN of the characteristic «Марка»: <c>truck_brand=SHACMAN</c>).
/// </summary>
public sealed record CountContractsByCharacteristics(IReadOnlyList<string> Keys);

public sealed record ContractCount(int Count);

/// <summary>Query (Wolverine mediator), design R2: open contracts with an item at «index + margin», by index code.</summary>
public sealed record CountContractsByRateIndex(IReadOnlyList<string> Codes);

public sealed record RateIndexContracts(IReadOnlyDictionary<string, int> Counts);
