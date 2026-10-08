using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Informing.Handlers;

/// <summary>
/// An event happened to a contract: a letter is queued for every enabled subscription to it that covers the contract's
/// product, once per subscription and occurrence (a unique key, so a repeated event writes nothing). What the letter
/// says and whether its condition holds is decided when it goes (<see cref="LetterDispatcher"/>).
/// </summary>
[SystemHandler("Events come with no caller: letters are queued for every contract, whatever unit owns it.")]
public sealed class LetterOccurrenceHandler(ILogger<LetterOccurrenceHandler> logger)
{
    public async Task<OutgoingMessages> Handle(
        LetterOccurrence message, InformingDbContext db, IMessageContext bus, TenantCatalog tenants, TimeProvider clock, CancellationToken ct)
    {
        var messages = new OutgoingMessages();

        // A company without informing in its plan, or one that is suspended or closed, writes to no client.
        if (!tenants.Allows(bus.TenantId, Features.Informing))
        {
            return messages;
        }

        var subscriptions = await db.Subscriptions.AsNoTracking().Where(s => s.Event == message.Event && s.Enabled).ToListAsync(ct);
        if (subscriptions.Count == 0)
        {
            return messages;
        }

        if (message.Event == InformingEvent.RevisionSigned
            && long.TryParse(message.Data.GetValueOrDefault(OccurrenceData.RevisionId), CultureInfo.InvariantCulture, out var revisionId)
            && (await bus.InvokeAsync<RevisionForBilling>(new GetRevisionForBilling(message.ContractId, revisionId), ct)).RevisionNumber <= 1)
        {
            // The first revision is the contract itself: «Договор заключён» is about it.
            return messages;
        }

        var contract = (await bus.InvokeAsync<InformingContracts>(new GetInformingContracts([message.ContractId]), ct)).Contracts.SingleOrDefault();
        if (contract is null)
        {
            return messages;
        }

        var ids = subscriptions.Where(s => s.CoversProduct(contract.ProductId)).Select(s => s.Id).ToList();
        var existing = await db.Letters.IgnoreQueryFilters()
            .Where(l => ids.Contains(l.SubscriptionId) && l.OccurrenceKey == message.Key && l.Repeat == 0)
            .Select(l => l.SubscriptionId)
            .ToListAsync(ct);
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var zone = SendCalendar.Zone(settings.TimeZone);
        var now = clock.GetUtcNow();
        var eventDate = message.EventDate == default ? LetterReader.Today(now, zone) : message.EventDate;
        var queued = 0;
        var urgent = false;
        foreach (var subscription in subscriptions.Where(s => ids.Contains(s.Id) && !existing.Contains(s.Id)))
        {
            var sendAt = await LetterReader.SendAtAsync(bus, settings, subscription.Mode, now, ct);
            db.Letters.Add(Letter.Queue(subscription, message.Key, 0, Of(contract), eventDate, message.Data, sendAt, zone, now));
            queued++;
            urgent |= subscription.Mode == DeliveryMode.Urgent;
        }

        if (queued > 0)
        {
            await db.SaveChangesAsync(ct);
            InformingLog.Queued(logger, queued, message.Event.ToString(), message.Key, message.ContractId);
        }

        if (urgent)
        {
            messages.Add(new SendDueLetters());
        }

        return messages;
    }

    internal static LetterContract Of(InformingContract contract) =>
        new(contract.Id, contract.Number, contract.ClientId, contract.ClientName, contract.ProductId, contract.OwnerUnitPath);
}

/// <summary>An urgent letter was queued: send what is due now instead of waiting for the job's next tick.</summary>
public static class SendDueLettersHandler
{
    public static Task Handle(SendDueLetters message, LetterDispatcher dispatcher, IMessageContext context, TenantCatalog tenants, CancellationToken ct) =>
        tenants.Allows(context.TenantId, Features.Informing) ? dispatcher.DispatchAsync(ct) : Task.CompletedTask;
}
