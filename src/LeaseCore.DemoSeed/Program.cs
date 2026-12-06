using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using LeaseCore.Infrastructure.Time;

namespace LeaseCore.DemoSeed;

/// <summary>
/// Demo data for the stand. Started from the Aspire dashboard (resource «demo-seed»), or by hand against a running stand:
/// <c>dotnet run --project src/LeaseCore.DemoSeed -- http://localhost:5000 http://localhost:8080/realms/leasecore</c>.
/// </summary>
internal static class SeedProgram
{
    public static async Task<int> Main(string[] args)
    {
        var api = args.ElementAtOrDefault(0) ?? Environment.GetEnvironmentVariable("services__api__http__0") ?? "http://localhost:5000";
        var authority = args.ElementAtOrDefault(1) ?? Environment.GetEnvironmentVariable("Auth__Authority") ?? "http://localhost:8080/realms/leasecore";
        var password = Environment.GetEnvironmentVariable("DEMO_PASSWORD") ?? "LeaseCore-demo-2026";
        using var keycloak = new HttpClient();

        async Task<HttpClient> LoginAsync(string user)
        {
            using var response = await keycloak.PostAsync(
                new Uri($"{authority.TrimEnd('/')}/protocol/openid-connect/token"),
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "password",
                    ["client_id"] = "leasecore-demo",
                    ["client_secret"] = Environment.GetEnvironmentVariable("DEMO_CLIENT_SECRET") ?? "leasecore-demo-dev-secret",
                    ["username"] = user,
                    ["password"] = password,

                    ["scope"] = "openid",
                }));
            response.EnsureSuccessStatusCode();
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
            var client = new HttpClient { BaseAddress = new Uri(api) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
            return client;
        }

        Console.WriteLine($"Демо-данные: API {api}, Keycloak {authority}");
        // «Today» of the company, as the API counts it (Business:TimeZone), not of the machine the seeder runs on.
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Environment.GetEnvironmentVariable("Business__TimeZone") is { Length: > 0 } id ? id : BusinessTimeProvider.DefaultTimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        await new DemoSeeder(LoginAsync, today, Console.Out).RunAsync(CancellationToken.None);

        return 0;
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
