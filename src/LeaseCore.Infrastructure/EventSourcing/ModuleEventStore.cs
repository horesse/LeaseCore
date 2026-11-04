using JasperFx;
using JasperFx.Events;
using JasperFx.OpenTelemetry;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using Marten;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Weasel.Core;
using Weasel.Postgresql;
using Wolverine.Marten;

namespace LeaseCore.Infrastructure.EventSourcing;

/// <summary>
/// A module's Marten store (docs/marten.md): an event store and a document store in the module's own PostgreSQL schema,
/// in the database of each tenant (docs/multitenancy.md), a session is opened for the tenant of the request or message.
/// Every module that keeps its aggregates as event streams has its own store interface
/// (<c>IContractsStore : IDocumentStore</c>), so two modules never share a stream table or a transaction, just as two
/// EF modules never share a DbContext. The store is integrated with Wolverine as an ancillary store: a handler or an
/// endpoint marked <c>[MartenStore(typeof(IContractsStore))]</c> gets a session of it, its events, documents and
/// outgoing messages commit in one transaction, and the messages leave through the same outbox tables as everywhere
/// else (schema <c>wolverine</c> of the tenant's database).
/// </summary>
public static class ModuleEventStore
{
    /// <summary>
    /// Registers the module's store under <typeparamref name="TStore"/>. Streams are keyed by strings (a <c>long</c> id
    /// in invariant culture, see <see cref="StreamKey"/>): identifiers stay <c>long</c>, as everywhere in LeaseCore.
    /// Documents and events are System.Text.Json, camelCase, enums as names, like the API. The schema objects are
    /// created or updated at start, before the listeners run.
    /// </summary>
    public static MartenServiceCollectionExtensions.MartenStoreExpression<TStore> AddModuleEventStore<TStore>(
        this IHostApplicationBuilder builder, string schema, Action<StoreOptions> configure)
        where TStore : class, IDocumentStore
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddScoped<UnitScope>();
        builder.Services.AddSingleton<ITenantResource, ModuleStoreTenants<TStore>>();

        return builder.Services
            .AddMartenStore<TStore>(services =>
            {
                var options = new StoreOptions();

                // A database per tenant, the tenant's code as Marten's tenant id: Wolverine opens the session of the
                // message's or the request's tenant, and the schema objects are created in every tenant's database.
                options.MultiTenantedDatabases(databases =>
                {
                    foreach (var tenant in services.GetRequiredService<TenantCatalog>().All)
                    {
                        databases.AddSingleTenantDatabase(tenant.ConnectionString, tenant.Id);
                    }
                });
                options.DatabaseSchemaName = schema;
                options.Events.DatabaseSchemaName = schema;
                options.Events.StreamIdentity = StreamIdentity.AsString;

                // Who and why ride with every event: correlation (the request or message), causation and headers.
                options.Events.MetadataConfig.CorrelationIdEnabled = true;
                options.Events.MetadataConfig.CausationIdEnabled = true;
                options.Events.MetadataConfig.HeadersEnabled = true;

                options.UseSystemTextJsonForSerialization(EnumStorage.AsString, Casing.CamelCase);
                options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;

                // SQL goes to the traces (docs/logging.md), not to the log.
                options.DisableNpgsqlLogging = true;
                options.OpenTelemetry.TrackConnections = TrackLevel.Normal;

                // Events appended per type: the "Marten" meter, next to Wolverine's in the dashboard.
                options.OpenTelemetry.TrackEventCounters();

                // CMN-3: every event is an entry of the audit journal, in its transaction.
                options.Listeners.Add(new EventStoreAudit(
                    services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(), services.GetService<TimeProvider>() ?? TimeProvider.System));
                configure(options);
                return options;
            })
            .IntegrateWithWolverine(wolverine =>
            {
                // The store's outbox lives in each tenant's database; what belongs to no tenant goes to the system's
                // (Program fails at start without it; the architecture tests only build the registrations).
                wolverine.MainConnectionString = builder.Configuration.GetConnectionString(ModuleDbContextRegistration.SystemConnectionName);

                // Wolverine keeps an ancillary store's envelopes in the store's own schema unless told otherwise
                // (contracts.wolverine_*): they go to the tenant's `wolverine` schema with everyone else's, the tables a move
                // copies and the one store the durability agents of the tenant drain.
                wolverine.SchemaName = "wolverine";
            })
            .ApplyAllDatabaseChangesOnStartup();
    }

    /// <summary>A sequence in the module's schema for <c>long</c> identifiers of streams and their parts.</summary>
    public static void AddIdSequence(this StoreOptions options, string name)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Storage.ExtendedSchemaObjects.Add(new Sequence(new PostgresqlObjectName(options.DatabaseSchemaName, name, SchemaUtils.IdentifierUsage.General)));
    }

    /// <summary>The next value of a sequence added with <see cref="AddIdSequence"/>.</summary>
    public static async Task<long> NextIdAsync(this IQuerySession session, string sequence, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        var schema = session.DocumentStore.Options.Events.DatabaseSchemaName;

        // The schema and the sequence are the module's own constants, never input.
        var values = await session.QueryAsync<long>($"select nextval('{schema}.{sequence}')", ct);
        return values.Single();
    }

    /// <summary>The stream key of an aggregate with a <c>long</c> id.</summary>
    public static string StreamKey(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
