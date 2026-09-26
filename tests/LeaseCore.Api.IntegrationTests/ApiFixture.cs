using System.Net.Http.Headers;
using System.Net.Http.Json;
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
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Realm = "leasecore";
    public const string DevPassword = "dev";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17")
        .WithDatabase("leasecore")
        .Build();

    private readonly KeycloakContainer _keycloak = new KeycloakBuilder("keycloak/keycloak:26.6")
        .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-realm.json")), "/opt/keycloak/data/import/")
        .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-keycloak-theme.jar")), "/opt/keycloak/providers/")
        .WithCommand("--import-realm")
        .Build();

    private WebApplicationFactory<Program>? _factory;

    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _keycloak.StartAsync());

        // Program reads configuration while building, so pass it through the environment.
        Environment.SetEnvironmentVariable("ConnectionStrings__leasecore", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable("Auth__Authority", Authority);
        Environment.SetEnvironmentVariable("Auth__RequireHttpsMetadata", "false");
        Environment.SetEnvironmentVariable("Reference__Nbrb__Enabled", "false");

        _factory = new WebApplicationFactory<Program>();
        _ = _factory.Server;
    }

    public string Authority => new Uri(new Uri(_keycloak.GetBaseAddress()), $"realms/{Realm}").ToString();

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

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
