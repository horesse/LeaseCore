using LeaseCore.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// A per-tenant resource that has to learn about a company the platform adds while the API runs (docs/multitenancy.md):
/// a module's Marten store gets the company's database, the contract index is created. The EF DbContexts, Wolverine's
/// message store, the OpenFGA store, the bucket and the cache keys ask <see cref="CurrentTenant"/> and need nothing.
/// </summary>
public interface ITenantResource
{
    /// <summary>The company exists: every process registers it before the first request or message for it.</summary>
    Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct);

    /// <summary>The company is new: the process that prepares it creates what the resource needs (schema objects, an index).</summary>
    Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct);

    /// <summary>
    /// The company moves to another database (docs/operations.md): the resource creates its own schema objects of
    /// <paramref name="source"/> in the empty database <paramref name="target"/>, without rows. Most resources keep
    /// nothing in the database and do nothing.
    /// </summary>
    Task CopySchemaAsync(LeaseCoreTenant source, string target, CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// The platform deletes the company (docs/platform.md, «Удаление компании»): the resource removes what it keeps outside
    /// the company's database (a bucket, a store, an index); the platform drops the database itself afterwards. Runs again
    /// without harm: what is gone already is not an error.
    /// </summary>
    Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Adds the companies of the platform to the running API: the catalog and every <see cref="ITenantResource"/>.</summary>
public sealed class TenantDatabases(TenantCatalog catalog, IServiceProvider services)
{
    /// <summary>
    /// Registers the company with every resource, then makes it known: a request finds it only once its stores have it.
    /// <see langword="false"/> when the catalog had it already.
    /// </summary>
    public async Task<bool> AddAsync(LeaseCoreTenant tenant, TenantState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (catalog.Find(tenant.Id) is not null)
        {
            return false;
        }

        foreach (var resource in services.GetServices<ITenantResource>())
        {
            await resource.RegisterAsync(tenant, ct);
        }

        return catalog.Add(tenant, state);
    }

    /// <summary>Creates what every resource needs in a new company.</summary>
    public async Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        foreach (var resource in services.GetServices<ITenantResource>())
        {
            await resource.PrepareAsync(tenant, ct);
        }
    }

    /// <summary>Removes what every resource keeps of the company outside its database, before the platform drops it.</summary>
    public async Task DeleteAsync(LeaseCoreTenant tenant, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        foreach (var resource in services.GetServices<ITenantResource>())
        {
            await resource.DeleteAsync(tenant, ct);
            TenancyLog.ResourceDeleted(logger, tenant.Id, resource.GetType().Name);
        }
    }

    /// <summary>
    /// The schema of <paramref name="source"/> in the database of <paramref name="target"/>, the same company on another
    /// cluster (a move, docs/operations.md): the modules' migrations, Marten's and Wolverine's tables, no rows of
    /// LeaseCore's own (no seeders, no rights). Can run again.
    /// </summary>
    public async Task CopySchemaAsync(LeaseCoreTenant source, LeaseCoreTenant target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var tenants = services.GetRequiredService<CurrentTenant>();
        using (tenants.Use(target))
        {
            await using var scope = services.CreateAsyncScope();
            foreach (var database in services.GetServices<IModuleDatabase>())
            {
                await database.MigrateAsync(scope.ServiceProvider, ct);
            }
        }

        foreach (var resource in services.GetServices<ITenantResource>())
        {
            await resource.CopySchemaAsync(source, target.ConnectionString, ct);
        }
    }
}
