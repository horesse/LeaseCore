using System.Globalization;
using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Domain;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Billing.Ledger;

/// <summary>
/// CMN-4: the account went overdue. Only the step from no debt to a debt is news; a debt that grows or moves its date
/// after a revision is the same one. The deal managers and accountants of the contract's unit and above hear about it.
/// </summary>
internal static class OverdueNotice
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <param name="overdueSinceBefore">The account's <see cref="Account.OverdueSince"/> before the ledger ran.</param>
    public static Notify? For(Account account, DateOnly? overdueSinceBefore, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (overdueSinceBefore is not null || account.OverdueSince is not { } since || account.Overdue <= 0)
        {
            return null;
        }

        return new Notify(
            NotificationKind.Overdue,
            string.Create(CultureInfo.InvariantCulture, $"overdue:{account.ContractId}:{since:yyyy-MM-dd}"),
            $"Просрочка по договору № {account.ContractNumber}",
            string.Create(Ru, $"{account.ClientName}: {account.Overdue:N2} {account.Currency} с {since:dd.MM.yyyy}"),
            $"/contracts/{account.ContractId}?tab=payments",
            [Permissions.ContractConclude, Permissions.PaymentAllocate],
            account.OwnerUnitPath.ToString(),
            null,
            now);
    }

    /// <summary>The same step as an integration event, for the letter to the client.</summary>
    public static AccountWentOverdue? Event(Account account, DateOnly? overdueSinceBefore)
    {
        ArgumentNullException.ThrowIfNull(account);
        return overdueSinceBefore is null && account.OverdueSince is { } since && account.Overdue > 0
            ? new AccountWentOverdue(account.ContractId, since, account.Overdue, account.Currency)
            : null;
    }
}
