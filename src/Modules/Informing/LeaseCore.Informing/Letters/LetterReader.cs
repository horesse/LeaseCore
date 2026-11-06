using System.Globalization;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Persistence;
using LeaseCore.Parties.Contracts;
using LeaseCore.Reference.Contracts;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Informing.Letters;

/// <summary>What a letter needs from the other modules, read at once; <see cref="Problem"/> says why it cannot go.</summary>
public sealed record LetterRead(LetterSource? Source, IReadOnlyList<string> Emails, string? Problem);

/// <summary>Reads the contract, its account, the charge and the client's addresses through the mediator (system queries).</summary>
internal static class LetterReader
{
    public static async Task<LetterRead> ReadAsync(
        IMessageBus bus, long contractId, IReadOnlyDictionary<string, string> data, DateOnly today, CancellationToken ct)
    {
        var contract = (await bus.InvokeAsync<InformingContracts>(new GetInformingContracts([contractId]), ct)).Contracts.SingleOrDefault();
        if (contract is null)
        {
            return new LetterRead(null, [], "договор не найден");
        }

        ScheduledCharge? charge = null;
        if (data.TryGetValue(OccurrenceData.ChargeId, out var chargeText) && long.TryParse(chargeText, CultureInfo.InvariantCulture, out var chargeId))
        {
            charge = (await bus.InvokeAsync<ScheduledCharges>(new GetChargeStates([chargeId]), ct)).Charges.SingleOrDefault();
            if (charge is null || charge.Cancelled)
            {
                return new LetterRead(null, [], "платёж отменён новой редакцией графика");
            }
        }

        var account = (await bus.InvokeAsync<AccountSummaries>(new GetAccountSummaries([contractId]), ct)).Accounts.SingleOrDefault();
        var client = (await bus.InvokeAsync<ClientContacts>(new GetClientContacts([contract.ClientId]), ct)).Clients.SingleOrDefault();
        return new LetterRead(
            new LetterSource(contract, account, charge, client?.ContactName, data, today),
            client?.Emails ?? [],
            null);
    }

    /// <summary>The settings as saved, or the defaults until an administrator saves them.</summary>
    public static async Task<InformingSettings> SettingsAsync(InformingDbContext db, TimeProvider clock, CancellationToken ct) =>
        await db.Settings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == InformingSettings.SingletonId, ct) ?? InformingSettings.Default(clock.GetUtcNow());

    /// <summary>REF-5: is the day working, by the production calendar between the two dates (outside it, by the week).</summary>
    public static async Task<Func<DateOnly, bool>> CalendarAsync(IMessageBus bus, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var calendar = await bus.InvokeAsync<WorkingCalendarDto>(new GetWorkingCalendar(from, to), ct);
        var holidays = calendar.Holidays.ToHashSet();
        var working = calendar.WorkingWeekends.ToHashSet();
        return day => SendCalendar.IsWorkingDay(day, holidays, working);
    }

    /// <summary>Today in the zone of the settings.</summary>
    public static DateOnly Today(DateTimeOffset now, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

    /// <summary>When a letter queued now goes: at once, or with the next batch.</summary>
    public static async Task<DateTimeOffset> SendAtAsync(
        IMessageBus bus, InformingSettings settings, DeliveryMode mode, DateTimeOffset notBefore, CancellationToken ct)
    {
        if (mode == DeliveryMode.Urgent)
        {
            return settings.QuietFrom is { } from && settings.QuietTo is { } to
                ? SendCalendar.AfterQuietHours(notBefore, SendCalendar.Times([from])[0], SendCalendar.Times([to])[0], SendCalendar.Zone(settings.TimeZone))
                : notBefore;
        }

        var zone = SendCalendar.Zone(settings.TimeZone);
        var isWorking = settings.SkipDaysOff
            ? await CalendarAsync(bus, Today(notBefore, zone), Today(notBefore, zone).AddDays(30), ct)
            : _ => true;
        return SendCalendar.NextBatch(notBefore, SendCalendar.Times(settings.BatchTimes), zone, settings.SkipDaysOff, isWorking);
    }
}
