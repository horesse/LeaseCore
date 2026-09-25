using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaseCore.Reference.Rates;

/// <summary>
/// Background import (REF-3): fills missing days of the last <see cref="NbrbOptions.BackfillDays"/> on start,
/// then imports today and tomorrow (NBRB publishes the next day's rate in the afternoon) on every tick.
/// A failed day is logged and retried on the next tick.
/// </summary>
internal sealed class NbrbImportScheduler(
    IServiceScopeFactory scopes, IOptions<NbrbOptions> options, TimeProvider clock, ILogger<NbrbImportScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        await ImportMissingAsync(today.AddDays(-options.Value.BackfillDays), today.AddDays(1), stoppingToken);

        using var timer = new PeriodicTimer(options.Value.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
            await ImportMissingAsync(today, today.AddDays(1), stoppingToken);
        }
    }

    private async Task ImportMissingAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReferenceDbContext>();
        var importer = scope.ServiceProvider.GetRequiredService<NbrbRateImporter>();
        var expected = options.Value.Currencies.Length;

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var day = date;
            if (await db.ExchangeRates.CountAsync(r => r.Date == day, ct) >= expected)
            {
                continue;
            }

            try
            {
                await importer.ImportAsync(day, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException { CancellationToken.IsCancellationRequested: false })
            {
                logger.LogWarning(ex, "NBRB rates for {Date} are not available yet", day);
            }
        }
    }
}
