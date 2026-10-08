using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The application's <see cref="HybridCache"/> with the tenant in every key and tag (<c>neman:access:…</c>): Redis is
/// shared by the tenants, and the same subject or record id means different people and records in two databases.
/// Code outside a tenant (none caches today) keeps its keys as they are.
/// </summary>
internal sealed class TenantHybridCache(HybridCache inner, CurrentTenant tenant) : HybridCache
{
    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        string key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        // HybridCache runs the factory on a task of its own that does not carry the caller's tenant (one fetch serves
        // every caller waiting for the key), so the factory gets it back explicitly; the key names the tenant anyway.
        var current = tenant.Value;
        return inner.GetOrCreateAsync(
            Key(key),
            (State: state, Factory: factory, Tenant: current, Tenants: tenant),
            static async (s, ct) =>
            {
                using (s.Tenant is null ? null : s.Tenants.Use(s.Tenant))
                {
                    return await s.Factory(s.State, ct);
                }
            },
            options,
            Tags(tags),
            cancellationToken);
    }

    public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
        inner.SetAsync(Key(key), value, options, Tags(tags), cancellationToken);

    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        inner.RemoveAsync(Key(key), cancellationToken);

    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) =>
        inner.RemoveByTagAsync(Key(tag), cancellationToken);

    /// <summary>Puts the decorator around whatever <c>AddHybridCache</c> registered.</summary>
    internal static void Decorate(IServiceCollection services)
    {
        services.AddHybridCache();
        var registered = services.Last(d => d.ServiceType == typeof(HybridCache) && !d.IsKeyedService);
        services.Remove(registered);
        services.AddSingleton<HybridCache>(sp => new TenantHybridCache(Create(sp, registered), sp.GetRequiredService<CurrentTenant>()));
    }

    private static HybridCache Create(IServiceProvider services, ServiceDescriptor registered) => registered switch
    {
        { ImplementationInstance: HybridCache instance } => instance,
        { ImplementationFactory: { } factory } => (HybridCache)factory(services),
        { ImplementationType: { } type } => (HybridCache)ActivatorUtilities.CreateInstance(services, type),
        _ => throw new InvalidOperationException("HybridCache is registered in a way the tenant decorator does not know."),
    };

    private string Key(string key) => tenant.Value is { } current ? $"{current.Id}:{key}" : key;

    private IEnumerable<string>? Tags(IEnumerable<string>? tags) => tags is null || tenant.Value is null ? tags : tags.Select(Key).ToArray();
}
