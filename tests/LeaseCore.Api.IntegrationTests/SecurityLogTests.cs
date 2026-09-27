using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Every 401 and 403 leaves one line in the security log: who, what and why, never the token.</summary>
public sealed class SecurityLogTests(ApiFixture api)
{
    [Fact]
    public async Task Request_without_token_is_logged_as_anonymous()
    {
        using var client = await api.CreateClientAsync();

        var response = await client.GetAsync("/api/audit", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(api.SecurityLog.Records, r => r.EventId == 1001 && r.Level == LogLevel.Information && Equals(r.Properties["Path"], "/api/audit"));
    }

    [Fact]
    public async Task Forged_token_is_logged_as_invalid_without_the_token()
    {
        using var client = await api.CreateClientAsync();
        var token = await api.GetAccessTokenAsync("minsk1.manager");
        var forged = token[..^4] + (token.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forged);

        var response = await client.GetAsync("/api/notifications", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var line = api.SecurityLog.Records.Last(r => r.EventId == 1003 && Equals(r.Properties["Path"], "/api/notifications"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.DoesNotContain(forged, line.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Access_denied_by_policy_is_logged_with_user_and_policy()
    {
        using var partner = await api.CreateClientAsync("agent.partner");

        var response = await partner.GetAsync("/api/payments", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var line = api.SecurityLog.Records.Last(r => r.EventId == 1004 && Equals(r.Properties["User"], "agent.partner") && Equals(r.Properties["Path"], "/api/payments"));
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.EndsWith("policy Staff", line.Message, StringComparison.Ordinal);
    }
}
