using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>The signed-in caller.</summary>
/// <param name="Features">The paid functions of the company's plan: the menu hides a section whose function is off.</param>
/// <param name="ReadOnly">The company is suspended: the web app disables its write buttons.</param>
public sealed record CurrentUser(string? Subject, string? UserName, string? PartyId, string[] Roles, IReadOnlyList<string> Features, bool ReadOnly);

/// <summary>
/// Who the caller is: the web app reads its roles from here. The roles are those OpenFGA says the caller holds (ORG-17):
/// a dismissed employee keeps the roles in Keycloak, but none of them counts any more, and a role held in some units
/// only (ORG-19) is listed as well.
/// </summary>
[Tags("Account")]
public static class AccountEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/me", OperationId = "GetCurrentUser")]
    [Authorize(Policy = Policies.Authenticated)]
    public static Ok<CurrentUser> GetCurrentUser(HttpContext http, CurrentTenant tenant)
    {
        var access = CallerAccess.Of(http);
        var state = tenant.State!;
        return TypedResults.Ok(new CurrentUser(
            http.User.FindFirst("sub")?.Value,
            http.User.Identity?.Name,
            http.User.FindFirst("party_id")?.Value,
            AccessModel.HeldRoles.Where(r => access.Has(r.Value)).Select(r => r.Key).Order(StringComparer.Ordinal).ToArray(),
            state.EnabledFeatures,
            state.ReadOnly));
    }
}
