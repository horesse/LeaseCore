using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// The migrator's work (docs/operations.md): updates the schemas of every company in waves. The canary company goes
/// first and alone; then the rest in batches, the companies of a batch side by side. A batch with a failed company is
/// the last one: the companies after it keep their schemas, and the release stops there, before the API of the new
/// version starts. Already updated companies keep working on the old API too, because a migration only expands the
/// schema (<c>MigrationSafetyTests</c>).
/// </summary>
/// <remarks>
/// Settings: <c>Migrator:Canary</c> (a company's code; the first company of the catalog by default),
/// <c>Migrator:BatchSize</c> (10) and <c>Migrator:Parallelism</c> (4). A company the platform is still preparing is left
/// out: its preparation migrates it.
/// </remarks>
public sealed partial class MigrationWaves(
    TenantInitializer initializer,
    TenantCatalog catalog,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<MigrationWaves> logger)
{
    public const string Section = "Migrator";

    /// <summary>Runs every wave until the end or the first failed one.</summary>
    public async Task<MigrationReport> RunAsync(CancellationToken cancellationToken)
    {
        var batchSize = configuration.GetValue($"{Section}:BatchSize", 10);
        var parallelism = configuration.GetValue($"{Section}:Parallelism", 4);
        var tenants = catalog.All.Where(t => catalog.StateOf(t).Status is not TenantStatus.Provisioning).ToList();
        var waves = Plan(tenants, configuration[$"{Section}:Canary"], batchSize);

        var results = new List<TenantMigration>();
        for (var i = 0; i < waves.Count; i++)
        {
            var wave = waves[i];
            WaveStarted(logger, i + 1, waves.Count, string.Join(", ", wave.Select(t => t.Id)));
            var outcomes = new TenantMigration[wave.Count];
            await Parallel.ForEachAsync(
                Enumerable.Range(0, wave.Count),
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism), CancellationToken = cancellationToken },
                async (index, ct) => outcomes[index] = await MigrateAsync(wave[index], i + 1, ct));
            results.AddRange(outcomes);

            if (outcomes.Any(o => o.Outcome is MigrationOutcome.Failed))
            {
                var rest = waves.Skip(i + 1).SelectMany(w => w).ToList();
                results.AddRange(rest.Select(t => new TenantMigration(t.Id, 0, MigrationOutcome.NotReached, [], null)));
                Stopped(logger, i + 1, rest.Count);
                break;
            }
        }

        var report = new MigrationReport(results);
        Finished(logger, report.Updated, report.UpToDate, report.Failed, report.NotReached);
        return report;
    }

    /// <summary>
    /// The waves: the canary (<paramref name="canary"/>, or the first company) alone, then the rest in the catalog's order
    /// by <paramref name="batchSize"/>. An unknown canary is an error: a typo would otherwise skip the canary step.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<LeaseCoreTenant>> Plan(IReadOnlyList<LeaseCoreTenant> tenants, string? canary, int batchSize)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
        if (tenants.Count == 0)
        {
            return [];
        }

        var first = string.IsNullOrWhiteSpace(canary)
            ? tenants[0]
            : tenants.FirstOrDefault(t => t.Id == canary) ?? throw new InvalidOperationException($"The canary '{canary}' is not a company of the catalog.");
        var waves = new List<IReadOnlyList<LeaseCoreTenant>> { new[] { first } };
        waves.AddRange(tenants.Where(t => t.Id != first.Id).Chunk(batchSize));
        return waves;
    }

    private async Task<TenantMigration> MigrateAsync(LeaseCoreTenant tenant, int wave, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        try
        {
            var applied = await initializer.InitializeAsync(tenant, cancellationToken);
            return new TenantMigration(
                tenant.Id, wave, applied.Count > 0 ? MigrationOutcome.Updated : MigrationOutcome.UpToDate, applied, null, clock.GetElapsedTime(started));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            TenantFailed(logger, e, tenant.Id, wave);
            return new TenantMigration(tenant.Id, wave, MigrationOutcome.Failed, [], e.Message, clock.GetElapsedTime(started));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Wave {Wave} of {Waves}: {Tenants}")]
    private static partial void WaveStarted(ILogger logger, int wave, int waves, string tenants);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Tenant} was not updated in wave {Wave}")]
    private static partial void TenantFailed(ILogger logger, Exception exception, string tenant, int wave);

    [LoggerMessage(Level = LogLevel.Error, Message = "Wave {Wave} failed: {Count} companies are left on the old schema")]
    private static partial void Stopped(ILogger logger, int wave, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Migration finished: {Updated} updated, {UpToDate} up to date, {Failed} failed, {NotReached} not reached")]
    private static partial void Finished(ILogger logger, int updated, int upToDate, int failed, int notReached);
}

/// <summary>What happened to a company in the migrator's run.</summary>
public enum MigrationOutcome
{
    /// <summary>Migrations were applied.</summary>
    Updated,

    /// <summary>Its schemas were up to date; the seeders and the rights ran anyway.</summary>
    UpToDate,

    /// <summary>A migration, a seeder or the rights failed; the company may be half-way, every step can run again.</summary>
    Failed,

    /// <summary>A wave before its own failed; its schemas are as they were.</summary>
    NotReached,
}

/// <summary>A company in the migrator's run.</summary>
/// <param name="Tenant">The company's code.</param>
/// <param name="Wave">The wave it was in, from 1; 0 when it was not reached.</param>
/// <param name="Outcome">What happened.</param>
/// <param name="Migrations">The migrations applied, <c>module: migration</c>.</param>
/// <param name="Error">Why it failed.</param>
/// <param name="Duration">How long it took.</param>
public sealed record TenantMigration(
    string Tenant, int Wave, MigrationOutcome Outcome, IReadOnlyList<string> Migrations, string? Error, TimeSpan Duration = default);

/// <summary>The migrator's run; the process exits with <see cref="ExitCode"/>.</summary>
public sealed record MigrationReport(IReadOnlyList<TenantMigration> Tenants)
{
    public int Updated => Tenants.Count(t => t.Outcome is MigrationOutcome.Updated);

    public int UpToDate => Tenants.Count(t => t.Outcome is MigrationOutcome.UpToDate);

    public int Failed => Tenants.Count(t => t.Outcome is MigrationOutcome.Failed);

    public int NotReached => Tenants.Count(t => t.Outcome is MigrationOutcome.NotReached);

    /// <summary>0 when every company is up to date; 1 otherwise, so the Job fails and the release stops.</summary>
    public int ExitCode => Failed + NotReached == 0 ? 0 : 1;
}
