using Finbuckle.MultiTenant.Abstractions;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Finbuckle's store over <see cref="TenantCatalog"/>: a request finds a company the platform added a moment ago. The
/// catalog changes only by the platform's events, so the store is read-only.
/// </summary>
internal sealed class TenantCatalogStore(TenantCatalog catalog) : IMultiTenantStore<LeaseCoreTenant>
{
    public Task<LeaseCoreTenant?> GetAsync(string id) => Task.FromResult(catalog.Find(id));

    public Task<LeaseCoreTenant?> GetByIdentifierAsync(string identifier) =>
        Task.FromResult(catalog.All.FirstOrDefault(t => t.Identifier == identifier));

    public Task<IEnumerable<LeaseCoreTenant>> GetAllAsync() => Task.FromResult<IEnumerable<LeaseCoreTenant>>(catalog.All);

    public Task<IEnumerable<LeaseCoreTenant>> GetAllAsync(int take, int skip) =>
        Task.FromResult<IEnumerable<LeaseCoreTenant>>([.. catalog.All.Skip(skip).Take(take)]);

    public Task<bool> AddAsync(LeaseCoreTenant tenantInfo) => throw ReadOnly();

    public Task<bool> UpdateAsync(LeaseCoreTenant tenantInfo) => throw ReadOnly();

    public Task<bool> RemoveAsync(string identifier) => throw ReadOnly();

    private static NotSupportedException ReadOnly() => new("The tenants come from the platform's catalog: add or change a company there.");
}
