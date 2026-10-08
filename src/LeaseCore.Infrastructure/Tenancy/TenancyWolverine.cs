using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.Runtime;
using Wolverine.Http.Runtime.MultiTenancy;
using Wolverine.Postgresql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Wolverine with a tenant per message (docs/multitenancy.md). The message store keeps the inbox, the outbox and the
/// scheduled messages of every tenant in the tenant's own database (schema <c>wolverine</c>), next to the module schemas,
/// so a module's change and the events it sends commit in one transaction there; the database of the system
/// (<c>ConnectionStrings:system</c>) keeps what belongs to no tenant: the cron schedules, the nodes, the console.
/// </summary>
public static class TenancyWolverine
{
    /// <summary>Every configured tenant's database becomes a database of the message store.</summary>
    public static IPostgresqlBackedPersistence WithTenantDatabases(this IPostgresqlBackedPersistence persistence, TenantCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(persistence);
        ArgumentNullException.ThrowIfNull(catalog);
        return persistence.RegisterStaticTenants(tenants =>
        {
            foreach (var tenant in catalog.All)
            {
                tenants.Register(tenant.Id, tenant.ConnectionString);
            }
        });
    }

    /// <summary>
    /// A message bus taken from the container outside a handler (in ASP.NET middleware, a hosted service, a <c>Use</c>
    /// block) speaks for the tenant of the moment: the queries it invokes open the tenant's Marten sessions, the messages
    /// it sends carry the tenant. Inside a handler the container gives the handler's own context, as before. Call after
    /// <c>UseWolverine</c>.
    /// </summary>
    public static IServiceCollection AddTenantMessageBus(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var registered = services.LastOrDefault(d => d.ServiceType == typeof(MessageContext) && !d.IsKeyedService)
            ?? throw new InvalidOperationException("Wolverine is not registered yet: call AddTenantMessageBus after UseWolverine.");
        services.Remove(registered);
        services.AddScoped(sp =>
        {
            var context = new MessageContext(sp.GetRequiredService<IWolverineRuntime>());
            if (sp.GetRequiredService<CurrentTenant>().Value is { } tenant)
            {
                context.TenantId = tenant.Id;
            }

            return context;
        });
        return services;
    }

    /// <summary>
    /// A handler runs as the tenant of its envelope: the code it calls (a service that opens a scope of its own, a
    /// DbContext built inside the handler) sees the same tenant as the DbContexts and Marten sessions Wolverine gave it.
    /// A message with no tenant (a cron tick) runs with none.
    /// </summary>
    public static void UseTenantPerMessage(this WolverineOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);
        opts.Policies.AddMiddleware(typeof(TenantMessageMiddleware));
    }
}

/// <summary>The middleware of <see cref="TenancyWolverine.UseTenantPerMessage"/>. Synchronous on purpose: the tenant it sets stays for the rest of the handler.</summary>
public static class TenantMessageMiddleware
{
    public static void Before(Envelope envelope, CurrentTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(tenant);
        if (envelope.TenantId is { Length: > 0 } id && tenant.Value?.Id != id)
        {
            tenant.Set(id);
        }
    }
}

/// <summary>Wolverine.HTTP takes the request's tenant from Finbuckle, so the messages an endpoint sends and the Marten sessions it opens are the tenant's.</summary>
public sealed class FinbuckleTenantDetection : ITenantDetection
{
    public ValueTask<string?> DetectTenant(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ValueTask.FromResult(context.RequestServices.GetService(typeof(CurrentTenant)) is CurrentTenant { Value: { } tenant } ? tenant.Id : null);
    }
}
