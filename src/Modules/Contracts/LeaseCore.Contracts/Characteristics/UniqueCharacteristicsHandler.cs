using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Characteristics;

/// <summary>
/// CHR-7: a characteristic marked unique (a VIN) may be in one open contract only. The latest revision of each open
/// contract is searched in its jsonb snapshot; row visibility does not apply, since a VIN in another unit's contract
/// blocks it just the same (the answer carries ids only).
/// </summary>
[SharedKernel.Scoping.SystemHandler("Uniqueness of a VIN is tenant-wide: a contract in another unit blocks it too.")]
public static class UniqueCharacteristicsHandler
{
    public static async Task<ContractsByCharacteristic> Handle(FindContractsByCharacteristic query, ContractsDbContext db, CancellationToken ct) =>
        new(await FindAsync(db, query.Code, query.Value, query.ExceptContractId, ct));

    public static Task<List<long>> FindAsync(ContractsDbContext db, string code, string value, long? exceptContractId, CancellationToken ct)
    {
        var except = exceptContractId ?? 0;
        return db.Database.SqlQuery<long>($"""
            SELECT c.id AS "Value"
            FROM contracts.contracts c
            CROSS JOIN LATERAL (
                SELECT r.snapshot FROM contracts.revisions r WHERE r.contract_id = c.id ORDER BY r.number DESC LIMIT 1) latest
            WHERE c.status NOT IN ('Completed', 'Terminated', 'BoughtOut')
              AND c.id <> {except}
              AND EXISTS (
                SELECT 1 FROM jsonb_array_elements(latest.snapshot -> 'items') item
                WHERE item -> 'values' ->> {code} = {value})
            """).ToListAsync(ct);
    }
}
