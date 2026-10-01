using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Informing.Planning;

public sealed class InformingJobOptions
{
    public const string Section = "Informing:Job";

    public bool Enabled { get; set; } = true;

    /// <summary>When dated letters are planned and due letters sent (cron, docs/jobs.md); a batch goes at most one step late.</summary>
    public string Cron { get; set; } = "* * * * *";
}

/// <summary>Starts <see cref="InformingJob"/>: sent by the schedule <c>informing-letters</c>, or by hand from CritterWatch.</summary>
public sealed record RunInformingJob;

public static class RunInformingJobHandler
{
    public static Task Handle(RunInformingJob _, InformingJob job, CancellationToken ct) => job.RunAsync(ct);
}

/// <summary>
/// The background job of informing: on every <see cref="InformingJobOptions.Cron"/> occurrence (<see cref="RunInformingJob"/>) it queues the dated letters of
/// today (<see cref="LetterPlanner"/>), sends what is due (<see cref="LetterDispatcher"/>, the batches included) and
/// removes from the journal the letters older than the retention of the settings.
/// </summary>
[SystemHandler("The informing job has no caller: it plans, sends and purges letters of every contract.")]
public sealed class InformingJob(
    LetterPlanner planner, LetterDispatcher dispatcher, IServiceScopeFactory scopes, TimeProvider clock, ILogger<InformingJob> logger)
{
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
}
