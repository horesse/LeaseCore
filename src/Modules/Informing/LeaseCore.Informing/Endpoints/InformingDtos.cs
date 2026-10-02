using LeaseCore.Formulas;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Informing.Endpoints;

public sealed record FieldDto(string Name, FormulaType Type, string Label, string Group, IReadOnlyList<FieldOption>? Options);

public sealed record EventDto(
    InformingEvent Event, string Name, string Description, EventTiming Timing, string? DateLabel, IReadOnlyList<FieldDto> Fields, IReadOnlyList<ConditionDefault> DefaultConditions);

public sealed record CatalogDto(IReadOnlyList<EventDto> Events, IReadOnlyList<string> Functions);

/// <param name="NextBatchAt">When the letters waiting for a batch go.</param>
public sealed record SummaryDto(int Subscriptions, int Enabled, int Queued, int WaitingBatch, int SentToday, int Failed, DateTimeOffset? NextBatchAt);

/// <param name="Version">The version the form was opened with; 0 for a new subscription.</param>
public sealed record SubscriptionRequest(
    string Name,
    InformingEvent Event,
    bool Enabled,
    int OffsetDays,
    bool WorkingDaysOnly,
    DeliveryMode Mode,
    IReadOnlyList<long>? ProductIds,
    IReadOnlyList<ConditionRow>? Conditions,
    string? Formula,
    long TemplateId,
    IReadOnlyList<AttachmentSpec>? Attachments,
    int? RepeatEveryDays,
    int? RepeatTimes,
    int Version)
{
    public SubscriptionDraft Draft() => new(
        Name ?? string.Empty, Event, Enabled, OffsetDays, WorkingDaysOnly, Mode, ProductIds ?? [], Conditions ?? [], Formula, TemplateId, Attachments ?? [], RepeatEveryDays, RepeatTimes);
}

public sealed record SubscriptionRow(
    long Id,
    string Name,
    InformingEvent Event,
    string EventName,
    bool Enabled,
    int OffsetDays,
    bool WorkingDaysOnly,
    DeliveryMode Mode,
    IReadOnlyList<long> ProductIds,
    IReadOnlyList<long> ExcludedProductIds,
    string Condition,
    long TemplateId,
    string? TemplateName,
    int Attachments,
    int? RepeatEveryDays,
    int? RepeatTimes,
    int Sent,
    DateTimeOffset? LastSentAt,
    DateTimeOffset UpdatedAt,
    string? UpdatedByName);

public sealed record SubscriptionDto(
    long Id,
    string Name,
    InformingEvent Event,
    bool Enabled,
    int OffsetDays,
    bool WorkingDaysOnly,
    DeliveryMode Mode,
    IReadOnlyList<long> ProductIds,
    IReadOnlyList<long> ExcludedProductIds,
    IReadOnlyList<ConditionRow> Conditions,
    string? Formula,
    string Condition,
    long TemplateId,
    IReadOnlyList<AttachmentSpec> Attachments,
    int? RepeatEveryDays,
    int? RepeatTimes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? UpdatedByName,
    int Version);

/// <param name="Contract">The number of the contract to check the subscription on.</param>
public sealed record PreviewRequest(SubscriptionRequest Subscription, string Contract);

/// <param name="Holds"><c>null</c> when the condition cannot be computed (<paramref name="Error"/>).</param>
/// <param name="Occurrence">What the check took for the event: «Платёж №7 от 05.11.2026».</param>
public sealed record PreviewDto(
    long ContractId,
    string ContractNumber,
    string ClientName,
    bool CoversProduct,
    string? Occurrence,
    string Condition,
    string? Formula,
    bool? Holds,
    string? Error,
    [property: Sensitive] string? Recipient,
    string? Subject,
    string? Body,
    IReadOnlyList<string> Attachments,
    IReadOnlyList<PreviewValue> Values,
    string? Problem);

