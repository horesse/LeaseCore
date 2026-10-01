using LeaseCore.Informing.Contracts;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Informing.Domain;

/// <summary>A letter template: the subject and the text with tags <c>{{contract.number}}</c> filled from the event.</summary>
public sealed class Template
{
    public const int NameMaxLength = 200;
    public const int SubjectMaxLength = 300;
    public const int BodyMaxLength = 20_000;

    private Template()
    {
    }

    public long Id { get; private set; }

    public string Name { get; private set; } = null!;

    public string Subject { get; private set; } = null!;

    /// <summary>Plain text; a blank line starts a new paragraph.</summary>
    public string Body { get; private set; } = null!;

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedByName { get; private set; }

    public static Template Create(string name, string subject, string body, string? by, DateTimeOffset now)
    {
        var template = new Template();
        template.Update(name, subject, body, by, now);
        return template;
    }

    public void Update(string name, string subject, string body, string? by, DateTimeOffset now)
    {
        Name = name.Trim();
        Subject = subject.Trim();
        Body = body.Trim();
        UpdatedAt = now;
        UpdatedByName = by;
    }
}

/// <summary>A file uploaded once and attached to letters as is (the requisites for payment, a memo).</summary>
public sealed class AttachmentFile
{
    private AttachmentFile()
    {
    }

    public long Id { get; private set; }

    public string Name { get; private set; } = null!;

    public long Size { get; private set; }

    public string ContentType { get; private set; } = null!;

    public string StorageKey { get; private set; } = null!;

    public DateTimeOffset UploadedAt { get; private set; }

    public string? UploadedByName { get; private set; }

    public static AttachmentFile Create(string name, long size, string contentType, string? by, DateTimeOffset now) => new()
    {
        Name = name,
        Size = size,
        ContentType = contentType,
        StorageKey = $"informing/files/{Guid.NewGuid():N}",
        UploadedAt = now,
        UploadedByName = by,
    };
}

public enum LetterStatus
{
    /// <summary>Waits for its time, the next batch or the next attempt.</summary>
    Queued = 1,

    Sent,

    /// <summary>Not sent on purpose: the condition did not hold, the client has no e-mail, the subscription was switched off.</summary>
    Skipped,

    /// <summary>Every attempt failed, or the letter could not be composed.</summary>
    Failed,
}

/// <summary>A file of a letter as it went, kept in the storage for the journal.</summary>
public sealed record LetterFile(string Name, long Size, string ContentType, string StorageKey);

/// <summary>A step of a letter's way: queued, composed, an attempt, sent.</summary>
public sealed record LetterStep(DateTimeOffset At, string Text);

/// <summary>
/// One letter of a subscription about one occurrence of its event, for the journal: when it is due, what happened to it,
/// and once composed exactly what went to the client. Composed once: a retry sends the same letter. ORG-4: visible in the
/// contract's unit and above.
/// </summary>
[NotAudited("A journal itself: every step of the letter is in its History.")]
public sealed class Letter : IUnitScoped
{
    private Letter()
    {
    }

    public long Id { get; private set; }

    public long SubscriptionId { get; private set; }

    /// <summary>The subscription's name when the letter was queued: the journal keeps it after a rename or a removal.</summary>
    public string SubscriptionName { get; private set; } = null!;

    public InformingEvent Event { get; private set; }

    /// <summary>The occurrence of the event: <c>charge:17</c>, <c>payment:5</c>, <c>concluded:3</c>.</summary>
    public string OccurrenceKey { get; private set; } = null!;

    /// <summary>0 for the first letter, then 1, 2… for the repeats.</summary>
    public int Repeat { get; private set; }

    public long ContractId { get; private set; }

    public string ContractNumber { get; private set; } = null!;

    public long ClientId { get; private set; }

    public string ClientName { get; private set; } = null!;

    public long ProductId { get; private set; }

    public LTree OwnerUnitPath { get; private set; }

