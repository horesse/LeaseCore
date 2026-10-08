using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>NFR "Безопасность": every endpoint requires an explicit authorization policy.</summary>
public sealed class EndpointPolicyTests(ApiFixture api)
{
    /// <summary>
    /// The only endpoints allowed to be anonymous: the health checks, and the company of the address, which the web app
    /// reads before the sign-in (docs/multitenancy.md).
    /// </summary>
    private static readonly HashSet<string> AnonymousAllowlist = ["/health", "/alive", "/api/tenant"];

    [Fact]
    public void Every_endpoint_requires_a_policy()
    {
        var endpoints = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToList();

        Assert.NotEmpty(endpoints);

        var violations = endpoints
            .Where(e => !AnonymousAllowlist.Contains(e.RoutePattern.RawText ?? string.Empty))
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || !e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => !string.IsNullOrEmpty(a.Policy)))
            .Select(e => e.DisplayName ?? e.RoutePattern.RawText)
            .ToList();

        Assert.True(violations.Count == 0, "Endpoints without a policy: " + string.Join(", ", violations));
    }

    [Fact]
    public void Anonymous_allowlist_matches_the_mapped_anonymous_endpoints()
    {
        var anonymous = api.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText)
            .ToHashSet();

        Assert.Equal(AnonymousAllowlist.Order(), anonymous.Order());
    }
}
