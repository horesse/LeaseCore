using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Healthy when every tenant's database answers; those that do not are in the description with the error. A company the
/// platform works on (a move, a restore that replaces its database) is skipped: its database may be away for a moment.
/// </summary>
internal sealed class TenantDatabasesHealthCheck(TenantCatalog catalog) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var failed = new List<string>();
        foreach (var tenant in catalog.All)
        {
            if (catalog.StateOf(tenant).Maintenance is not null)
            {
                continue;
            }

            try
            {
                // A fresh connection, not the pool's: an idle pooled connection a move or a restore terminated on the server
                // (57P01) would fail the check once although the database answers.
                var unpooled = new NpgsqlConnectionStringBuilder(tenant.ConnectionString) { Pooling = false }.ConnectionString;
                await using var connection = new NpgsqlConnection(unpooled);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand("select 1", connection);
                await command.ExecuteScalarAsync(cancellationToken);
            }
            catch (Exception e) when (e is NpgsqlException or TimeoutException or InvalidOperationException)
            {
                failed.Add($"{tenant.Id} ({e.Message})");
            }
        }

        return failed.Count == 0
            ? HealthCheckResult.Healthy($"{catalog.All.Count} tenant databases answer.")
            : HealthCheckResult.Unhealthy($"Tenant databases do not answer: {string.Join(", ", failed)}.");
    }
}
