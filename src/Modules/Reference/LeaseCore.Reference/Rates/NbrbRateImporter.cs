using System.Net.Http.Json;
using System.Text.Json.Serialization;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaseCore.Reference.Rates;

public sealed class NbrbOptions
{
    public const string Section = "Reference:Nbrb";

    /// <summary>Runs the background import. Tests switch it off and call the importer directly.</summary>
    public bool Enabled { get; set; } = true;

    public Uri BaseAddress { get; set; } = new("https://api.nbrb.by/");

    public string[] Currencies { get; set; } = ["EUR", "USD", "RUB"];

    /// <summary>How many past days to fill on startup (history backfill).</summary>
    public int BackfillDays { get; set; } = 30;

    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(6);
}

/// <summary>
/// REF-3: official daily rates from the National Bank of the Republic of Belarus
/// (<c>GET exrates/rates?ondate=yyyy-MM-dd&amp;periodicity=0</c>). Official rates replace manual ones.
/// </summary>
public sealed class NbrbRateImporter(
    HttpClient http, ExchangeRateService rates, ReferenceDbContext db, IOptions<NbrbOptions> options, ILogger<NbrbRateImporter> logger)
{
    public async Task<int> ImportAsync(DateOnly date, CancellationToken ct)
    {
        var published = await http.GetFromJsonAsync<List<NbrbRate>>($"exrates/rates?ondate={date:yyyy-MM-dd}&periodicity=0", ct) ?? [];
        var wanted = options.Value.Currencies.Select(c => c.ToUpperInvariant()).ToHashSet();

        var imported = 0;
        foreach (var rate in published.Where(r => wanted.Contains(r.Abbreviation) && DateOnly.FromDateTime(r.Date) == date))
        {
            await rates.SetAsync(rate.Abbreviation, date, rate.OfficialRate, rate.Scale, RateSource.Nbrb, ct);
            imported++;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Imported {Count} NBRB rates for {Date}", imported, date);
        return imported;
    }

    private sealed record NbrbRate(
        [property: JsonPropertyName("Cur_Abbreviation")] string Abbreviation,
        [property: JsonPropertyName("Cur_Scale")] int Scale,
        [property: JsonPropertyName("Cur_OfficialRate")] decimal OfficialRate,
        [property: JsonPropertyName("Date")] DateTime Date);
}
