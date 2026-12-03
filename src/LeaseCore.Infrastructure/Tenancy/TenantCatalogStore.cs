using Finbuckle.MultiTenant.Abstractions;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Finbuckle's store over <see cref="TenantCatalog"/>: a request finds a company the platform added a moment ago. The
/// catalog changes only by the platform's events, so the store is read-only.
/// </summary>
internal sealed class TenantCatalogStore(TenantCatalog catalog) : IMultiTenantStore<LeaseCoreTenant, string>
{
    public Task<LeaseCoreTenant?> GetAsync(string id, CancellationToken cancellationToken) => Task.FromResult(catalog.Find(id));

    public Task<LeaseCoreTenant?> GetByIdentifierAsync(string identifier, CancellationToken cancellationToken) =>
        Task.FromResult(catalog.All.FirstOrDefault(t => t.Identifier == identifier));

    public Task<IEnumerable<LeaseCoreTenant>> GetAllAsync(CancellationToken cancellationToken) => Task.FromResult<IEnumerable<LeaseCoreTenant>>(catalog.All);

    public Task<IEnumerable<LeaseCoreTenant>> GetAllAsync(int take, int skip, CancellationToken cancellationToken) =>
        Task.FromResult<IEnumerable<LeaseCoreTenant>>([.. catalog.All.Skip(skip).Take(take)]);

    public Task<bool> AddAsync(LeaseCoreTenant tenantInfo, CancellationToken cancellationToken) => throw ReadOnly();

    public Task<bool> UpdateAsync(LeaseCoreTenant tenantInfo, CancellationToken cancellationToken) => throw ReadOnly();

    public Task<bool> RemoveAsync(string id, CancellationToken cancellationToken) => throw ReadOnly();

    public Task<bool> RemoveByIdentifierAsync(string identifier, CancellationToken cancellationToken) => throw ReadOnly();

    private static NotSupportedException ReadOnly() => new("The tenants come from the platform's catalog: add or change a company there.");
}
