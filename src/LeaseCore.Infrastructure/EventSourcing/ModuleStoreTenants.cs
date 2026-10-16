using LeaseCore.Infrastructure.Tenancy;
using Marten;
using Marten.Storage;

namespace LeaseCore.Infrastructure.EventSourcing;

/// <summary>
/// A module's Marten store learns about a company added while the API runs: its database joins the store's databases,
/// and the process that prepares the company creates the module's schema objects there.
/// </summary>
internal sealed class ModuleStoreTenants<TStore>(TStore store) : ITenantResource
    where TStore : IDocumentStore
{
    private static readonly Lock Gate = new();

    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (((StoreOptions)store.Options).Tenancy is not StaticMultiTenancy tenancy)
        {
            throw new InvalidOperationException($"{typeof(TStore).Name} has no database per tenant.");
        }

        lock (Gate)
        {
            try
            {
                tenancy.GetTenant(tenant.Id);
            }
            catch (JasperFx.MultiTenancy.UnknownTenantIdException)
            {
                tenancy.AddSingleTenantDatabase(tenant.ConnectionString, tenant.Id);
            }
        }

        return Task.CompletedTask;
    }

    public async Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var database = await store.Storage.FindOrCreateDatabase(tenant.Id);
        await database.ApplyAllConfiguredChangesToDatabaseAsync(ct: ct);
    }

    public async Task CopySchemaAsync(LeaseCoreTenant source, string target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        var database = await store.Storage.FindOrCreateDatabase(source.Id);
        await SchemaObjects.ApplyAsync(target, database.AllObjects(), ct);
    }
}
