using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>A module database that can be migrated at startup.</summary>
public interface IModuleDatabase
{
    string Name { get; }

    /// <summary>Applies pending migrations; returns their names, empty when the schema is up to date.</summary>
    Task<IReadOnlyList<string>> MigrateAsync(IServiceProvider services, CancellationToken cancellationToken);

    /// <summary>ORG-11: moves every record of the unit <paramref name="from"/> and below under <paramref name="to"/>; returns how many.</summary>
    Task<int> MoveUnitAsync(string from, string to, CancellationToken cancellationToken);
}

internal sealed class ModuleDatabase<TContext>(IServiceScopeFactory scopes) : IModuleDatabase
    where TContext : DbContext
{
    public string Name => typeof(TContext).Name;

    public async Task<int> MoveUnitAsync(string from, string to, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await Scoping.UnitPaths.RewriteAsync(scope.ServiceProvider.GetRequiredService<TContext>(), from, to, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<TContext>().Database;

        // Stub modules have no migrations yet; nothing to create for them.
        if (!database.GetMigrations().Any())
        {
            return [];
        }

        var pending = (await database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count > 0)
        {
            await database.MigrateAsync(cancellationToken);
        }

        return pending;
    }
}

/// <summary>Seeds reference and demo data. Seeders must be idempotent and run in <see cref="Order"/>.</summary>
public interface IModuleSeeder
{
    int Order { get; }

    Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>
/// Applies module migrations and runs seeders, then brings the tuples of OpenFGA in line with the data
/// (docs/authorization.md): a new or emptied store would otherwise let nobody see anything. Runs as the tenant it
/// prepares (docs/multitenancy.md): at start for every tenant (<see cref="DatabaseInitializer"/>), and for a company the
/// platform adds while the API runs. Controlled by <c>Database:Migrate</c>, <c>Database:Seed</c> and
/// <c>Authorization:ReconcileOnStart</c> (all on by default).
/// </summary>
public sealed partial class TenantInitializer(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
    CurrentTenant tenants,
    IConfiguration configuration,
    ILogger<TenantInitializer> logger)
{
    public async Task InitializeAsync(LeaseCoreTenant tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        using (tenants.Use(tenant))
        {
            await using var scope = services.CreateAsyncScope();

            if (configuration.GetValue("Database:Migrate", true))
            {
                foreach (var database in databases)
                {
                    var applied = await database.MigrateAsync(scope.ServiceProvider, cancellationToken);
                    if (applied.Count > 0)
                    {
                        Migrated(logger, tenant.Id, database.Name, applied.Count, string.Join(", ", applied));
                    }
                }
            }

            if (configuration.GetValue("Database:Seed", true))
            {
                foreach (var seeder in scope.ServiceProvider.GetServices<IModuleSeeder>().OrderBy(s => s.Order))
                {
                    await seeder.SeedAsync(scope.ServiceProvider, cancellationToken);
                }
            }

            if (configuration.GetValue("Authorization:ReconcileOnStart", true) && services.GetService<AccessReconciler>() is { } access)
            {
                await access.ReconcileAsync(cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Tenant} {Database}: {Count} migrations applied: {Migrations}")]
    private static partial void Migrated(ILogger logger, string tenant, string database, int count, string migrations);
}

/// <summary>Prepares every tenant's database before the app starts serving requests, one after another.</summary>
internal sealed class DatabaseInitializer(TenantInitializer initializer, CurrentTenant tenants) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in tenants.All)
        {
            await initializer.InitializeAsync(tenant, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public static class DatabaseInitializerRegistration
{
    public static IServiceCollection AddDatabaseInitializer(this IServiceCollection services)
    {
        services.TryAddSingleton<TenantInitializer>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DatabaseInitializer>());
        return services;
    }
}
