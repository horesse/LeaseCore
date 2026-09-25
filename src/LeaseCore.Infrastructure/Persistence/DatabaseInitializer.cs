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

    Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken);
}

internal sealed class ModuleDatabase<TContext> : IModuleDatabase
    where TContext : DbContext
{
    public string Name => typeof(TContext).Name;

    public async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<TContext>().Database;

        // Stub modules have no migrations yet; nothing to create for them.
        if (database.GetMigrations().Any())
        {
            await database.MigrateAsync(cancellationToken);
        }
    }
}

/// <summary>Seeds reference and demo data. Seeders must be idempotent and run in <see cref="Order"/>.</summary>
public interface IModuleSeeder
{
    int Order { get; }

    Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>
/// Applies module migrations and runs seeders before the app starts serving requests.
/// Controlled by <c>Database:Migrate</c> and <c>Database:Seed</c> (both on by default).
/// </summary>
internal sealed class DatabaseInitializer(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
    IConfiguration configuration,
    ILogger<DatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();

        if (configuration.GetValue("Database:Migrate", true))
        {
            foreach (var database in databases)
            {
                logger.LogInformation("Migrating {Database}", database.Name);
                await database.MigrateAsync(scope.ServiceProvider, cancellationToken);
            }
        }

        if (configuration.GetValue("Database:Seed", true))
        {
            foreach (var seeder in scope.ServiceProvider.GetServices<IModuleSeeder>().OrderBy(s => s.Order))
            {
                await seeder.SeedAsync(scope.ServiceProvider, cancellationToken);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

public static class DatabaseInitializerRegistration
{
    public static IServiceCollection AddDatabaseInitializer(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DatabaseInitializer>());
        return services;
    }
}
