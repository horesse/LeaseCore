using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Platform.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The platform's catalog of companies (docs/platform.md): LeaseCore reads the view <c>catalog.leasecore_tenants</c> of the
/// platform's database once at start, read-only, and then follows the platform's events (<see cref="TenantChanged"/>,
/// <see cref="TenantProvisioningRequested"/>).
/// </summary>
public static class PlatformCatalog
{
    /// <summary>The platform's database.</summary>
    public const string ConnectionName = "platform";

    /// <summary>The view LeaseCore reads; the platform's migrations own it.</summary>
    public const string View = "catalog.leasecore_tenants";

    public static bool IsConfigured(IConfiguration configuration) =>
        !string.IsNullOrWhiteSpace(configuration?.GetConnectionString(ConnectionName));

    /// <summary>
    /// The companies of the catalog, the ones being prepared among them (they answer 503 until they are ready). An empty
    /// catalog is a fresh platform: the API starts and waits for the first company.
    /// </summary>
    public static TenantCatalog Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var records = new List<TenantRecord>();
        using (var connection = new NpgsqlConnection(configuration.GetConnectionString(ConnectionName)))
        {
            connection.Open();
            using var command = new NpgsqlCommand(
                $"select id, name, status, reason, since, data_kept_until, features, cluster, database, bucket, demo from {View} order by id",
                connection);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new TenantRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                    reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5),
                    reader.GetFieldValue<string[]>(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.GetBoolean(10)));
            }
        }

        return new TenantCatalog(
            records.Select(r => TenantCatalog.TenantOf(r, configuration)),
            records.ToDictionary(r => r.Id, TenantCatalog.StateOf, StringComparer.Ordinal),
            allowEmpty: true);
    }

    /// <summary>
    /// The topics between LeaseCore and the platform: the catalog's changes (every process reads them), the requests to
    /// prepare a company (one process prepares it) and the answers.
    /// </summary>
    public static IHostApplicationBuilder AddPlatformTopics(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .AddIncomingIntegrationTopic(PlatformTopics.Tenants, PlatformTopics.Partitions, t => t.Event<TenantChanged>(e => e.Tenant.Id), broadcast: true)
            .AddIncomingIntegrationTopic(PlatformTopics.Provisioning, PlatformTopics.Partitions, t => t.Event<TenantProvisioningRequested>(e => e.Tenant.Id))
            .AddOutgoingIntegrationTopic(PlatformTopics.Tenancy, PlatformTopics.Partitions, t => t
                .Event<TenantPrepared>(e => e.TenantId)
                .Event<TenantPreparationFailed>(e => e.TenantId));
    }
}
