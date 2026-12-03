using Finbuckle.MultiTenant.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Runtime;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The tenant the code runs for (docs/multitenancy.md). An HTTP request gets it from its host before anything else runs
/// (<see cref="TenancySetup.UseTenancy"/>); a Wolverine message carries it in its envelope; startup work and other code
/// outside both name it with <see cref="Use"/>. Everything that touches a tenant's data (the module DbContexts, the
/// Marten sessions, the OpenFGA store, the cache keys, the contract index, the file bucket) asks this class.
/// </summary>
public sealed class CurrentTenant(
    TenantCatalog catalog,
    ITenantContext<LeaseCoreTenant, string> context,
    ITenantScopeProvider scopeProvider)
{
    private readonly AsyncLocal<LeaseCoreTenant?> flowTenant = new();

    /// <summary>The tenant of this request, message or <see cref="Use"/> block; <see langword="null"/> outside all of them.</summary>
    public LeaseCoreTenant? Value => flowTenant.Value ?? (scopeProvider.HasScope ? context.TenantInfo : null);

    /// <summary>The tenant, or an exception: code that needs a tenant's data never guesses one.</summary>
    public LeaseCoreTenant Required => Value ?? throw new TenantRequiredException();

    /// <summary>The status and plan of <see cref="Value"/>; <see langword="null"/> without a tenant.</summary>
    public TenantState? State => Value is { } tenant ? catalog.StateOf(tenant) : null;

    /// <summary>Every configured tenant.</summary>
    public IReadOnlyList<LeaseCoreTenant> All => catalog.All;

    /// <summary>Runs the code until the returned scope is disposed as <paramref name="tenant"/>; the tenant before comes back after.</summary>
    public IDisposable Use(LeaseCoreTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var previous = flowTenant.Value;
        Set(tenant);
        return new Restore(flowTenant, previous);
    }

    /// <summary>Makes <paramref name="tenantId"/> the tenant of the code that follows in this flow; an unknown id is an error.</summary>
    public void Set(string tenantId) => Set(catalog.Find(tenantId) ?? throw new TenantRequiredException(tenantId));

    /// <summary>
    /// The tenant of a service scope. A Wolverine handler that takes services from the container gets a scope of its own
    /// with the message's context in it, before the handler's middleware runs, so the envelope's tenant comes first;
    /// otherwise the tenant of the flow.
    /// </summary>
    public LeaseCoreTenant Of(IServiceProvider services) => Find(services) ?? throw new TenantRequiredException();

    /// <summary>
    /// Like <see cref="Of"/>, but <see langword="null"/> without a tenant: for code that builds a service before it is
    /// known whether it touches data (Wolverine's code generation reads the DbContext models at start).
    /// </summary>
    public LeaseCoreTenant? Find(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.GetService<ScopedMessageContextHolder>()?.Context?.TenantId is { Length: > 0 } id && catalog.Find(id) is { } tenant)
        {
            return tenant;
        }

        return Value;
    }

    private void Set(LeaseCoreTenant tenant) => flowTenant.Value = tenant;

    private sealed class Restore(AsyncLocal<LeaseCoreTenant?> flowTenant, LeaseCoreTenant? previous) : IDisposable
    {
        public void Dispose() => flowTenant.Value = previous;
    }
}

/// <summary>Code that needs a tenant's data ran with no tenant, or with one that is not configured.</summary>
public sealed class TenantRequiredException : InvalidOperationException
{
    public TenantRequiredException()
        : base("No tenant: this code reads or writes a tenant's data, but runs outside a request, a message or CurrentTenant.Use of one.")
    {
    }

    public TenantRequiredException(string tenantId)
        : base($"Tenant '{tenantId}' is not configured.")
    {
    }

    public TenantRequiredException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
