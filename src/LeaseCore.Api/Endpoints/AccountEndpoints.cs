using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

public sealed record CurrentUser(string? Subject, string? UserName, string? PartyId, string[] Roles);

/// <summary>Who the caller is, as the token says: the web app reads its roles from here.</summary>
[Tags("Account")]
public static class AccountEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/me", OperationId = "GetCurrentUser")]
    [Authorize(Policy = Policies.Authenticated)]
    public static Ok<CurrentUser> GetCurrentUser(HttpContext http) => TypedResults.Ok(new CurrentUser(
        http.User.FindFirst("sub")?.Value,
        http.User.Identity?.Name,
        http.User.FindFirst("party_id")?.Value,
        http.User.FindAll("roles").Select(c => c.Value).Order().ToArray()));
}
