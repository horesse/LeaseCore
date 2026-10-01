using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaseCore.Reference.Rates;

/// <summary>Starts <see cref="NbrbImportJob"/>: sent by the schedule <c>reference-nbrb-rates</c>, or by hand from CritterWatch.</summary>
public sealed record ImportNbrbRates;

public static class ImportNbrbRatesHandler
{
    public static Task Handle(ImportNbrbRates _, NbrbImportJob job, CancellationToken ct) => job.RunAsync(ct);
}

/// <summary>
/// Background import (REF-3): on every <see cref="NbrbOptions.Cron"/> occurrence imports the days of the last
/// <see cref="NbrbOptions.BackfillDays"/> that miss a rate, through tomorrow (NBRB publishes the next day's rate in the
/// afternoon). A complete day is not requested again, so after the first run only today and tomorrow are; a failed day is
/// logged and retried on the next run.
/// </summary>
public sealed class NbrbImportJob(
    IServiceScopeFactory scopes, IOptions<NbrbOptions> options, TimeProvider clock, ILogger<NbrbImportJob> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var from = today.AddDays(-options.Value.BackfillDays);
        var to = today.AddDays(1);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReferenceDbContext>();
        var importer = scope.ServiceProvider.GetRequiredService<NbrbRateImporter>();
        var expected = options.Value.Currencies.Length;
        var complete = await db.ExchangeRates
            .Where(r => r.Date >= from && r.Date <= to)
            .GroupBy(r => r.Date)
            .Where(g => g.Count() >= expected)
            .Select(g => g.Key)
            .ToListAsync(ct);

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (complete.Contains(date))
            {
                continue;
            }

            try
            {
                await importer.ImportAsync(date, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { CancellationToken.IsCancellationRequested: false })
            {
                logger.LogWarning(ex, "NBRB rates for {Date} are not available yet", date);
            }
        }
    }
}
