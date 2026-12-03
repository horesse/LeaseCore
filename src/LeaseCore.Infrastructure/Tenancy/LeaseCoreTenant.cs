using Finbuckle.MultiTenant.Abstractions;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// A leasing company that works in LeaseCore (docs/multitenancy.md). Each one has a PostgreSQL database of its own with
/// every module schema in it, an OpenFGA store, a contract index and a file bucket; Kafka, Redis and the Keycloak realm
/// are shared, with the tenant in the message header, the cache key and the token's organization.
/// </summary>
public sealed class LeaseCoreTenant : ITenantInfo<string>
{
    /// <summary>The tenant's code: lower-case latin letters, digits and dashes. Wolverine and Marten know the tenant by it.</summary>
    public required string Id { get; init; }

    /// <summary>The same code as <see cref="Id"/>: the first label of the host (<c>neman.leasecore.by</c>) and the Keycloak organization alias.</summary>
    public required string Identifier { get; init; }

    /// <summary>The company's name, for logs and screens.</summary>
    public required string Name { get; init; }

    /// <summary>The tenant's database.</summary>
    public required string ConnectionString { get; init; }

    /// <summary>The RustFS bucket of the tenant's files.</summary>
    public required string Bucket { get; init; }

    /// <summary>
    /// The storage of the tenant's files when its cluster has one of its own (<see cref="StorageSite"/>, docs/operations.md,
    /// «Места данных»); <see langword="null"/>: the deployment's.
    /// </summary>
    public string? Storage { get; init; }

    /// <summary>The Elasticsearch of the tenant's index when its cluster has one of its own; <see langword="null"/>: the deployment's.</summary>
    public string? Search { get; init; }

    /// <summary>
    /// The demo data of development goes into it (the org tree of the spec, the staff of the dev realm); a company the
    /// platform prepares gets only its head office and its first administrator.
    /// </summary>
    public bool Demo { get; init; }

    /// <summary>The same company with its index on another Elasticsearch: the target of a move, built from the source's data.</summary>
    public LeaseCoreTenant WithSearch(string? search) => new()
    {
        Id = Id, Identifier = Identifier, Name = Name, ConnectionString = ConnectionString, Bucket = Bucket, Storage = Storage, Search = search, Demo = Demo,
    };

    public override string ToString() => Id;
}
