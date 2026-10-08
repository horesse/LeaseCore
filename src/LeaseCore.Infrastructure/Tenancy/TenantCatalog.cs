using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The tenants this API serves, read once at start from the configuration (docs/multitenancy.md):
/// <c>Tenancy:Tenants:N:Id</c> and <c>:Name</c> (and <c>:Bucket</c> to keep an existing bucket), with the database in
/// the connection string <c>tenant-&lt;id&gt;</c>. The platform's catalog takes this place later; the rest of the code
/// asks this class and does not care where the list came from.
/// </summary>
public sealed partial class TenantCatalog
{
    public const string Section = "Tenancy";

    private readonly Dictionary<string, LeaseCoreTenant> _byId;

    public TenantCatalog(IEnumerable<LeaseCoreTenant> tenants)
    {
        ArgumentNullException.ThrowIfNull(tenants);
        All = tenants.ToArray();
        if (All.Count == 0)
        {
            throw new InvalidOperationException($"No tenants are configured: set {Section}:Tenants:0:Id and the connection string tenant-<id>.");
        }

        _byId = new Dictionary<string, LeaseCoreTenant>(StringComparer.Ordinal);
        foreach (var tenant in All)
        {
            if (!_byId.TryAdd(tenant.Id, tenant))
            {
                throw new InvalidOperationException($"Tenant {tenant.Id} is configured twice.");
            }
        }
    }

    public IReadOnlyList<LeaseCoreTenant> All { get; }

    /// <summary>The connection string of a tenant's database.</summary>
    public static string ConnectionName(string tenantId) => $"tenant-{tenantId}";

    public LeaseCoreTenant? Find(string? id) => id is not null && _byId.TryGetValue(id, out var tenant) ? tenant : null;

    public static TenantCatalog From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var tenants = new List<LeaseCoreTenant>();
        foreach (var section in configuration.GetSection($"{Section}:Tenants").GetChildren())
        {
            var id = section["Id"];
            if (id is null || !Code().IsMatch(id))
            {
                throw new InvalidOperationException(
                    $"{section.Path}:Id '{id}' is not a tenant code: lower-case latin letters, digits and dashes, 2 to 30 of them, a letter first.");
            }

            var connectionString = configuration.GetConnectionString(ConnectionName(id))
                ?? throw new InvalidOperationException($"Tenant {id} has no database: set the connection string '{ConnectionName(id)}'.");
            tenants.Add(new LeaseCoreTenant
            {
                Id = id,
                Identifier = id,
                Name = section["Name"] is { Length: > 0 } name ? name : id,
                ConnectionString = connectionString,
                Bucket = section["Bucket"] is { Length: > 0 } bucket ? bucket : $"lc-{id}",
            });
        }

        return new TenantCatalog(tenants);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,29}$")]
    private static partial Regex Code();
}
