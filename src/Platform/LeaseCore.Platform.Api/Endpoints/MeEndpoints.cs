using LeaseCore.Platform.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>The signed-in administrator of the platform and the roles the admin app shows its actions by.</summary>
[Tags("Me")]
public static class MeEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/me")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static Ok<PlatformUserDto> Get(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var user = http.User;
        var name = string.Join(' ', new[] { user.FindFirst("family_name")?.Value, user.FindFirst("given_name")?.Value }.Where(n => !string.IsNullOrWhiteSpace(n)));
        return TypedResults.Ok(new PlatformUserDto(
            user.FindFirst("sub")?.Value,
            user.Identity?.Name,
            name.Length == 0 ? null : name,
            user.FindFirst("email")?.Value,
            [.. user.FindAll("roles").Select(c => c.Value).Where(PlatformRoles.All.Contains).Order(StringComparer.Ordinal)]));
    }
}