public sealed record PreviewValue(string Name, string Label, string Value);

/// <param name="Email">Where the test letter goes instead of the client.</param>
public sealed record TestLetterRequest(SubscriptionRequest Subscription, string Contract, string Email);

public sealed record ProductSubscriptionDto(
    long Id, string Name, InformingEvent Event, string EventName, int OffsetDays, DeliveryMode Mode, bool Enabled, bool ForAllProducts, bool EnabledForProduct, string? TemplateName);

public sealed record ProductSubscriptionRequest(bool Enabled);

public sealed record TemplateRequest(string Name, string Subject, string Body);

public sealed record TemplateRow(long Id, string Name, string Subject, IReadOnlyList<string> Tags, int UsedBy, DateTimeOffset UpdatedAt, string? UpdatedByName);

public sealed record TemplateDto(long Id, string Name, string Subject, string Body, IReadOnlyList<string> Tags, IReadOnlyList<UsageDto> UsedBy, DateTimeOffset UpdatedAt, string? UpdatedByName);

public sealed record UsageDto(long Id, string Name, InformingEvent Event);

public sealed record TemplateCheckDto(IReadOnlyList<string> Tags, IReadOnlyList<string> Unknown);

public sealed record FileDto(long Id, string Name, long Size, string ContentType, DateTimeOffset UploadedAt, string? UploadedByName, int UsedBy);

public sealed record LetterRow(
    long Id,
    LetterStatus Status,
    InformingEvent Event,
    long SubscriptionId,
    string SubscriptionName,
    long ContractId,
    string ContractNumber,
    string ClientName,
    [property: Sensitive] string? Recipient,
    string? Subject,
    DeliveryMode Mode,
    int Repeat,
    DateOnly EventDate,
    DateTimeOffset SendAt,
    DateTimeOffset? SentAt,
    int Attempts,
    string? Reason,
    int Files,
    DateTimeOffset CreatedAt,
    bool AwaitingEmail);

public sealed record LetterPage(IReadOnlyList<LetterRow> Items, int Total, IReadOnlyDictionary<string, int> Counts);

public sealed record LetterFileDto(int Index, string Name, long Size, string ContentType);

public sealed record LetterDto(
    long Id,
    LetterStatus Status,
    InformingEvent Event,
    string EventName,
    string OccurrenceKey,
    long SubscriptionId,
    string SubscriptionName,
    long ContractId,
    string ContractNumber,
    long ClientId,
    string ClientName,
    [property: Sensitive] string? Recipient,
    string? Subject,
    string? Body,
    DeliveryMode Mode,
    int Repeat,
    DateOnly EventDate,
    DateTimeOffset SendAt,
    DateTimeOffset? ComposedAt,
    DateTimeOffset? SentAt,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    string? Reason,
    IReadOnlyList<LetterFileDto> Files,
    IReadOnlyList<LetterStep> History,
    DateTimeOffset CreatedAt,
    bool AwaitingEmail);

public sealed record SendQueueDto(int Released);

public sealed record SettingsDto(
    IReadOnlyList<string> BatchTimes,
    string TimeZone,
    bool SkipDaysOff,
    string SenderName,
    string SenderAddress,
    string? ReplyTo,
    int MaxAttempts,
    int RetryMinutes,
    int MaxAttachmentsMb,
    int RetentionMonths,
    int AwaitEmailDays,
    string? SmtpServer,
    DateTimeOffset UpdatedAt,
    string? UpdatedByName);

public sealed record SettingsRequest(
    IReadOnlyList<string> BatchTimes,
    string TimeZone,
    bool SkipDaysOff,
    string SenderName,
    string SenderAddress,
    string? ReplyTo,
    int MaxAttempts,
    int RetryMinutes,
    int MaxAttachmentsMb,
    int RetentionMonths,
    int AwaitEmailDays = 7);

public sealed record SmtpCheckDto(bool Ok, string? Server, string Message);
