using System.Net;
using System.Net.Http.Json;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>The API serves the built SPA and its runtime configuration; the app shell reads the signed-in employee (CMN-1).</summary>
public sealed class WebAppTests(ApiFixture api)
{
    [Fact]
    public async Task Client_routes_fall_back_to_the_spa_and_api_routes_do_not()
    {
        using var client = await api.CreateClientAsync();
        using var signedIn = await api.CreateClientAsync("hq.admin");

        using var page = await client.GetAsync("/catalog/products/42", TestContext.Current.CancellationToken);
        using var unknownApi = await signedIn.GetAsync("/api/no-such-endpoint", TestContext.Current.CancellationToken);
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("<div id=\"root\">", html);
        Assert.Equal(HttpStatusCode.NotFound, unknownApi.StatusCode);
    }

    [Fact]
    public async Task Runtime_config_points_the_spa_at_the_api_authority()
    {
        using var client = await api.CreateClientAsync();

        var config = await client.GetFromJsonAsync<WebConfig>("/config.json", TestContext.Current.CancellationToken);

        Assert.NotNull(config);
        Assert.Equal(api.Authority, config.Authority);
        Assert.Equal("leasecore-web", config.ClientId);
        Assert.Matches(@"^\d+\.\d+\.\d+(-dev)?$", config.Version);
        using var privacy = await client.GetAsync("/privacy.html", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, privacy.StatusCode);
        Assert.Contains("Политика обработки персональных данных", await privacy.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Employee_card_of_the_signed_in_user()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        using var partner = await api.CreateClientAsync("agent.partner");

        var card = await admin.GetJson<EmployeeCard>("/api/employees/me");
        using var none = await partner.GetAsync("/api/employees/me", TestContext.Current.CancellationToken);

        Assert.Equal("000001", card.PersonnelNumber);
        Assert.StartsWith("Администраторов ", card.FullName);
        Assert.Matches(@"^Администраторов \p{Lu}\.( \p{Lu}\.)?$", card.ShortName);
        Assert.Equal("Головной офис", card.UnitName);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    private sealed record WebConfig(string Authority, string ClientId, string Version);

    private sealed record EmployeeCard(string PersonnelNumber, string FullName, string ShortName, string Position, string UnitName);
}
