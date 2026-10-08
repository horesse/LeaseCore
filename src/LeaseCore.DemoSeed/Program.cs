using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Infrastructure.Time;

namespace LeaseCore.DemoSeed;

/// <summary>
/// Demo data for the stand. Started from the Aspire dashboard (resource «demo-seed»), or by hand against a running stand:
/// <c>dotnet run --project src/LeaseCore.DemoSeed -- http://localhost:5000 http://localhost:8080/realms/leasecore demo,neman</c>.
/// Every company of the list (<c>DemoSeed:Tenants</c>, the third argument) gets the same world in its own database: the
/// seeder names the company in the <c>X-Tenant</c> header, which the local API accepts (docs/multitenancy.md).
/// </summary>
internal static class SeedProgram
{
    public static async Task<int> Main(string[] args)
    {
        var api = args.ElementAtOrDefault(0) ?? Environment.GetEnvironmentVariable("services__api__http__0") ?? "http://localhost:5000";
        var authority = args.ElementAtOrDefault(1) ?? Environment.GetEnvironmentVariable("Auth__Authority") ?? "http://localhost:8080/realms/leasecore";
        var password = Environment.GetEnvironmentVariable("DEMO_PASSWORD") ?? "dev";
        var tenants = (args.ElementAtOrDefault(2) ?? Environment.GetEnvironmentVariable("DemoSeed__Tenants") ?? "demo")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        using var keycloak = new HttpClient();

        async Task<HttpClient> LoginAsync(string user, string tenant)
        {
            using var response = await keycloak.PostAsync(
                new Uri($"{authority.TrimEnd('/')}/protocol/openid-connect/token"),
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "password",
                    ["client_id"] = "leasecore-web",
                    ["username"] = user,
                    ["password"] = password,

                    // The organizations in the token: the API admits only members of the company (docs/multitenancy.md).
                    ["scope"] = "openid organization:*",
                }));
            response.EnsureSuccessStatusCode();
            var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
            var client = new HttpClient { BaseAddress = new Uri(api) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
            client.DefaultRequestHeaders.Add(TenancySettings.HeaderName, tenant);
            return client;
        }

        Console.WriteLine($"Демо-данные: API {api}, Keycloak {authority}");
        // «Today» of the company, as the API counts it (Business:TimeZone), not of the machine the seeder runs on.
        var zone = TimeZoneInfo.FindSystemTimeZoneById(Environment.GetEnvironmentVariable("Business__TimeZone") is { Length: > 0 } id ? id : BusinessTimeProvider.DefaultTimeZone);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime);
        foreach (var tenant in tenants)
        {
            Console.WriteLine($"Компания {tenant}:");
            await new DemoSeeder(user => LoginAsync(user, tenant), today, Console.Out).RunAsync(CancellationToken.None);
        }

        return 0;
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
