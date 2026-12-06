using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Search.Index;

/// <summary>
/// A thin client of the Elasticsearch REST API: the register needs a mapping, a bulk upsert and a search, so the
/// requests are plain JSON over <see cref="HttpClient"/>. The address comes from the connection string
/// <c>elasticsearch</c> (Aspire gives <c>http://elastic:password@host:port</c>).
/// </summary>
/// <remarks>
/// A singleton over a named client of <see cref="IHttpClientFactory"/>: Wolverine builds handlers without service
/// location, so the client is a plain type registration rather than a typed-client factory.
/// </remarks>
public sealed class ElasticsearchClient(IHttpClientFactory clients)
{
    public const string ConnectionName = "elasticsearch";

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => Http.BaseAddress is not null;

    private HttpClient Http => clients.CreateClient(ConnectionName);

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
            throw new InvalidOperationException("Elasticsearch rejected one or more items in the bulk index operation.");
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
            var detail = response.StatusCode == HttpStatusCode.BadRequest
                && (await ReadErrorTypeAsync(response, ct)) == "resource_already_exists_exception"
                ? " (resource_already_exists_exception)"
                : "";
            throw new HttpRequestException($"Elasticsearch answered {(int)response.StatusCode}{detail}.", null, response.StatusCode);
        }

        return true;
    }

    private static async Task<string?> ReadErrorTypeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(Json, ct);
            return body?["error"] is JsonObject error ? error["type"]?.GetValue<string>() : null;
        }
        catch (JsonException)
        {
            return null;
        }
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
