using System.Data.Common;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// An S3-compatible storage of a cluster's companies' files: <c>Endpoint=http://host:9000;AccessKey=…;SecretKey=…</c>.
/// </summary>
public sealed record StorageSite(Uri Endpoint, string AccessKey, string SecretKey)
{
    /// <summary>Where it is, without the keys: <c>rustfs-2.internal:9000</c>.</summary>
    public string Display => Endpoint.Authority;

    /// <summary>The storage of a connection string; <see cref="FormatException"/> says what is missing.</summary>
    public static StorageSite Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var builder = new DbConnectionStringBuilder { ConnectionString = value };
        string Part(string name) => builder.TryGetValue(name, out var part) && part?.ToString() is { Length: > 0 } text
            ? text
            : throw new FormatException($"В строке хранилища нет {name}: Endpoint=http://host:9000;AccessKey=…;SecretKey=…");
        return Uri.TryCreate(Part("Endpoint"), UriKind.Absolute, out var endpoint) && endpoint.Scheme is "http" or "https"
            ? new StorageSite(endpoint, Part("AccessKey"), Part("SecretKey"))
            : throw new FormatException("Endpoint хранилища: адрес http или https, например http://rustfs-2.internal:9000.");
    }
}

/// <summary>
/// Where a company's files and search live (docs/operations.md, «Места данных»): with its cluster. A cluster without
/// places of its own shares the deployment's storage (<c>Storage</c>) and Elasticsearch (<c>ConnectionStrings:elasticsearch</c>);
/// one with them (a company's own server, a dedicated cluster in another data centre) has them entered in the
/// platform's registry or set as <c>ConnectionStrings:cluster-&lt;id&gt;-storage</c> and <c>-search</c>.
/// </summary>
public static class DataSites
{
    /// <summary>The connection string of a cluster's own storage of files: <c>cluster-&lt;id&gt;-storage</c>.</summary>
    public static string StorageConnectionName(string cluster) => $"{TenantCatalog.ClusterConnectionName(cluster)}-storage";

    /// <summary>The address of a cluster's own Elasticsearch: <c>cluster-&lt;id&gt;-search</c>.</summary>
    public static string SearchConnectionName(string cluster) => $"{TenantCatalog.ClusterConnectionName(cluster)}-search";

    /// <summary>
    /// The places of data of <paramref name="cluster"/>: the registry's, else the configuration's; <see langword="null"/>
    /// for the deployment's shared one.
    /// </summary>
    public static (string? Storage, string? Search) Of(IConfiguration configuration, string cluster)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var (storage, search) = PlatformCatalog.ClusterSites(configuration, cluster);
        return (
            Blank(storage) ?? Blank(configuration.GetConnectionString(StorageConnectionName(cluster))),
            Blank(search) ?? Blank(configuration.GetConnectionString(SearchConnectionName(cluster))));
    }

    /// <summary>An Elasticsearch address: absolute http or https, user and password in it allowed.</summary>
    public static Uri ParseSearch(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri
            : throw new FormatException("Адрес Elasticsearch: http или https, например http://elastic:пароль@es-2.internal:9200.");
    }

    /// <summary>Where an Elasticsearch is, without the password.</summary>
    public static string SearchDisplay(string value)
    {
        var uri = ParseSearch(value);
        return $"{uri.Host}:{uri.Port}";
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
