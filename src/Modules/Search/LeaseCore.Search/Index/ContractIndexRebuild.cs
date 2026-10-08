using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Search.Index;

/// <summary>
/// The projection is rebuildable from PostgreSQL: on start the index is created when missing and every contract is
/// indexed again, so a new mapping or a lost event heals itself. Starts once the host has started, because the rebuild
/// reads the contracts through Wolverine, which starts after the modules' hosted services. Retries while Elasticsearch
/// is starting. Each tenant's index in turn, as that tenant.
/// </summary>
internal sealed class ContractIndexRebuild(
    IServiceScopeFactory scopes, CurrentTenant tenants, IHostApplicationLifetime lifetime, ILogger<ContractIndexRebuild> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private const int Attempts = 24;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
        await using (stoppingToken.Register(() => started.TrySetCanceled(stoppingToken)))
        {
            await started.Task;
        }

        foreach (var tenant in tenants.All)
        {
            using (tenants.Use(tenant))
            {
                if (!await RebuildAsync(tenant, stoppingToken))
                {
                    return;
                }
            }
        }
    }

    /// <summary>False when there is nothing to rebuild into: Elasticsearch is not configured.</summary>
    private async Task<bool> RebuildAsync(LeaseCoreTenant tenant, CancellationToken stoppingToken)
    {
        for (var attempt = 1; attempt <= Attempts && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                // The scope's message bus is created now, as the tenant: the contracts are read from its database.
                await using var scope = scopes.CreateAsyncScope();
                if (!scope.ServiceProvider.GetRequiredService<ElasticsearchClient>().IsConfigured)
                {
                    logger.LogWarning("Elasticsearch is not configured: the contract register is unavailable");
                    return false;
                }

                var count = await scope.ServiceProvider.GetRequiredService<ContractIndex>().RebuildAsync(stoppingToken);
                logger.LogInformation("Contract index of {Tenant} rebuilt: {Count} contracts", tenant.Id, count);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Contract index rebuild of {Tenant} failed (attempt {Attempt} of {Attempts})", tenant.Id, attempt, Attempts);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }

        return true;
    }
}
