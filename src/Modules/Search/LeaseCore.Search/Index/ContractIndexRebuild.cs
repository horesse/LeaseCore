using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Search.Index;

/// <summary>
/// The projection is rebuildable from PostgreSQL: on start the index is created when missing and every contract is
/// indexed again, so a new mapping or a lost event heals itself. Retries while Elasticsearch is starting.
/// </summary>
internal sealed class ContractIndexRebuild(IServiceScopeFactory scopes, ILogger<ContractIndexRebuild> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private const int Attempts = 24;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= Attempts && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!scope.ServiceProvider.GetRequiredService<ElasticsearchClient>().IsConfigured)
                {
                    logger.LogWarning("Elasticsearch is not configured: the contract register is unavailable");
                    return;
                }

                var count = await scope.ServiceProvider.GetRequiredService<ContractIndex>().RebuildAsync(stoppingToken);
                logger.LogInformation("Contract index rebuilt: {Count} contracts", count);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Contract index rebuild failed (attempt {Attempt} of {Attempts})", attempt, Attempts);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }
}
