using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Search.Index;

/// <summary>
/// A thin client of the Elasticsearch REST API: the register needs a mapping, a bulk upsert and a search, so the
/// requests are plain JSON over <see cref="HttpClient"/>. The address comes from the connection string
/// <c>elasticsearch</c> (Aspire gives <c>http://elastic:password@host:port</c>), or from the current company's cluster
/// when it has an Elasticsearch of its own (<see cref="LeaseCoreTenant.Search"/>, docs/operations.md, «Места данных»).
/// </summary>
/// <remarks>
/// A singleton over a named client of <see cref="IHttpClientFactory"/>: Wolverine builds handlers without service
/// location, so the client is a plain type registration rather than a typed-client factory.
/// </remarks>
public sealed class ElasticsearchClient
{
    public const string ConnectionName = "elasticsearch";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // A cluster's own Elasticsearch: one client per address for the process, as the factory's are for the deployment's.
    private static readonly ConcurrentDictionary<string, HttpClient> Sites = new(StringComparer.Ordinal);

    private readonly IHttpClientFactory _clients;
    private readonly CurrentTenant? _tenant;
    private readonly string? _site;

    public ElasticsearchClient(IHttpClientFactory clients, CurrentTenant tenant)
    {
        _clients = clients;
        _tenant = tenant;
    }

    private ElasticsearchClient(IHttpClientFactory clients, string? site)
    {
        _clients = clients;
        _site = site;
    }

    /// <summary>The Elasticsearch of a place of data (<see langword="null"/>: the deployment's), whatever the current company.</summary>
    public ElasticsearchClient At(string? site) => new(_clients, site);

    public bool IsConfigured => Http.BaseAddress is not null;

    private HttpClient Http => (_tenant is null ? _site : _tenant.Value?.Search) is { Length: > 0 } site
        ? Sites.GetOrAdd(site, Create)
        : _clients.CreateClient(ConnectionName);

    public async Task<bool> ExistsAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(new HttpRequestMessage(HttpMethod.Head, path), ct);
        return response.StatusCode != HttpStatusCode.NotFound && await EnsureSuccessAsync(response, ct);
    }

    public async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(Json), Encoding.UTF8, "application/json");
        }

        using var response = await SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<JsonNode>(Json, ct);
    }

    /// <summary>The <c>_bulk</c> API takes newline-delimited JSON.</summary>
    public async Task<JsonNode?> BulkAsync(string path, IEnumerable<JsonNode> lines, CancellationToken ct)
    {
        var body = new StringBuilder();
        foreach (var line in lines)
        {
            body.Append(line.ToJsonString(Json)).Append('\n');
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body.ToString(), Encoding.UTF8, "application/x-ndjson"),
        };
        using var response = await SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<JsonNode>(Json, ct);
        if (result?["errors"]?.GetValue<bool>() == true)
        {
            var first = result["items"]?.AsArray().Select(i => i?.AsObject().First().Value?["error"]).FirstOrDefault(e => e is not null);
            throw new InvalidOperationException($"Elasticsearch rejected a bulk item: {first?.ToJsonString()}");
        }

        return result;
    }

    private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => IsConfigured
        ? Http.SendAsync(request, ct)
        : throw new InvalidOperationException($"Elasticsearch is not configured: set the connection string '{ConnectionName}'.");

    private static async Task<bool> EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var text = response.Content is null ? string.Empty : await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Elasticsearch answered {(int)response.StatusCode}: {text}", null, response.StatusCode);
        }

        return true;
    }

    internal static void Register(IHostApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString(ConnectionName);
        builder.Services.AddSingleton<ElasticsearchClient>();
        builder.Services.AddHttpClient(ConnectionName, client =>
        {
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                Address(client, connectionString);
            }
        });
    }

    private static HttpClient Create(string site)
    {
        var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
        Address(client, site);
        return client;
    }

    private static void Address(HttpClient client, string connectionString)
    {
        var uri = new Uri(connectionString);
        client.BaseAddress = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(uri.UserInfo))));
        }
    }
}
