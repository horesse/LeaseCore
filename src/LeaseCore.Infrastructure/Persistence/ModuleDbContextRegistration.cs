using Hindsight;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Persistence;

public static class ModuleDbContextRegistration
{
    /// <summary>Name of the single PostgreSQL database shared by all module schemas.</summary>
    public const string ConnectionName = "leasecore";

    /// <summary>
    /// Registers a module DbContext against the shared database. Each module owns its schema,
    /// including its EF migrations history table; no FKs cross schemas. History of temporal
    /// entities is written by Hindsight triggers (PER-4, NSI history).
    /// </summary>
    public static IHostApplicationBuilder AddModuleDbContext<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : ModuleDbContext
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddScoped<UnitScope>();
        builder.Services.TryAddSingleton<HttpChangeContextProvider>();

        builder.Services.AddDbContext<TContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' is not configured.");

            Configure(options, connectionString, schema);
        });

        // Hindsight's trigger writer needs SaveChanges and its history rows in one transaction, which a
        // retrying execution strategy forbids unless every call is wrapped; retries stay off for now.
        builder.EnrichNpgsqlDbContext<TContext>(settings => settings.DisableRetry = true);
        builder.Services.AddSingleton<IModuleDatabase, ModuleDatabase<TContext>>();
        builder.Services.AddDatabaseInitializer();
        return builder;
    }

    /// <summary>Shared options, also used by design-time factories for <c>dotnet ef migrations</c>.</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString, string schema) => options
        .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
        .UseSnakeCaseNamingConvention()
        .UseHindsight(h => h
            .WithChangeContext<HttpChangeContextProvider>()
            .UseHistoryWriter(HistoryWriter.Trigger));
}
