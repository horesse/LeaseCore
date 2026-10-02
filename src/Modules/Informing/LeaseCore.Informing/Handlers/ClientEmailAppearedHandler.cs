using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Informing.Handlers;

/// <summary>
/// The client got an e-mail: the letters skipped for want of one go now, if their send date is no older than
/// <see cref="InformingSettings.AwaitEmailDays"/>. Older ones wait for a person in the journal: their text may be out of
/// date. The condition is checked again when they go, so a reminder of a payment made since is skipped.
/// </summary>
[SystemHandler("The event comes with no caller: the client's letters are requeued whatever unit owns the contract.")]
public sealed class ClientEmailAppearedHandler(ILogger<ClientEmailAppearedHandler> logger)
{
    public async Task<OutgoingMessages> Handle(ClientEmailAppeared message, InformingDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        if (settings.AwaitEmailDays == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        var since = now.AddDays(-settings.AwaitEmailDays);
        var letters = await db.Letters.IgnoreQueryFilters()
            .Where(l => l.ClientId == message.ClientId && l.Status == LetterStatus.Skipped && l.AwaitingEmail && l.SendAt >= since)
            .ToListAsync(ct);
        if (letters.Count == 0)
        {
            return [];
        }

        foreach (var letter in letters)
        {
            letter.EmailAppeared(now);
        }

        await db.SaveChangesAsync(ct);
        InformingLog.Requeued(logger, letters.Count, message.ClientId);
        return [new SendDueLetters()];
    }
}
