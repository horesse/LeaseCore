using System.Data.Common;
using Hindsight;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Persistence;

public static class ModuleDbContextRegistration
{
    /// <summary>
    /// The database of the system (docs/multitenancy.md): what belongs to no tenant, such as Wolverine's cron schedules and
    /// nodes and the console's queues. The modules' data lives in the tenants' databases (<see cref="TenantCatalog"/>).
    /// </summary>
    public const string SystemConnectionName = "system";

    /// <summary>
    /// Registers a module DbContext against the database of the current tenant (<see cref="CurrentTenant.Of"/>): every
    /// tenant has one database with every module schema in it. Each module owns its schema, including its EF migrations
    /// history table; no FKs cross schemas. History of temporal entities is written by Hindsight triggers (PER-4, NSI
    /// history); every change goes to the audit journal (CMN-3).
    /// </summary>
    public static IHostApplicationBuilder AddModuleDbContext<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : ModuleDbContext
    {
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddScoped<UnitScope>();
        builder.Services.TryAddSingleton<HttpChangeContextProvider>();
        builder.Services.TryAddSingleton<AuditInterceptor>();

        builder.Services.AddDbContext<TContext>((sp, options) =>
        {
            // A DbContext is built for one tenant and stays with it: the options are scoped, like the context. Wolverine
            // builds the contexts at start only to read their models; one without a tenant has no connection string and
            // refuses to connect.
            var tenant = sp.GetRequiredService<CurrentTenant>().Find(sp);
            Configure(options, tenant?.ConnectionString, schema);
            if (tenant is null)
            {
                options.AddInterceptors(TenantlessConnectionGuard.Instance);
            }

            // CMN-3: every module save is written to audit.entries in its own transaction.
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
        });

        // Wolverine's transactional middleware (AutoApplyTransactions) opens its own transaction around every
        // handler that uses a DbContext, which EF's retrying execution strategy rejects. Retries stay with
        // Wolverine's error policies instead of the EF connection. The health check of a DbContext would need a tenant;
        // the tenants' databases are checked by TenantDatabasesHealthCheck instead.
        builder.EnrichNpgsqlDbContext<TContext>(settings =>
        {
            settings.DisableRetry = true;
            settings.DisableHealthChecks = true;
        });
        builder.Services.AddSingleton<IModuleDatabase, ModuleDatabase<TContext>>();
        builder.Services.AddDatabaseInitializer();
        return builder;
    }

    /// <summary>Shared options, also used by design-time factories for <c>dotnet ef migrations</c>.</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string? connectionString, string schema) => options
        .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", schema))
        .UseSnakeCaseNamingConvention()

        // A failed command or save is not an error by itself: the exception goes up to whoever decides. An expected one
        // (a unique violation turned into 409, the missing history table on the first migration) must not show up as
        // an error, and an unexpected one is logged once, with the request or message, by the exception handler or Wolverine.
        .ConfigureWarnings(w => w.Log(
            (RelationalEventId.CommandError, LogLevel.Debug),
            (CoreEventId.SaveChangesFailed, LogLevel.Debug),
            (CoreEventId.QueryIterationFailed, LogLevel.Debug)))
        .UseHindsight(h => h
            .WithChangeContext<HttpChangeContextProvider>()
            .UseHistoryWriter(HistoryWriter.Trigger));
}

/// <summary>A DbContext built outside every tenant may read its model but never reaches a database.</summary>
internal sealed class TenantlessConnectionGuard : DbConnectionInterceptor
{
    public static readonly TenantlessConnectionGuard Instance = new();

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
        throw new TenantRequiredException();

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
        throw new TenantRequiredException();
}
