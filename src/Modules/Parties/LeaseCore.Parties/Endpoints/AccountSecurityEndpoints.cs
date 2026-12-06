using LeaseCore.Parties.Accounts;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

public sealed record AccountSecurity(bool Federated, bool TwoFactor, bool TwoFactorRequired);

[Tags("Account")]
public static class AccountSecurityEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/account/security")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<Results<Ok<AccountSecurity>, NotFound>> Get(HttpContext http, IAccountDirectory directory, CancellationToken ct)
    {
        if (http.User.FindFirst("sub")?.Value is not { } subject || await directory.FindAsync(subject, ct) is not { } account)
        {
            return TypedResults.NotFound();
        }

        var credentials = await directory.CredentialsAsync(subject, ct);
        return TypedResults.Ok(new AccountSecurity(account.Federated, credentials.TwoFactor, account.TwoFactorRequired));
    }
}
