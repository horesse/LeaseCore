using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Reference.Endpoints;

/// <param name="Entries">Entries in force today.</param>
public sealed record NsiDictionaryDto(string Code, string Name, int Entries, bool IsArchived);

/// <param name="Currencies">Currencies that have a rate.</param>
public sealed record NsiSummaryDto(int Currencies, int Indexes, IReadOnlyList<NsiDictionaryDto> Dictionaries);

/// <summary>Design NsiSide: the panel of НСИ with the size of every list in it.</summary>
[Tags("Reference data")]
public static class NsiEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/reference/summary")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<NsiSummaryDto> Summary(ReferenceDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var currencies = await db.ExchangeRates.Select(r => r.CurrencyCode).Distinct().CountAsync(ct);
        var indexes = await db.RateIndexes.CountAsync(ct);
        var dictionaries = await db.Dictionaries.AsNoTracking()
            .OrderBy(d => d.Name)
            .Select(d => new NsiDictionaryDto(
                d.Code,
                d.Name,
                db.Entries.Count(e => e.DictionaryId == d.Id && e.ValidFrom <= today && (e.ValidTo == null || today < e.ValidTo)),
                d.IsArchived))
            .ToListAsync(ct);
        return new NsiSummaryDto(currencies, indexes, dictionaries);
    }
}
