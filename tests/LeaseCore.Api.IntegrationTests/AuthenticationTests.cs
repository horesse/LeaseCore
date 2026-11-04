using System.Net;
using System.Net.Http.Json;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Day 1 gate: a Keycloak token passes the API (CMN-1).</summary>
public sealed class AuthenticationTests(ApiFixture api)
{
    [Fact]
    public async Task Request_without_token_is_rejected()
    {
        using var client = await api.CreateClientAsync();

        var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Keycloak_token_is_accepted_and_the_permissions_come_from_the_assignments()
    {
        using var client = await api.CreateClientAsync("minsk1.manager");

        var me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        Assert.NotNull(me);
        Assert.Equal("minsk1.manager", me.UserName);
        Assert.False(string.IsNullOrEmpty(me.Subject));
        Assert.True(me.Staff);
        Assert.Contains("contract.prepare", me.Permissions);
        Assert.Contains("party.pii", me.Permissions);
        Assert.DoesNotContain("access.admin", me.Permissions);
        Assert.Null(me.PartyId);
    }

    [Fact]
    public async Task Partner_token_carries_party_id_and_no_pii_permission()
    {
        using var client = await api.CreateClientAsync("agent.partner");

        var me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        Assert.NotNull(me);
        Assert.Equal(1001, me.PartyId);
        Assert.True(me.Partner);
        Assert.False(me.Staff);
        Assert.DoesNotContain("party.pii", me.Permissions);
    }

    [Fact]
    public async Task Health_endpoint_is_anonymous()
    {
        using var client = await api.CreateClientAsync();

        var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed record Me(string? Subject, string? UserName, long? PartyId, bool Staff, bool Partner, string[] Permissions);
}
