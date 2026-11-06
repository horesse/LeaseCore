using System.Security.Claims;
using System.Text.RegularExpressions;
using LeaseCore.Documents;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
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

    private static readonly XlsxExport<LetterRow> Export = new XlsxExport<LetterRow>()
        .Column("Когда", r => r.SentAt ?? r.SendAt, XlsxFormat.DateTime, 17)
        .Column("Статус", r => r.Status, s => s switch
        {
            LetterStatus.Queued => "В очереди",
            LetterStatus.Sent => "Доставлено",
            LetterStatus.Failed => "Не доставлено",
            _ => "Отменено",
        }, width: 14)
        .Column("Клиент", r => r.ClientName, width: 32)
        .Column("Тема", r => r.Subject, width: 44)
        .Column("Подписка", r => r.SubscriptionName, width: 28)
        .Column("Договор", r => r.ContractNumber, width: 20)
        .Column("Причина", r => r.Reason, width: 40);

    [NonTransactional]
    [WolverineGet("/api/informing/letters")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LetterPage> List(
        InformingDbContext db, TimeProvider clock, LetterStatus? status, long? subscriptionId, long? contractId, InformingEvent? @event, string? q, int? page,
        int? size, bool? awaitingEmail, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = await FilterAsync(db, clock, subscriptionId, contractId, @event, q, from, to, ct);
        var counts = await query.GroupBy(l => l.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var awaiting = await query.CountAsync(l => l.Status == LetterStatus.Skipped && l.AwaitingEmail, ct);
        query = ByStatus(query, status, awaitingEmail);
        var take = Math.Clamp(size ?? 50, 1, MaxPageSize);
        var skip = Math.Max(0, (page ?? 1) - 1) * take;
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(l => l.SentAt ?? l.SendAt).ThenByDescending(l => l.Id).Skip(skip).Take(take).ToListAsync(ct);
        return new LetterPage(
            [.. rows.Select(Row)],
            total,
            counts.Select(c => (Key: c.Key.ToString(), c.Count)).Append((Key: AwaitingEmailCount, Count: awaiting)).ToDictionary(c => c.Key, c => c.Count));
    }

    /// <summary>Design I5, «Экспорт в Excel»: the letters of the journal's filters, without the addresses (ORG-9).</summary>
    [NonTransactional]
    [WolverineGet("/api/informing/letters/export")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IResult> ExportLetters(
        InformingDbContext db, TimeProvider clock, HttpContext http, LetterStatus? status, long? subscriptionId, InformingEvent? @event, string? q,
        bool? awaitingEmail, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var query = ByStatus(await FilterAsync(db, clock, subscriptionId, null, @event, q, from, to, ct), status, awaitingEmail);
        var rows = await query.OrderByDescending(l => l.SentAt ?? l.SendAt).ThenByDescending(l => l.Id).Take(XlsxExport<LetterRow>.MaxRows).ToListAsync(ct);
        return Export.File(http, "Журнал писем", rows.Select(Row), DateOnly.FromDateTime(clock.GetLocalNow().Date));
    }

    /// <summary>
    /// Design I0, «Обзор»: the letters of the last <paramref name="days"/> days (7, 30 or 90) by day and by subscription,
    /// the previous period for the change, the batches ahead with what waits for them and the letters that did not go.
    /// </summary>
    [NonTransactional]
    [WolverineGet("/api/informing/overview")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<OverviewDto> Overview(InformingDbContext db, IMessageBus bus, TimeProvider clock, int? days, CancellationToken ct)
    {
        var period = days is 7 or 90 ? days.Value : 30;
        var now = clock.GetUtcNow();
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var zone = SendCalendar.Zone(settings.TimeZone);
        var today = LetterReader.Today(now, zone);
        var first = today.AddDays(1 - period);
        var start = Start(first, zone);
        var previous = Start(first.AddDays(-period), zone);

        var done = await db.Letters.AsNoTracking()
            .Where(l => l.SentAt != null ? l.SentAt >= previous : l.Status != LetterStatus.Queued && l.SendAt >= previous)
            .Select(l => new { l.Status, At = l.SentAt ?? l.SendAt, l.SubscriptionId })
            .ToListAsync(ct);
        var current = done.Where(l => l.At >= start).ToList();
        var byDay = current.Where(l => l.Status is LetterStatus.Sent or LetterStatus.Failed)
            .GroupBy(l => LetterReader.Today(l.At, zone))
            .ToDictionary(g => g.Key, g => (Sent: g.Count(l => l.Status == LetterStatus.Sent), Failed: g.Count(l => l.Status == LetterStatus.Failed)));
        var series = Enumerable.Range(0, period).Select(i => first.AddDays(i))
            .Select(d => new OverviewDay(d, byDay.GetValueOrDefault(d).Sent, byDay.GetValueOrDefault(d).Failed)).ToList();

        var queued = await db.Letters.AsNoTracking().Where(l => l.Status == LetterStatus.Queued)
            .Select(l => new { At = l.NextAttemptAt ?? l.SendAt, l.Mode }).ToListAsync(ct);
        var upcoming = queued.GroupBy(l => l.At < now ? now : l.At)
            .OrderBy(g => g.Key).Take(4)
            .Select(g => new OverviewBatch(g.Key, g.Count(), g.All(l => l.Mode == DeliveryMode.Batch))).ToList();

        var failed = await db.Letters.AsNoTracking().Where(l => l.Status == LetterStatus.Failed || (l.Status == LetterStatus.Skipped && l.AwaitingEmail))
            .OrderByDescending(l => l.SentAt ?? l.SendAt).Take(5).ToListAsync(ct);
        var names = await db.Subscriptions.AsNoTracking().Select(s => new { s.Id, s.Name, s.Enabled }).ToListAsync(ct);
        var bySubscription = current.Where(l => l.Status is LetterStatus.Sent or LetterStatus.Failed).GroupBy(l => l.SubscriptionId)
            .ToDictionary(g => g.Key, g => (Sent: g.Count(l => l.Status == LetterStatus.Sent), Total: g.Count()));
        var subscriptions = names.Where(n => bySubscription.ContainsKey(n.Id))
            .Select(n => new OverviewSubscription(n.Id, n.Name, bySubscription[n.Id].Total, bySubscription[n.Id].Sent))
            .OrderByDescending(s => s.Letters).Take(6).ToList();

        var sent = current.Count(l => l.Status == LetterStatus.Sent);
        var failures = current.Count(l => l.Status == LetterStatus.Failed);
        return new OverviewDto(
            period,
            sent + failures,
            done.Count(l => l.At < start && l.Status is LetterStatus.Sent or LetterStatus.Failed),
            sent,
            current.Count(l => l.Status == LetterStatus.Skipped),
            queued.Count,
            await LetterReader.SendAtAsync(bus, settings, DeliveryMode.Batch, now, ct),
            await db.Letters.CountAsync(l => l.Status == LetterStatus.Failed, ct),
            series,
            upcoming,
            [.. failed.Select(Row)],
            subscriptions,
            names.Count,
            names.Count(n => n.Enabled));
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
        ToDto(await LetterReader.SettingsAsync(db, clock, ct), mail, await LastSentAsync(db, ct));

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
                request.MaxAttempts, request.RetryMinutes, request.MaxAttachmentsMb, request.RetentionMonths, request.AwaitEmailDays,
                request.Signature, request.QuietFrom, request.QuietTo),
            SubscriptionEndpoints.Author(user),
            now);
        await db.SaveChangesAsync(ct);
        return ToDto(settings, mail, await LastSentAsync(db, ct));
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

    /// <summary>Design I7 «Отправить тестовое письмо»: a letter from the saved sender with the signature, to the caller's own address.</summary>
    [WolverinePost("/api/informing/settings/test")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> SendTest(InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, IMailSender mail, CancellationToken ct)
    {
        var email = user.FindFirst("email")?.Value;
        if (email is null || !MimeKit.MailboxAddress.TryParse(email, out _))
        {
            throw new DomainException("У вашей учётной записи нет адреса электронной почты.");
        }

        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        const string body = "Это тестовое письмо из настроек информирования. Так клиенты видят отправителя, адрес для ответа и подпись.";
        try
        {
            await mail.SendAsync(LetterDispatcher.Message(settings, email, "[Тест] Проверка настроек информирования", body, []), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new DomainException($"Почтовый сервер не принял письмо: {e.Message}");
        }

        return TypedResults.NoContent();
    }

    private static async Task<IQueryable<Letter>> FilterAsync(
        InformingDbContext db, TimeProvider clock, long? subscriptionId, long? contractId, InformingEvent? @event, string? q, DateOnly? from, DateOnly? to,
        CancellationToken ct)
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

        if (from is not null || to is not null)
        {
            var zone = SendCalendar.Zone((await LetterReader.SettingsAsync(db, clock, ct)).TimeZone);
            if (from is { } f)
            {
                var start = Start(f, zone);
                query = query.Where(l => (l.SentAt ?? l.SendAt) >= start);
            }

            if (to is { } t)
            {
                var end = Start(t.AddDays(1), zone);
                query = query.Where(l => (l.SentAt ?? l.SendAt) < end);
            }
        }

        return query;
    }

    private static IQueryable<Letter> ByStatus(IQueryable<Letter> query, LetterStatus? status, bool? awaitingEmail)
    {
        if (status is not null)
        {
            query = query.Where(l => l.Status == status);
        }

        return awaitingEmail is true ? query.Where(l => l.Status == LetterStatus.Skipped && l.AwaitingEmail) : query;
    }

    private static LetterRow Row(Letter l) => new(
        l.Id, l.Status, l.Event, l.SubscriptionId, l.SubscriptionName, l.ContractId, l.ContractNumber, l.ClientName, l.Recipient, l.Subject, l.Mode,
        l.Repeat, l.EventDate, l.SendAt, l.SentAt, l.Attempts, l.Reason, l.Files.Count, l.CreatedAt, l.AwaitingEmail);

    /// <summary>The first moment of <paramref name="day"/> in <paramref name="zone"/>, in UTC.</summary>
    private static DateTimeOffset Start(DateOnly day, TimeZoneInfo zone)
    {
        var wall = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall)).ToUniversalTime();
    }

    private static async Task<Letter> FindAsync(InformingDbContext db, long id, CancellationToken ct) =>
        await db.Letters.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Письмо не найдено.");

    private static SettingsDto ToDto(InformingSettings s, IMailSender mail, DateTimeOffset? lastSentAt) => new(
        s.BatchTimes, s.TimeZone, s.SkipDaysOff, s.SenderName, s.SenderAddress, s.ReplyTo, s.MaxAttempts, s.RetryMinutes, s.MaxAttachmentsMb,
        s.RetentionMonths, s.AwaitEmailDays, Server(mail), s.UpdatedAt, s.UpdatedByName, s.Signature, s.QuietFrom, s.QuietTo, lastSentAt);

    private static Task<DateTimeOffset?> LastSentAsync(InformingDbContext db, CancellationToken ct) =>
        db.Letters.Where(l => l.Status == LetterStatus.Sent).MaxAsync(l => l.SentAt, ct);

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

        if (r.Signature?.Trim().Length > InformingSettings.SignatureMaxLength)
        {
            errors["signature"] = [$"Подпись не длиннее {InformingSettings.SignatureMaxLength} символов."];
        }

        var quiet = new[] { r.QuietFrom, r.QuietTo }.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        if (quiet.Count == 1)
        {
            errors["quietFrom"] = ["Укажите начало и конец тихих часов."];
        }
        else if (quiet.Any(t => !TimeOnly.TryParseExact(t!.Trim(), "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
        {
            errors["quietFrom"] = ["Время пишется как 21:00."];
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
