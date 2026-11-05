using System.Security.Claims;
using System.Text.RegularExpressions;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Informing.Endpoints;

/// <summary>
/// The journal of letters: every letter queued, what went to the client and why one did not. Staff read, the unit filter
/// applies (ORG-4); the address is masked without <c>party.pii</c> (ORG-9). <see cref="Policies.InformingWrite"/> resends and
/// releases the batch; the settings live here too.
/// </summary>
[Tags("Informing")]
[RequiresFeature(Features.Informing)]
public static partial class LetterEndpoints
{
    public const int MaxPageSize = 200;

    /// <summary>The key of <see cref="LetterPage.Counts"/> with the letters skipped for want of an e-mail.</summary>
    public const string AwaitingEmailCount = "AwaitingEmail";

    [NonTransactional]
    [WolverineGet("/api/informing/letters")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LetterPage> List(
        InformingDbContext db, LetterStatus? status, long? subscriptionId, long? contractId, InformingEvent? @event, string? q, int? page,
        int? size, bool? awaitingEmail, CancellationToken ct)
    {
        var query = db.Letters.AsNoTracking();
        if (subscriptionId is not null)
        {
            query = query.Where(l => l.SubscriptionId == subscriptionId);
        }

        if (contractId is not null)
        {
            query = query.Where(l => l.ContractId == contractId);
        }

        if (@event is not null)
        {
            query = query.Where(l => l.Event == @event);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = $"%{q.Trim()}%";
            query = query.Where(l => EF.Functions.ILike(l.ContractNumber, pattern) || EF.Functions.ILike(l.ClientName, pattern)
                || (l.Subject != null && EF.Functions.ILike(l.Subject, pattern)));
        }

        var counts = await query.GroupBy(l => l.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var awaiting = await query.CountAsync(l => l.Status == LetterStatus.Skipped && l.AwaitingEmail, ct);
        if (status is not null)
        {
            query = query.Where(l => l.Status == status);
        }

        if (awaitingEmail is true)
        {
            query = query.Where(l => l.Status == LetterStatus.Skipped && l.AwaitingEmail);
        }

        var take = Math.Clamp(size ?? 50, 1, MaxPageSize);
        var skip = Math.Max(0, (page ?? 1) - 1) * take;
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(l => l.SentAt ?? l.SendAt).ThenByDescending(l => l.Id).Skip(skip).Take(take).ToListAsync(ct);
        return new LetterPage(
            [.. rows.Select(l => new LetterRow(
                l.Id, l.Status, l.Event, l.SubscriptionId, l.SubscriptionName, l.ContractId, l.ContractNumber, l.ClientName, l.Recipient, l.Subject, l.Mode,
                l.Repeat, l.EventDate, l.SendAt, l.SentAt, l.Attempts, l.Reason, l.Files.Count, l.CreatedAt, l.AwaitingEmail))],
            total,
            counts.Select(c => (Key: c.Key.ToString(), c.Count)).Append((Key: AwaitingEmailCount, Count: awaiting)).ToDictionary(c => c.Key, c => c.Count));
    }

    [NonTransactional]
    [WolverineGet("/api/informing/letters/{id:long}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LetterDto> Get(long id, InformingDbContext db, CancellationToken ct)
    {
        var l = await FindAsync(db, id, ct);
        return new LetterDto(
            l.Id, l.Status, l.Event, EventCatalog.Describe(l.Event), l.OccurrenceKey, l.SubscriptionId, l.SubscriptionName, l.ContractId, l.ContractNumber,
            l.ClientId, l.ClientName, l.Recipient, l.Subject, l.Body, l.Mode, l.Repeat, l.EventDate, l.SendAt, l.ComposedAt, l.SentAt, l.Attempts,
            l.NextAttemptAt, l.Reason, [.. l.Files.Select((f, i) => new LetterFileDto(i + 1, f.Name, f.Size, f.ContentType))], l.History, l.CreatedAt,
            l.AwaitingEmail);
    }

    [NonTransactional]
    [WolverineGet("/api/informing/letters/{id:long}/files/{index:int}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<FileStreamHttpResult> DownloadFile(
        long id, int index, InformingDbContext db, IFileStorage storage, CancellationToken ct)
    {
        var letter = await FindAsync(db, id, ct);
        var file = index >= 1 && index <= letter.Files.Count ? letter.Files[index - 1] : throw new NotFoundException("Вложение не найдено.");
        return TypedResults.Stream(await storage.OpenAsync(file.StorageKey, ct), file.ContentType, file.Name);
    }

    [WolverinePost("/api/informing/letters/{id:long}/resend")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<(NoContent, SendDueLetters)> Resend(
        long id, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        var letter = await db.Letters.SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Письмо не найдено.");
        letter.Resend(SubscriptionEndpoints.Author(user), clock.GetUtcNow());
        return (TypedResults.NoContent(), new SendDueLetters());
    }

    [WolverinePost("/api/informing/queue/send")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<(SendQueueDto, SendDueLetters)> SendQueue(InformingDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var waiting = await db.Letters.Where(l => l.Status == LetterStatus.Queued && l.SendAt > now && l.NextAttemptAt == null).ToListAsync(ct);
        foreach (var letter in waiting)
        {
            letter.SendNow(now);
        }

        // The letters go once the release commits: the dispatcher works on its own connections and would not see it before.
        return (new SendQueueDto(waiting.Count), new SendDueLetters());
    }

    [NonTransactional]
    [WolverineGet("/api/informing/settings")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<SettingsDto> GetSettings(
        InformingDbContext db, IMailSender mail, TimeProvider clock, CancellationToken ct) =>
        ToDto(await LetterReader.SettingsAsync(db, clock, ct), mail);

    [WolverinePut("/api/informing/settings")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<SettingsDto> SaveSettings(
        SettingsRequest request, InformingDbContext db, IMailSender mail, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        Check(request);
        var now = clock.GetUtcNow();
        var settings = await db.Settings.SingleOrDefaultAsync(s => s.Id == InformingSettings.SingletonId, ct);
        if (settings is null)
        {
            settings = InformingSettings.Default(now);
            db.Settings.Add(settings);
        }

        settings.Update(
            new InformingSettingsDraft(
                request.BatchTimes, request.TimeZone, request.SkipDaysOff, request.SenderName, request.SenderAddress, request.ReplyTo,
                request.MaxAttempts, request.RetryMinutes, request.MaxAttachmentsMb, request.RetentionMonths, request.AwaitEmailDays),
            SubscriptionEndpoints.Author(user),
            now);
        await db.SaveChangesAsync(ct);
        return ToDto(settings, mail);
    }

    [WolverinePost("/api/informing/settings/smtp-check")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<SmtpCheckDto> CheckSmtp(IMailSender mail, CancellationToken ct)
    {
        try
        {
            await mail.CheckAsync(ct);
            return new SmtpCheckDto(true, Server(mail), "Подключение установлено, сервер принимает письма.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new SmtpCheckDto(false, Server(mail), e.Message);
        }
    }

    private static async Task<Letter> FindAsync(InformingDbContext db, long id, CancellationToken ct) =>
        await db.Letters.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Письмо не найдено.");

    private static SettingsDto ToDto(InformingSettings s, IMailSender mail) => new(
        s.BatchTimes, s.TimeZone, s.SkipDaysOff, s.SenderName, s.SenderAddress, s.ReplyTo, s.MaxAttempts, s.RetryMinutes, s.MaxAttachmentsMb,
        s.RetentionMonths, s.AwaitEmailDays, Server(mail), s.UpdatedAt, s.UpdatedByName);

    /// <summary>The server without a password someone may have put into the address.</summary>
    private static string? Server(IMailSender mail) => mail.Server is { } server ? Credentials().Replace(server, "//") : null;

    private static void Check(SettingsRequest r)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (r.BatchTimes is null || r.BatchTimes.Count == 0 || r.BatchTimes.Count > 12)
        {
            errors["batchTimes"] = ["Укажите от 1 до 12 времён пакетной рассылки."];
        }
        else if (r.BatchTimes.Any(t => !TimeOnly.TryParseExact(t?.Trim(), "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
        {
            errors["batchTimes"] = ["Время пишется как 12:00."];
        }

        if (string.IsNullOrWhiteSpace(r.TimeZone) || !TimeZoneInfo.TryFindSystemTimeZoneById(r.TimeZone.Trim(), out _))
        {
            errors["timeZone"] = ["Такого часового пояса нет."];
        }

        if (string.IsNullOrWhiteSpace(r.SenderName) || r.SenderName.Trim().Length > 200)
        {
            errors["senderName"] = ["Укажите имя отправителя, до 200 символов."];
        }

        if (!MimeKit.MailboxAddress.TryParse(r.SenderAddress?.Trim(), out _) || !(r.SenderAddress?.Contains('@', StringComparison.Ordinal) ?? false))
        {
            errors["senderAddress"] = ["Укажите адрес отправителя."];
        }

        if (!string.IsNullOrWhiteSpace(r.ReplyTo) && (!MimeKit.MailboxAddress.TryParse(r.ReplyTo.Trim(), out _) || !r.ReplyTo.Contains('@', StringComparison.Ordinal)))
        {
            errors["replyTo"] = ["Адрес для ответов указан неверно."];
        }

        if (r.MaxAttempts is < 1 or > 10)
        {
            errors["maxAttempts"] = ["От 1 до 10 попыток."];
        }

        if (r.RetryMinutes is < 1 or > 1440)
        {
            errors["retryMinutes"] = ["От 1 до 1440 минут."];
        }

        if (r.MaxAttachmentsMb is < 1 or > 25)
        {
            errors["maxAttachmentsMb"] = ["От 1 до 25 МБ."];
        }

        if (r.RetentionMonths is < 1 or > 120)
        {
            errors["retentionMonths"] = ["От 1 до 120 месяцев."];
        }

        if (r.AwaitEmailDays is < 0 or > 90)
        {
            errors["awaitEmailDays"] = ["От 0 до 90 дней."];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Проверьте настройки.", errors);
        }
    }

    [GeneratedRegex(@"//[^/@]*@")]
    private static partial Regex Credentials();
}