    /// <summary>The date of the event: the due date of the charge, the date of the payment.</summary>
    public DateOnly EventDate { get; private set; }

    public Dictionary<string, string> Data { get; private set; } = [];

    public DeliveryMode Mode { get; private set; }

    public DateTimeOffset SendAt { get; private set; }

    public LetterStatus Status { get; private set; }

    /// <summary>Why it was skipped or failed, or the last failed attempt.</summary>
    public string? Reason { get; private set; }

    public int Attempts { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset? ComposedAt { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    /// <summary>ORG-9: sensitive, masked in the journal without <c>pii.read</c>.</summary>
    public string? Recipient { get; private set; }

    public string? Subject { get; private set; }

    public string? Body { get; private set; }

    public List<LetterFile> Files { get; private set; } = [];

    public List<LetterStep> History { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private set; }

    public static Letter Queue(
        Subscription subscription, string occurrenceKey, int repeat, LetterContract contract, DateOnly eventDate, IReadOnlyDictionary<string, string> data,
        DateTimeOffset sendAt, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(contract);
        var letter = new Letter
        {
            SubscriptionId = subscription.Id,
            SubscriptionName = subscription.Name,
            Event = subscription.Event,
            OccurrenceKey = occurrenceKey,
            Repeat = repeat,
            ContractId = contract.Id,
            ContractNumber = contract.Number,
            ClientId = contract.ClientId,
            ClientName = contract.ClientName,
            ProductId = contract.ProductId,
            OwnerUnitPath = new LTree(contract.OwnerUnitPath),
            EventDate = eventDate,
            Data = data.ToDictionary(),
            Mode = subscription.Mode,
            SendAt = sendAt.ToUniversalTime(),
            Status = LetterStatus.Queued,
            CreatedAt = now,
        };
        letter.Step(now, subscription.Mode == DeliveryMode.Urgent
            ? "Событие наступило, письмо поставлено в очередь на срочную отправку"
            : $"Событие наступило, письмо ждёт пакетной рассылки {TimeZoneInfo.ConvertTime(sendAt, zone):dd.MM.yyyy HH:mm}");
        return letter;
    }

    public bool IsComposed => ComposedAt is not null;

    public void Compose(string recipient, string subject, string body, IReadOnlyList<LetterFile> files, DateTimeOffset now)
    {
        Recipient = recipient;
        Subject = subject;
        Body = body;
        Files = [.. files];
        ComposedAt = now;
        Step(now, files.Count == 0 ? "Условия проверены, письмо собрано" : $"Условия проверены, письмо собрано, вложений: {files.Count}");
    }

    public void Skip(string reason, DateTimeOffset now)
    {
        Status = LetterStatus.Skipped;
        Reason = reason;
        NextAttemptAt = null;
        Step(now, $"Пропущено: {reason}");
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        Status = LetterStatus.Failed;
        Reason = reason;
        NextAttemptAt = null;
        Step(now, $"Не отправлено: {reason}");
    }

    /// <summary>An attempt failed; the next one goes after <paramref name="pause"/> unless <paramref name="maxAttempts"/> is reached.</summary>
    public void AttemptFailed(string error, int maxAttempts, TimeSpan pause, DateTimeOffset now)
    {
        Attempts++;
        Reason = error;
        Step(now, $"Попытка {Attempts} из {maxAttempts} не удалась: {error}");
        if (Attempts >= maxAttempts)
        {
            Status = LetterStatus.Failed;
            NextAttemptAt = null;
        }
        else
        {
            NextAttemptAt = now + pause;
        }
    }

    public void Delivered(DateTimeOffset now)
    {
        Attempts++;
        Status = LetterStatus.Sent;
        Reason = null;
        NextAttemptAt = null;
        SentAt = now;
        Step(now, $"Принято почтовым сервером, попытка {Attempts}");
    }

    /// <summary>«Отправить снова»: a failed letter is queued at once with fresh attempts; what was composed stays.</summary>
    public void Resend(string? by, DateTimeOffset now)
    {
        if (Status != LetterStatus.Failed)
        {
            throw new DomainException("Отправить снова можно только письмо с ошибкой.");
        }

        Status = LetterStatus.Queued;
        Attempts = 0;
        NextAttemptAt = null;
        SendAt = now;
        Step(now, $"Отправка повторена{(by is null ? string.Empty : $": {by}")}");
    }

    /// <summary>«Отправить очередь сейчас»: a letter waiting for a batch goes now.</summary>
    public void SendNow(DateTimeOffset now)
    {
        if (Status == LetterStatus.Queued && SendAt > now && NextAttemptAt is null)
        {
            SendAt = now;
            Step(now, "Рассылка запущена вручную");
        }
    }

    private void Step(DateTimeOffset at, string text) => History = [.. History, new LetterStep(at, text)];
}

/// <summary>What a letter remembers of its contract when it is queued.</summary>
public sealed record LetterContract(long Id, string Number, long ClientId, string ClientName, long ProductId, string OwnerUnitPath);

/// <summary>
/// The settings of informing, one row: the batch windows, the sender, attempts and limits. The SMTP server is not here:
/// it is the environment's configuration (<c>ConnectionStrings:smtp</c>), with its secrets.
/// </summary>
public sealed class InformingSettings
{
    public const long SingletonId = 1;

    private InformingSettings()
    {
    }

    public long Id { get; private set; }

    /// <summary>Local times of the batches, <c>HH:mm</c>, ascending.</summary>
    public string[] BatchTimes { get; private set; } = [];

    /// <summary>IANA time zone of the batch times and of «today» for dated events.</summary>
    public string TimeZone { get; private set; } = null!;

    /// <summary>No batch on a day off by the calendar (REF): the letters wait for the next working day.</summary>
    public bool SkipDaysOff { get; private set; }

    public string SenderName { get; private set; } = null!;

    public string SenderAddress { get; private set; } = null!;

    public string? ReplyTo { get; private set; }

    public int MaxAttempts { get; private set; }

    public int RetryMinutes { get; private set; }

    public int MaxAttachmentsMb { get; private set; }

    public int RetentionMonths { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedByName { get; private set; }

    public static InformingSettings Default(DateTimeOffset now) => new()
    {
        Id = SingletonId,
        BatchTimes = ["12:00", "18:00"],
        TimeZone = "Europe/Minsk",
        SkipDaysOff = false,
        SenderName = "LeaseCore",
        SenderAddress = "no-reply@leasecore.local",
        MaxAttempts = 3,
        RetryMinutes = 5,
        MaxAttachmentsMb = 10,
        RetentionMonths = 24,
        UpdatedAt = now,
    };

    public void Update(InformingSettingsDraft draft, string? by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(draft);
        BatchTimes = [.. draft.BatchTimes.Select(t => t.Trim()).Distinct().Order(StringComparer.Ordinal)];
        TimeZone = draft.TimeZone.Trim();
        SkipDaysOff = draft.SkipDaysOff;
        SenderName = draft.SenderName.Trim();
        SenderAddress = draft.SenderAddress.Trim();
        ReplyTo = string.IsNullOrWhiteSpace(draft.ReplyTo) ? null : draft.ReplyTo.Trim();
        MaxAttempts = draft.MaxAttempts;
        RetryMinutes = draft.RetryMinutes;
        MaxAttachmentsMb = draft.MaxAttachmentsMb;
        RetentionMonths = draft.RetentionMonths;
        UpdatedAt = now;
        UpdatedByName = by;
    }
}

public sealed record InformingSettingsDraft(
    IReadOnlyList<string> BatchTimes,
    string TimeZone,
    bool SkipDaysOff,
    string SenderName,
    string SenderAddress,
    string? ReplyTo,
    int MaxAttempts,
    int RetryMinutes,
    int MaxAttachmentsMb,
    int RetentionMonths);
