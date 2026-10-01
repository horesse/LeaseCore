using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LeaseCore.Informing.Planning;

public sealed class InformingJobOptions
{
    public const string Section = "Informing:Job";

    public bool Enabled { get; set; } = true;

    /// <summary>How often dated letters are planned and due letters sent; a batch goes at most this late.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The background task of informing: every <see cref="InformingJobOptions.Interval"/> it queues the dated letters of
/// today (<see cref="LetterPlanner"/>), sends what is due (<see cref="LetterDispatcher"/>, the batches included) and
/// removes from the journal the letters older than the retention of the settings.
/// </summary>
[SystemHandler("The informing job has no caller: it plans, sends and purges letters of every contract.")]
public sealed class InformingJob(
    LetterPlanner planner, LetterDispatcher dispatcher, IServiceScopeFactory scopes, IOptions<InformingJobOptions> options, TimeProvider clock, ILogger<InformingJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        do
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "The informing job failed; it runs again on the next tick");
            }
        }
        while (await WaitAsync(stoppingToken));
    }

    /// <summary>One tick: plan, send, purge.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        await planner.PlanAsync(ct);
        await dispatcher.DispatchAsync(ct);
        await PurgeAsync(ct);
    }

    private async Task PurgeAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InformingDbContext>();
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var before = clock.GetUtcNow().AddMonths(-settings.RetentionMonths);
        var old = await db.Letters.IgnoreQueryFilters().Where(l => l.CreatedAt < before).OrderBy(l => l.Id).Take(500).ToListAsync(ct);
        if (old.Count == 0)
        {
            return;
        }

        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        foreach (var file in old.SelectMany(l => l.Files))
        {
            await storage.DeleteAsync(file.StorageKey, ct);
        }

        db.Letters.RemoveRange(old);
        await db.SaveChangesAsync(ct);
        InformingLog.Purged(logger, old.Count, settings.RetentionMonths);
    }

    private async Task<bool> WaitAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(options.Value.Interval, clock, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
