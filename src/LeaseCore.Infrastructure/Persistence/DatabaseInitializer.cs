using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Hosting;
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

    /// <summary>The migrations the database of the current tenant still lacks; Marten's stores have none, they update themselves.</summary>
    Task<IReadOnlyList<string>> PendingAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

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

    public async Task<IReadOnlyList<string>> PendingAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<TContext>().Database;
        return database.GetMigrations().Any() ? [.. await database.GetPendingMigrationsAsync(cancellationToken)] : [];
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
/// prepares (docs/multitenancy.md): by the migrator for every tenant in waves (<see cref="MigrationWaves"/>), at start in a
/// process that does everything (<see cref="DatabaseInitializer"/>), and for a company the platform adds while the API runs. Controlled by <c>Database:Migrate</c>, <c>Database:Seed</c> and
/// <c>Authorization:ReconcileOnStart</c> (all on by default).
/// </summary>
public sealed partial class TenantInitializer(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
    CurrentTenant tenants,
    IConfiguration configuration,
    ILogger<TenantInitializer> logger)
{
    /// <summary>Prepares <paramref name="tenant"/>; returns the migrations applied, <c>module: migration</c>, empty when its schemas were up to date.</summary>
    public async Task<IReadOnlyList<string>> InitializeAsync(LeaseCoreTenant tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var migrations = new List<string>();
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
                        migrations.AddRange(applied.Select(m => $"{database.Name}: {m}"));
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

        return migrations;
    }

    /// <summary>The migrations <paramref name="tenant"/> still lacks, <c>module: migration</c>.</summary>
    public async Task<IReadOnlyList<string>> PendingAsync(LeaseCoreTenant tenant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        using (tenants.Use(tenant))
        {
            await using var scope = services.CreateAsyncScope();
            var pending = new List<string>();
            foreach (var database in databases)
            {
                pending.AddRange((await database.PendingAsync(scope.ServiceProvider, cancellationToken)).Select(m => $"{database.Name}: {m}"));
            }

            return pending;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Tenant} {Database}: {Count} migrations applied: {Migrations}")]
    private static partial void Migrated(ILogger logger, string tenant, string database, int count, string migrations);
}

/// <summary>
/// Before the app starts serving requests and messages. In a process that does everything (<see cref="HostRole.All"/>:
/// <c>dotnet run</c>, the tests) prepares every tenant's database, one after another. On a stand the migrator does it
/// (docs/operations.md), and the API and the worker only wait until every company's schema is the one they were built
/// for: the first install starts them next to the migrator's Job, and they must not touch the tables before it is done.
/// </summary>
internal sealed partial class DatabaseInitializer(
    TenantInitializer initializer, TenantCatalog catalog, IConfiguration configuration, TimeProvider clock, ILogger<DatabaseInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        switch (HostRoles.Of(configuration))
        {
            case HostRole.All:
                foreach (var tenant in catalog.All)
                {
                    await initializer.InitializeAsync(tenant, cancellationToken);
                }

                break;
            case HostRole.Api or HostRole.Worker when configuration.GetValue("Database:WaitForMigrator", true):
                await WaitForMigratorAsync(cancellationToken);
                break;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private async Task WaitForMigratorAsync(CancellationToken cancellationToken)
    {
        var poll = configuration.GetValue("Database:MigratorPollSeconds", 5);
        foreach (var tenant in catalog.All.Where(t => catalog.StateOf(t).Status is not TenantStatus.Provisioning))
        {
            var waited = false;
            while (true)
            {
                IReadOnlyList<string> pending;
                try
                {
                    pending = await initializer.PendingAsync(tenant, cancellationToken);
                }
                catch (Exception e) when (e is Npgsql.NpgsqlException)
                {
                    // The database is not up yet (the first install starts everything at once).
                    pending = [e.Message];
                }

                if (pending.Count == 0)
                {
                    break;
                }

                if (!waited)
                {
                    WaitingForMigrator(logger, tenant.Id, pending.Count, pending[0]);
                    waited = true;
                }

                await Task.Delay(TimeSpan.FromSeconds(poll), clock, cancellationToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Tenant} waits for the migrator: {Count} pending, first {Migration}")]
    private static partial void WaitingForMigrator(ILogger logger, string tenant, int count, string migration);
}

public static class DatabaseInitializerRegistration
{
    public static IServiceCollection AddDatabaseInitializer(this IServiceCollection services)
    {
        services.TryAddSingleton<TenantInitializer>();
        services.TryAddSingleton<MigrationWaves>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DatabaseInitializer>());
        return services;
    }
}
