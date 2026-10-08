using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// The tenants this API serves, read once at start from the configuration (docs/multitenancy.md):
/// <c>Tenancy:Tenants:N:Id</c> and <c>:Name</c> (and <c>:Bucket</c> to keep an existing bucket), with the database in
/// the connection string <c>tenant-&lt;id&gt;</c>, and the company's status and plan in <c>:Status</c>, <c>:Reason</c>,
/// <c>:Since</c>, <c>:DataKeptUntil</c> and <c>:Features</c>. The platform's catalog takes this place later and changes
/// the state on its events (<see cref="SetState"/>); the rest of the code asks this class and does not care where the
/// list came from.
/// </summary>
public sealed partial class TenantCatalog
{
    public const string Section = "Tenancy";

    private readonly Dictionary<string, LeaseCoreTenant> _byId;
    private readonly ConcurrentDictionary<string, TenantState> _states = new(StringComparer.Ordinal);

    public TenantCatalog(IEnumerable<LeaseCoreTenant> tenants, IReadOnlyDictionary<string, TenantState>? states = null)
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

            _states[tenant.Id] = states?.GetValueOrDefault(tenant.Id) ?? TenantState.Working;
        }
    }

    public IReadOnlyList<LeaseCoreTenant> All { get; }

    /// <summary>The connection string of a tenant's database.</summary>
    public static string ConnectionName(string tenantId) => $"tenant-{tenantId}";

    public LeaseCoreTenant? Find(string? id) => id is not null && _byId.TryGetValue(id, out var tenant) ? tenant : null;

    /// <summary>The company's status and plan now.</summary>
    public TenantState StateOf(LeaseCoreTenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return _states[tenant.Id];
    }

    /// <summary>
    /// The company's staff works in it and its plan includes <paramref name="feature"/>: for code that has only the
    /// tenant's code, such as a message handler with its envelope's tenant.
    /// </summary>
    public bool Allows(string? tenantId, string feature) =>
        Find(tenantId) is { } tenant && StateOf(tenant) is { Works: true } state && state.Has(feature);

    /// <summary>
    /// The platform changed the company's status or plan. The next request, job tick and letter meet the new state;
    /// nothing is cached anywhere else.
    /// </summary>
    public void SetState(string tenantId, TenantState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Find(tenantId) is null)
        {
            throw new TenantRequiredException(tenantId);
        }

        _states[tenantId] = state;
    }

    public static TenantCatalog From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var tenants = new List<LeaseCoreTenant>();
        var states = new Dictionary<string, TenantState>(StringComparer.Ordinal);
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
            states[id] = State(section);
        }

        return new TenantCatalog(tenants, states);
    }

    /// <summary>
    /// <c>:Status</c> (<see cref="TenantStatus"/>, Active by default), <c>:Reason</c>, <c>:Since</c>, <c>:DataKeptUntil</c>
    /// and <c>:Features</c>: a list (<c>:Features:0</c>…) or one line separated by commas; absent is every function.
    /// </summary>
    private static TenantState State(IConfigurationSection section)
    {
        var status = TenantStatus.Active;
        if (section["Status"] is { Length: > 0 } text && !Enum.TryParse(text, ignoreCase: true, out status))
        {
            throw new InvalidOperationException(
                $"{section.Path}:Status '{text}' is not one of {string.Join(", ", Enum.GetNames<TenantStatus>())}.");
        }

        var features = section.GetSection("Features") switch
        {
            { Value: { } line } => line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            var list when list.GetChildren().Any() => list.GetChildren().Select(c => c.Value ?? string.Empty).ToArray(),
            _ => null,
        };
        if (features?.FirstOrDefault(f => !Features.All.Contains(f)) is { } unknown)
        {
            throw new InvalidOperationException($"{section.Path}:Features names '{unknown}': not one of {string.Join(", ", Features.All)}.");
        }

        return new TenantState(
            status,
            section["Reason"] is { Length: > 0 } reason ? reason : null,
            section["Since"] is { Length: > 0 } since ? DateTimeOffset.Parse(since, CultureInfo.InvariantCulture) : null,
            section["DataKeptUntil"] is { Length: > 0 } kept ? DateOnly.Parse(kept, CultureInfo.InvariantCulture) : null,
            features?.ToHashSet(StringComparer.Ordinal));
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{1,29}$")]
    private static partial Regex Code();
}
