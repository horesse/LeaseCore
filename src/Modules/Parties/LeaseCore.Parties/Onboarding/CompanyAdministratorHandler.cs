using LeaseCore.Parties.Accounts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Parties.Onboarding;

/// <summary>
/// The first administrator of a company the platform prepares (docs/platform.md): a Keycloak account with the realm role
/// <c>reference-admin</c> in the company's organization, Keycloak's letter to set a password, and a pending card the
/// administrator completes at the first sign-in (<see cref="OnboardingEndpoints"/>). An account that exists already (the
/// same person administers another company) is only added to the organization. Doing it again changes nothing.
/// </summary>
[SystemHandler("The platform prepares a company: there is no caller, and the new administrator has no unit to filter by yet.")]
public static class CompanyAdministratorHandler
{
    /// <summary>How long the link of the invitation works.</summary>
    public static readonly TimeSpan InvitationLifespan = TimeSpan.FromDays(7);

    public static async Task Handle(
        PrepareCompanyAdministrator command, PartiesDbContext db, IAccountDirectory accounts, TimeProvider clock,
        ILogger<PendingAdministrator> logger, CancellationToken ct)
    {
        var email = command.Email.Trim();
        var account = await accounts.FindByLoginAsync(email, ct);
        if (account is not null
            && (await db.PendingAdministrators.AnyAsync(a => a.AccountSubject == account.Subject, ct)
                || await db.Employees.IgnoreQueryFilters().AnyAsync(e => e.AccountSubject == account.Subject, ct)))
        {
            return;
        }

        if (account is null)
        {
            var created = await accounts.CreateAsync(new NewAccount(email, email, command.FirstName, command.LastName, [Roles.ReferenceAdmin]), ct);
            account = created.Account;
            await accounts.InviteAsync(account.Subject, InvitationLifespan, ct);
        }
        else
        {
            await accounts.JoinCompanyAsync(account.Subject, ct);
        }

        db.PendingAdministrators.Add(PendingAdministrator.Invite(
            account.Subject, email, command.LastName, command.FirstName, command.MiddleName, command.PersonnelNumber, clock.GetUtcNow()));
        PartiesLog.AdministratorInvited(logger, account.Subject);
    }
}
