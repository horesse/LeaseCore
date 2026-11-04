using System.Globalization;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Parties.Handlers;

/// <summary>The job (design P5, «Предупредим менеджера за 30 дней»): powers of attorney that expire soon.</summary>
public sealed record RemindPowersOfAttorney;

/// <summary>
/// Tells the deal managers of the organization's unit that a power of attorney of its employee expires in 30 days and
/// again in 7. The key of a notification is the day it is about, so a repeated run notifies nobody twice.
/// </summary>
[SystemHandler("A job of the whole company: it reads the organizations of every unit and notifies each unit about its own.")]
public static class RemindPowersOfAttorneyHandler
{
    public static readonly int[] DaysBefore = [30, 7];

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    public static async Task<OutgoingMessages> HandleAsync(
        RemindPowersOfAttorney message, PartiesDbContext db, TimeProvider clock, ILogger<RemindPowersOfAttorney> logger, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        // A small table and a jsonb power of attorney: the dates are compared in memory.
        var employees = await db.OrgEmployees.AsNoTracking().Where(e => e.Authority == SigningAuthority.PowerOfAttorney).ToListAsync(ct);
        var due = employees
            .Where(e => e.PowerOfAttorney is { } poa && (e.LeftOn is null || e.LeftOn >= today)
                && DaysBefore.Contains(poa.ValidUntil.DayNumber - today.DayNumber))
            .ToList();
        if (due.Count == 0)
        {
            return [];
        }

        var ids = due.SelectMany(e => new[] { e.OrganizationId, e.PersonId }).Distinct().ToList();
        var parties = await db.Parties.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var now = clock.GetUtcNow();
        OutgoingMessages messages = [];
        foreach (var employee in due)
        {
            var organization = parties[employee.OrganizationId];
            var person = parties[employee.PersonId];
            var poa = employee.PowerOfAttorney!;
            messages.Add(new Notify(
                NotificationKind.PowerOfAttorneyExpiring,
                string.Create(CultureInfo.InvariantCulture, $"poa:{employee.Id}:{poa.ValidUntil:yyyy-MM-dd}:{poa.ValidUntil.DayNumber - today.DayNumber}"),
                $"Доверенность истекает {poa.ValidUntil.ToString("dd.MM.yyyy", Ru)}",
                $"{person.DisplayName}, {organization.DisplayName}: после этой даты не сможет подписывать.",
                $"/parties/{organization.Id}/employees/{employee.Id}",
                [Permissions.PartyWrite],
                organization.OwnerUnitPath.ToString(),
                null,
                now));
        }

        PartiesLog.PowersOfAttorneyNotified(logger, messages.Count);
        return messages;
    }
}
