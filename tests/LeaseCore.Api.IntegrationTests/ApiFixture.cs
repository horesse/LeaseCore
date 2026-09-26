using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LeaseCore.Api.IntegrationTests;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.Keycloak;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Runs the API against real PostgreSQL and a real Keycloak with the repository realm
/// (deploy/keycloak) and login theme, so tokens and the login page are exactly as in local development.
/// The API listens on a real port and serves the built SPA (src/LeaseCore.Web/dist), so the Playwright
/// scenarios sign in through Keycloak exactly as a user does.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Realm = "leasecore";
    public const string DevPassword = "dev";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17")
        .WithDatabase("leasecore")
        .Build();

    // Picked before Keycloak starts: the realm must list the SPA's redirect URI on this port.
    private readonly int _webPort = FreePort();

    private readonly KeycloakContainer _keycloak;

    private WebApplicationFactory<Program>? _factory;

    public ApiFixture()
    {
        _keycloak = new KeycloakBuilder("keycloak/keycloak:26.6")
            .WithResourceMapping(RealmWithRedirect(WebAddress), "/opt/keycloak/data/import/leasecore-realm.json")
            .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-keycloak-theme.jar")), "/opt/keycloak/providers/")
            .WithCommand("--import-realm")
            .Build();
    }

    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _keycloak.StartAsync());

        // Program reads configuration while building, so pass it through the environment.
        Environment.SetEnvironmentVariable("ConnectionStrings__leasecore", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("Auth__Authority", Authority);
        Environment.SetEnvironmentVariable("Auth__RequireHttpsMetadata", "false");
        Environment.SetEnvironmentVariable("Reference__Nbrb__Enabled", "false");
        Environment.SetEnvironmentVariable("Web__Root", WebRoot());

        _factory = new WebApplicationFactory<Program>();
        _factory.UseKestrel(_webPort);
        _factory.StartServer();
    }

    public string Authority => new Uri(new Uri(_keycloak.GetBaseAddress()), $"realms/{Realm}").ToString();

    /// <summary>Where the browser opens the app: the API serving the built SPA.</summary>
    public string WebAddress => $"http://localhost:{_webPort}";

    public async Task<HttpClient> CreateClientAsync(string? userName = null)
    {
        var client = Factory.CreateClient();
        if (userName is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(userName));
        }

        return client;
    }

    public async Task<string> GetAccessTokenAsync(string userName)
    {
        using var http = new HttpClient();
        using var response = await http.PostAsync(
            $"{Authority}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "leasecore-web",
                ["username"] = userName,
                ["password"] = DevPassword,
            }));

        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return token?.AccessToken ?? throw new InvalidOperationException("Keycloak returned no access token.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _keycloak.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>The repository realm plus this run's SPA origin among the web client's redirect URIs.</summary>
    private static byte[] RealmWithRedirect(string webAddress)
    {
        var realm = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-realm.json")))!;
        var client = realm["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "leasecore-web")!;
        client["redirectUris"]!.AsArray().Add($"{webAddress}/*");
        return System.Text.Encoding.UTF8.GetBytes(realm.ToJsonString());
    }

    /// <summary>src/LeaseCore.Web/dist, built by the LeaseCore.Web project (a build-order reference of this one).</summary>
    private static string WebRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LeaseCore.slnx")))
        {
            dir = dir.Parent;
        }

        var root = Path.Combine(dir?.FullName ?? throw new InvalidOperationException("LeaseCore.slnx not found above the test output."), "src", "LeaseCore.Web", "dist");
        return File.Exists(Path.Combine(root, "index.html"))
            ? root
            : throw new InvalidOperationException($"The SPA is not built: {root}/index.html is missing. Build src/LeaseCore.Web first.");
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
