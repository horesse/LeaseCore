using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>The signed-in caller.</summary>
/// <param name="PartyId">ORG-8: the partner a partner's account is linked to.</param>
/// <param name="Staff">An employee who works in the company now.</param>
/// <param name="Partner">An external partner's account (ORG-8).</param>
/// <param name="Permissions">The permissions held in some unit or in the whole company (<c>Permissions</c> codes).</param>
/// <param name="Features">The paid functions of the company's plan: the menu hides a section whose function is off.</param>
/// <param name="ReadOnly">The company is suspended: the web app disables its write buttons.</param>
public sealed record CurrentUser(
    string? Subject, string? UserName, long? PartyId, bool Staff, bool Partner, IReadOnlyList<string> Permissions, IReadOnlyList<string> Features, bool ReadOnly);

/// <summary>
/// Who the caller is: the web app builds its menu and the buttons that create records from here. The permissions are
/// those OpenFGA says the caller holds (ORG-17): a dismissed employee holds none, whatever was not closed, and a
/// permission held in some units only (ORG-19) is listed as well.
/// </summary>
[Tags("Account")]
public static class AccountEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/me", OperationId = "GetCurrentUser")]
    [Authorize(Policy = Policies.Authenticated)]
    public static Ok<CurrentUser> GetCurrentUser(HttpContext http, CurrentTenant tenant, UnitScope scope)
    {
        var access = CallerAccess.Of(http);
        var state = tenant.State!;
        var staff = access.Has(AccessModel.AccountRelations.Staff);
        return TypedResults.Ok(new CurrentUser(
            http.User.FindFirst("sub")?.Value,
            http.User.Identity?.Name,
            scope.PartnerId,
            staff,
            !staff && access.Has(AccessModel.AccountRelations.Partner),
            access.Permissions,
            state.EnabledFeatures,
            state.ReadOnly));
    }
}
