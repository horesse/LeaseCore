using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>Healthy when every tenant's database answers; the names of those that do not are in the description.</summary>
internal sealed class TenantDatabasesHealthCheck(TenantCatalog catalog) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var failed = new List<string>();
        foreach (var tenant in catalog.All)
        {
            try
            {
                await using var connection = new NpgsqlConnection(tenant.ConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand("select 1", connection);
                await command.ExecuteScalarAsync(cancellationToken);
            }
            catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
            {
                failed.Add(tenant.Id);
            }
        }

        return failed.Count == 0
            ? HealthCheckResult.Healthy($"{catalog.All.Count} tenant databases answer.")
            : HealthCheckResult.Unhealthy($"Tenant databases do not answer: {string.Join(", ", failed)}.");
    }
}
