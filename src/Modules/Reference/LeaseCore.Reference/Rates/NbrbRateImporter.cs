using System.Net.Http.Json;
using System.Text.Json.Serialization;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaseCore.Reference.Rates;

public sealed class NbrbOptions
{
    public const string Section = "Reference:Nbrb";

    /// <summary>Schedules the background import (<see cref="NbrbImportJob"/>). Tests switch it off and call the importer directly.</summary>
    public bool Enabled { get; set; } = true;

    public Uri BaseAddress { get; set; } = new("https://api.nbrb.by/");

    public string[] Currencies { get; set; } = ["EUR", "USD", "RUB"];

    /// <summary>How many past days the import fills when a rate is missing (history backfill).</summary>
    public int BackfillDays { get; set; } = 30;

    /// <summary>When the import runs (cron, docs/jobs.md).</summary>
    public string Cron { get; set; } = "0 */6 * * *";
}

/// <summary>What an NBRB import did: rates stored for the first time, replaced (a manual rate or a corrected value), already known.</summary>
public sealed record NbrbImport(int Added, int Updated, int Unchanged);

/// <summary>
/// REF-3: official daily rates from the National Bank of the Republic of Belarus
/// (<c>GET exrates/rates?ondate=yyyy-MM-dd&amp;periodicity=0</c>). A rate entered by hand for the date stays (design R1:
/// it replaces the official one in calculations); the official one is in the history of the row.
/// </summary>
public sealed class NbrbRateImporter(
    HttpClient http, ExchangeRateService rates, ReferenceDbContext db, IOptions<NbrbOptions> options, ILogger<NbrbRateImporter> logger)
{
    public async Task<NbrbImport> ImportAsync(DateOnly date, CancellationToken ct)
    {
        var published = await http.GetFromJsonAsync<List<NbrbRate>>($"exrates/rates?ondate={date:yyyy-MM-dd}&periodicity=0", ct) ?? [];
        var wanted = options.Value.Currencies.Select(c => c.ToUpperInvariant()).ToHashSet();
        var known = await db.ExchangeRates.AsNoTracking().Where(r => r.Date == date).ToDictionaryAsync(r => r.CurrencyCode, ct);

        int added = 0, updated = 0, unchanged = 0;
        foreach (var rate in published.Where(r => wanted.Contains(r.Abbreviation) && DateOnly.FromDateTime(r.Date) == date))
        {
            if (!known.TryGetValue(rate.Abbreviation, out var stored))
            {
                added++;
            }
            else if (stored.Source == RateSource.Manual || (stored.Rate == rate.OfficialRate && stored.Scale == rate.Scale))
            {
                unchanged++;
                continue;
            }
            else
            {
                updated++;
            }

            await rates.SetAsync(rate.Abbreviation, date, rate.OfficialRate, rate.Scale, RateSource.Nbrb, ct);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("NBRB rates for {Date}: {Added} added, {Updated} updated, {Unchanged} unchanged", date, added, updated, unchanged);
        return new NbrbImport(added, updated, unchanged);
    }

    private sealed record NbrbRate(
        [property: JsonPropertyName("Cur_Abbreviation")] string Abbreviation,
        [property: JsonPropertyName("Cur_Scale")] int Scale,
        [property: JsonPropertyName("Cur_OfficialRate")] decimal OfficialRate,
        [property: JsonPropertyName("Date")] DateTime Date);
}
