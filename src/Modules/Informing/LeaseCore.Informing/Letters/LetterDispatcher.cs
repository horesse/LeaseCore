using System.Text.RegularExpressions;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MimeKit;
using Wolverine;

namespace LeaseCore.Informing.Letters;

/// <summary>
/// Sends the letters that are due: one transaction per letter, the row locked with <c>for update skip locked</c>, so two
/// runs (the job and an urgent letter, or two API instances) never send one letter twice. A letter is composed once, when
/// it first goes: the condition is checked on the data of that moment, the text and the files are saved, and a retry
/// sends exactly the same letter.
/// </summary>
[SystemHandler("Letters go out on a schedule, with no caller, for every contract.")]
public sealed partial class LetterDispatcher(IServiceScopeFactory scopes, IMailSender mail, TimeProvider clock, ILogger<LetterDispatcher> logger)
{
    /// <summary>A run stops after so many letters; the next tick takes the rest.</summary>
    public const int MaxPerRun = 500;

    /// <summary>Sends what is due now; returns how many letters were handled.</summary>
    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        var handled = 0;
        while (handled < MaxPerRun && await DispatchOneAsync(ct))
        {
            handled++;
        }

        return handled;
    }

    private async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InformingDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow();
        var letter = (await db.Letters
            .FromSql($"""
                select * from informing.letters
                where status = 'Queued' and send_at <= {now} and (next_attempt_at is null or next_attempt_at <= {now})
                order by send_at, id
                limit 1
                for update skip locked
                """)
            .IgnoreQueryFilters()
            .ToListAsync(ct)).SingleOrDefault();
        if (letter is null)
        {
            return false;
        }

        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        IReadOnlyList<AttachmentContent>? files = null;
        if (!letter.IsComposed)
        {
            files = await ComposeAsync(scope.ServiceProvider, db, letter, settings, now, ct);
        }

        // A plan whose letters are limited, not billed over the limit (the trial), stops sending at the limit.
        if (letter.Status == LetterStatus.Queued
            && !await scope.ServiceProvider.GetRequiredService<TenantUsage>().HasRoomAsync(QuotaResources.Emails, 1, ct))
        {
            Skip(letter, "достигнут лимит писем в месяц по тарифу", now);
        }

        if (letter.Status == LetterStatus.Queued)
        {
            await SendAsync(scope.ServiceProvider, letter, settings, files, now, ct);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    /// <summary>Checks the letter and fills it in; a letter that must not go is skipped or failed with the reason.</summary>
    private async Task<IReadOnlyList<AttachmentContent>?> ComposeAsync(
        IServiceProvider services, InformingDbContext db, Letter letter, InformingSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        var subscription = await db.Subscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == letter.SubscriptionId, ct);
        var reason = subscription switch
        {
            null => "подписка удалена",
            { Enabled: false } => "подписка выключена",
            _ when !subscription.CoversProduct(letter.ProductId) => "подписка выключена для продукта договора",
            _ => null,
        };
        if (reason is not null)
        {
            Skip(letter, reason, now);
            return null;
        }

        var definition = EventCatalog.For(letter.Event);
        var bus = services.GetRequiredService<IMessageBus>();
        var today = LetterReader.Today(now, SendCalendar.Zone(settings.TimeZone));
        var read = await LetterReader.ReadAsync(bus, letter.ContractId, letter.Data, today, ct);
        if (read.Problem is not null || read.Source is null)
        {
            Skip(letter, read.Problem ?? "нет данных договора", now);
            return null;
        }

        var values = LetterFacts.Values(definition, read.Source);
        var formula = ConditionFormula.Of(subscription!.Conditions, subscription.Formula, definition);
        var (holds, error) = LetterFacts.Holds(formula, values);
        if (error is not null)
        {
            Fail(letter, $"условие не вычисляется: {error}", now);
            return null;
        }

        if (!holds)
        {
            Skip(letter, $"условие не выполнено ({ConditionFormula.Describe(subscription.Conditions, subscription.Formula, definition)})", now);
            return null;
        }

        var recipient = read.Emails.FirstOrDefault(e => MailboxAddress.TryParse(e, out _));
        if (recipient is null)
        {
            letter.SkipForNoEmail(now);
            InformingLog.AwaitingEmail(logger, letter.Id, letter.Event.ToString());
            return null;
        }

        var template = await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == subscription.TemplateId, ct);
        if (template is null)
        {
            Fail(letter, "шаблон письма удалён", now);
            return null;
        }

        IReadOnlyList<AttachmentContent> files;
        try
        {
            files = await services.GetRequiredService<LetterAttachments>().BuildAsync(subscription.Attachments, read.Source.Contract, today, ct);
        }
        catch (DomainException e)
        {
            Fail(letter, e.Message, now);
            return null;
        }

        var limit = settings.MaxAttachmentsMb * 1024L * 1024L;
        if (files.Sum(f => (long)f.Content.Length) > limit)
        {
            Fail(letter, $"вложения больше {settings.MaxAttachmentsMb} МБ", now);
            return null;
        }

        var storage = services.GetRequiredService<IFileStorage>();
        var stored = new List<LetterFile>();
        foreach (var (file, index) in files.Select((f, i) => (f, i + 1)))
        {
            var key = $"informing/letters/{letter.Id}/{index}-{SafeName().Replace(file.Name, "_")}";
            using var content = new MemoryStream(file.Content, writable: false);
            await storage.PutAsync(key, content, file.ContentType, ct);
            stored.Add(new LetterFile(file.Name, file.Content.Length, file.ContentType, key));
        }

        var tags = LetterFacts.Tags(definition, values);
        letter.Compose(recipient, TemplateText.Render(template.Subject, tags), TemplateText.Render(template.Body, tags), stored, now);
        return files;
    }

    private async Task SendAsync(
        IServiceProvider services, Letter letter, InformingSettings settings, IReadOnlyList<AttachmentContent>? files, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            files ??= await LoadAsync(services.GetRequiredService<IFileStorage>(), letter.Files, ct);
            await mail.SendAsync(Message(settings, letter.Recipient!, letter.Subject!, letter.Body!, files), ct);
            letter.Delivered(clock.GetUtcNow());
            InformingLog.Sent(logger, letter.Id, letter.Attempts);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            letter.AttemptFailed(Explain(e), settings.MaxAttempts, TimeSpan.FromMinutes(settings.RetryMinutes), now);
            InformingLog.AttemptFailed(logger, e, letter.Id, letter.Attempts);
        }
    }

    /// <summary>The message as it goes: HTML with a plain text alternative, the sender of the settings.</summary>
    public static MimeMessage Message(InformingSettings settings, string recipient, string subject, string body, IReadOnlyList<AttachmentContent> files)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(files);
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(settings.SenderName, settings.SenderAddress));
        message.To.Add(MailboxAddress.Parse(recipient));
        if (settings.ReplyTo is { } replyTo)
        {
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        }

        message.Subject = subject;
        body = WithSignature(body, settings.Signature);
        var builder = new BodyBuilder { TextBody = body, HtmlBody = TemplateText.Html(body) };
        foreach (var file in files)
        {
            builder.Attachments.Add(file.Name, file.Content, ContentType.Parse(file.ContentType));
        }

        message.Body = builder.ToMessageBody();
        return message;
    }

    /// <summary>Design I7: the signature of the settings as the last paragraph of the letter.</summary>
    public static string WithSignature(string body, string? signature) =>
        string.IsNullOrWhiteSpace(signature) ? body : $"{body.TrimEnd()}\n\n{signature.Trim()}";

    private static async Task<IReadOnlyList<AttachmentContent>> LoadAsync(IFileStorage storage, IReadOnlyList<LetterFile> files, CancellationToken ct)
    {
        var loaded = new List<AttachmentContent>();
        foreach (var file in files)
        {
            await using var stream = await storage.OpenAsync(file.StorageKey, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            loaded.Add(new AttachmentContent(file.Name, file.ContentType, buffer.ToArray()));
        }

        return loaded;
    }

    private void Skip(Letter letter, string reason, DateTimeOffset now)
    {
        letter.Skip(reason, now);
        InformingLog.Skipped(logger, letter.Id, letter.Event.ToString());
    }

    private void Fail(Letter letter, string reason, DateTimeOffset now)
    {
        letter.Fail(reason, now);
        InformingLog.Failed(logger, letter.Id, letter.Event.ToString());
    }

    /// <summary>The error as the journal shows it: the server's answer, without the stack.</summary>
    private static string Explain(Exception e)
    {
        var text = e is MailNotConfiguredException ? e.Message : $"{e.GetType().Name}: {e.Message}";
        return text.Length > 500 ? text[..500] : text;
    }

    [GeneratedRegex(@"[^\w.\-]+")]
    private static partial Regex SafeName();
}
