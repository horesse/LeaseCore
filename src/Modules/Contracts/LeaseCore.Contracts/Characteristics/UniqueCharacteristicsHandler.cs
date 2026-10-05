using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Characteristics;

/// <summary>
/// CHR-7: a characteristic marked unique (a VIN) may be in one open contract only. The latest revision of each contract
/// lists its values in <see cref="Contract.Characteristics"/>; row visibility does not apply, since a VIN in another
/// unit's contract blocks it just the same (the answer carries ids only).
/// </summary>
[NonTransactional]
[SharedKernel.Scoping.SystemHandler("Uniqueness of a VIN is tenant-wide: a contract in another unit blocks it too.")]
[MartenStore(typeof(IContractsStore))]
public static class UniqueCharacteristicsHandler
{
    public static async Task<ContractsByCharacteristic> Handle(FindContractsByCharacteristic query, IQuerySession session, CancellationToken ct) =>
        new(await FindAsync(session, $"{query.Code}={query.Value}", query.ExceptContractId, ct));

    public static Task<IReadOnlyList<long>> FindAsync(IQuerySession session, string code, JsonNode value, long? exceptContractId, CancellationToken ct) =>
        FindAsync(session, Contract.CharacteristicKey(code, value), exceptContractId, ct);

    private static async Task<IReadOnlyList<long>> FindAsync(IQuerySession session, string key, long? exceptContractId, CancellationToken ct)
    {
        var except = exceptContractId ?? 0;
        var ids = await session.Query<Contract>()
            .Where(c => c.Status != ContractStatus.Completed && c.Status != ContractStatus.Terminated && c.Status != ContractStatus.BoughtOut)
            .Where(c => c.Id != except && c.Characteristics.Contains(key))
            .Select(c => c.Id)
            .ToListAsync(ct);
        return ids;
    }

    internal static string Text(JsonNode value) =>
        value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : value.ToJsonString();
}
