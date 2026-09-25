using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Persistence;

public static class ModuleDbContextRegistration
{
    /// <summary>Name of the single PostgreSQL database shared by all module schemas.</summary>
    public const string ConnectionName = "leasecore";

    /// <summary>
    /// Registers a module DbContext against the shared database. Each module owns its
    /// schema, including its own EF migrations history table; no FKs cross schemas.
    /// </summary>
    public static IHostApplicationBuilder AddModuleDbContext<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : DbContext
    {
        builder.Services.AddDbContext<TContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString(ConnectionName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' is not configured.");

            options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema));
        });

        builder.EnrichNpgsqlDbContext<TContext>();
        return builder;
    }
}
