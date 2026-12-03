using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Hosting;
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

    /// <summary>The pending migrations; Marten's stores have none, they update themselves.</summary>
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

/// <summary>Applies module migrations, runs seeders and reconciles OpenFGA.</summary>
public sealed partial class ApplicationDatabase(
    IServiceProvider services,
    IEnumerable<IModuleDatabase> databases,
    IConfiguration configuration,
    ILogger<ApplicationDatabase> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();

        if (configuration.GetValue("Database:Migrate", true))
        {
            foreach (var database in databases)
            {
                var applied = await database.MigrateAsync(scope.ServiceProvider, cancellationToken);
                if (applied.Count > 0)
                {
                    Migrated(logger, database.Name, applied.Count, string.Join(", ", applied));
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

    public async Task<IReadOnlyList<string>> PendingAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var pending = new List<string>();
        foreach (var database in databases)
        {
            pending.AddRange((await database.PendingAsync(scope.ServiceProvider, cancellationToken)).Select(m => $"{database.Name}: {m}"));
        }

        return pending;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Database}: {Count} migrations applied: {Migrations}")]
    private static partial void Migrated(ILogger logger, string database, int count, string migrations);
}

internal sealed partial class DatabaseInitializer(
    ApplicationDatabase initializer, IConfiguration configuration, TimeProvider clock, ILogger<DatabaseInitializer> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        switch (HostRoles.Of(configuration))
        {
            case HostRole.All:
                await initializer.InitializeAsync(cancellationToken);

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
        var waited = false;
        while (true)
        {
            IReadOnlyList<string> pending;
            try
            {
                pending = await initializer.PendingAsync(cancellationToken);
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
                WaitingForMigrator(logger, pending.Count, pending[0]);
                waited = true;
            }

            await Task.Delay(TimeSpan.FromSeconds(poll), clock, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application database waits for the migrator: {Count} pending, first {Migration}")]
    private static partial void WaitingForMigrator(ILogger logger, int count, string migration);
}

public static class DatabaseInitializerRegistration
{
    public static IServiceCollection AddDatabaseInitializer(this IServiceCollection services)
    {
        services.TryAddSingleton<ApplicationDatabase>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DatabaseInitializer>());
        return services;
    }
}
