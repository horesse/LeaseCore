using LeaseCore.Infrastructure.Authorization;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

public sealed record CurrentUser(string? Subject, string? UserName, string? PartyId, string[] Roles);

/// <summary>
/// Who the caller is: the web app reads its roles from here. The roles are those of the token that OpenFGA lets count
/// (ORG-17): a dismissed employee keeps the roles in Keycloak, but none of them counts any more.
/// </summary>
[Tags("Account")]
public static class AccountEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/me", OperationId = "GetCurrentUser")]
    [Authorize(Policy = Policies.Authenticated)]
    public static Ok<CurrentUser> GetCurrentUser(HttpContext http)
    {
        var access = CallerAccess.Of(http);
        return TypedResults.Ok(new CurrentUser(
            http.User.FindFirst("sub")?.Value,
            http.User.Identity?.Name,
            http.User.FindFirst("party_id")?.Value,
            http.User.FindAll("roles").Select(c => c.Value)
                .Where(r => AccessModel.RoleRelations.TryGetValue(r, out var relation) && access.Has(relation))
                .Distinct().Order(StringComparer.Ordinal).ToArray()));
    }
}
