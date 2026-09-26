using System.Net;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Keycloak serves the LeaseCore login theme (src/LeaseCore.KeycloakTheme) for the realm (вне ТЗ).</summary>
public sealed class LoginThemeTests(ApiFixture api)
{
    [Fact]
    public async Task Login_page_is_rendered_by_the_leasecore_theme()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        // The client requires PKCE; the challenge is the RFC 7636 example, the flow never reaches the token step.
        var url = $"{api.Authority}/protocol/openid-connect/auth" +
                  "?client_id=leasecore-web&response_type=code&scope=openid" +
                  "&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256" +
                  $"&redirect_uri={Uri.EscapeDataString("http://localhost:5173/")}";

        using var response = await http.GetAsync(url, TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/login/leasecore/", html);
        Assert.Contains("kcContext.pageId = \"login.ftl\"", html);
    }
}
