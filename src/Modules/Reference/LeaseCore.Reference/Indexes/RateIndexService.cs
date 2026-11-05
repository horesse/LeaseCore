using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Attributes;

namespace LeaseCore.Reference.Indexes;

/// <summary>REF-4: the values of indexes on a date, also served to other modules as <see cref="GetRateIndexValues"/>.</summary>
[NonTransactional]
public static class GetRateIndexValuesHandler
{
    public static async Task<RateIndexValues> Handle(GetRateIndexValues query, ReferenceDbContext db, CancellationToken ct) =>
        new(await ValuesOnAsync(db, query.Codes, query.Date, ct));

    public static async Task<Dictionary<string, decimal>> ValuesOnAsync(ReferenceDbContext db, IReadOnlyCollection<string> codes, DateOnly date, CancellationToken ct)
    {
        var normalized = codes.Select(c => c.Trim().ToLowerInvariant()).Distinct().ToList();
        var rows = await db.RateIndexes.AsNoTracking()
            .Where(i => normalized.Contains(i.Code))
            .Select(i => new
            {
                i.Code,
                Value = db.RateIndexValues.Where(v => v.IndexId == i.Id && v.Date <= date).OrderByDescending(v => v.Date).Select(v => (decimal?)v.Value).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return rows.Where(r => r.Value is not null).ToDictionary(r => r.Code, r => r.Value!.Value, StringComparer.Ordinal);
    }
}

/// <summary>REF-4: the indexes a floating rate usually follows. Values are entered by the reference data administrator.</summary>
internal sealed class RateIndexSeeder : IModuleSeeder
{
    public static readonly (string Code, string Name, string Currency)[] Indexes =
    [
        ("refinancing", "Ставка рефинансирования НБ РБ", "BYN"),
        ("euribor-3m", "EURIBOR 3 месяца", "EUR"),
        ("euribor-6m", "EURIBOR 6 месяцев", "EUR"),
    ];

    public int Order => 0;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<ReferenceDbContext>();
        var existing = (await db.RateIndexes.Select(i => i.Code).ToListAsync(ct)).ToHashSet();
        foreach (var (code, name, currency) in Indexes.Where(i => !existing.Contains(i.Code)))
        {
            db.RateIndexes.Add(RateIndex.Create(code, name, currency));
        }

        await db.SaveChangesAsync(ct);
    }
}
