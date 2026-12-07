using System.Globalization;
using System.Text.Json.Serialization;
using JasperFx;
using LeaseCore.Deals.Contracts;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Deals.Domain;

/// <summary>One step of a deal as the card shows it.</summary>
/// <param name="Automatic">The deal did it itself: a reminder, a timeout.</param>
public sealed record DealStep(DealStage Stage, string Title, string? Comment, string? ByName, bool Automatic, DateTimeOffset At);

/// <summary>
/// DEAL-1–DEAL-4: the deal, a Wolverine saga kept as a Marten document in the <c>deals</c> schema (docs/marten.md). It
/// follows an application from its draft to the first payment of its contract and keeps the time: a reminder to the
/// deal managers when a step waits too long, then the timeout. The deal never changes an application or a contract
/// itself: it asks Origination to close the application (<see cref="CloseApplication"/>) and moves when Origination
/// says it did. Its id is the application's id. A closed deal stays as the record of how it ended (the board, the
/// funnel); the messages that come after are ignored. The store is named on each handling method, not on the class:
/// Wolverine applies a class attribute once per method of a chain, and a chain with <c>NotFound</c> has two.
/// </summary>
[RetryNow(typeof(ConcurrencyException), 50, 100, 250)]
[VisibleWith(Permissions.ApplicationRead)]
public sealed class Deal : Saga, IVisibleDocument, IRevisioned
{
    /// <summary>The application's id.</summary>
    public long Id { get; set; }

    /// <summary>The application's number.</summary>
    public string Number { get; set; } = null!;

    public DateOnly Date { get; set; }

    public long ProductId { get; set; }

    public string ProductName { get; set; } = null!;

    public long? ClientId { get; set; }

    public string? ClientName { get; set; }

    /// <summary>The cost of the items, then of the contract.</summary>
    public decimal? Amount { get; set; }

    public string? Currency { get; set; }

    /// <summary>PER-6: the client's compliance status as the deal last heard it; <c>null</c> before the review.</summary>
    public ClientComplianceStatus? Compliance { get; set; }

    /// <summary>Who created the application (<c>sub</c>).</summary>
    public string? ManagerId { get; set; }

    public string? ManagerName { get; set; }

    /// <summary>ORG-8: the agent that created the application.</summary>
    public long? PartnerId { get; set; }

    public DealStage Stage { get; set; }

    /// <summary>When the deal came to its stage; the timers of the stage count from here (the draft: from its last save).</summary>
    public DateTimeOffset StageSince { get; set; }

    /// <summary>The step the scheduled deadlines belong to; every move makes the earlier ones void.</summary>
    public int Generation { get; set; }

    /// <summary>When the deal managers will be reminded, if they will.</summary>
    public DateTimeOffset? RemindAt { get; set; }

    /// <summary>When the stage times out.</summary>
    public DateTimeOffset? DueAt { get; set; }

    /// <summary>The reminder of the current stage went out: the deal is stalled.</summary>
    public bool Stalled { get; set; }

    public long? ContractId { get; set; }

    public long[] BatchContractIds { get; set; } = [];

    public long[] TerminatedContractIds { get; set; } = [];

    public string? ContractNumber { get; set; }

    public DateOnly? FirstPaymentDue { get; set; }

    public decimal? FirstPaymentAmount { get; set; }

    public DealOutcome? Outcome { get; set; }

    public string? CloseReason { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public long OwnerUnitId { get; set; }

    public string OwnerUnitPath { get; set; } = null!;

    public string[] Audience { get; set; } = [];

    public List<DealStep> Steps { get; set; } = [];

    [JsonIgnore]
    public bool IsOpen => Stage is not (DealStage.Won or DealStage.Lost);

    // ---- The way of a deal.

    [MartenStore(typeof(IDealsStore))]
    public static (Deal, OutgoingMessages) Start(OpenDeal message, IOptions<DealsOptions> options, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        var deal = new Deal
        {
            Id = message.DealId,
            Number = message.Number,
            Date = message.Date,
            ProductId = message.ProductId,
            ProductName = message.ProductName,
            ManagerId = message.ManagerId,
            ManagerName = message.ManagerName,
            PartnerId = message.PartnerId,
            Stage = DealStage.Draft,
            StartedAt = message.At,
            OwnerUnitId = message.OwnerUnitId,
            OwnerUnitPath = message.OwnerUnitPath,
            Audience = DocumentVisibility.Keys(message.OwnerUnitPath, message.PartnerId is { } partner ? [partner] : []),
        };
        deal.Steps.Add(new DealStep(DealStage.Draft, "Заявление создано", null, message.ManagerName, false, message.At));
        var messages = deal.Enter(DealStage.Draft, message.At, options.Value);
        DealsLog.Started(logger, deal.Number, deal.Id);
        return (deal, messages);
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealDraftSaved message, IOptions<DealsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        if (!IsOpen)
        {
            return [];
        }

        ClientId = message.ClientId;
        ClientName = message.ClientName;
        Amount = message.Amount;
        Currency = message.Currency;

        // DEAL-2: a draft is abandoned when nobody works on it, so every save starts its timers again.
        return Stage == DealStage.Draft ? Enter(DealStage.Draft, message.At, options.Value) : [];
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealSubmitted message, IOptions<DealsOptions> options, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        if (Stage != DealStage.Draft)
        {
            return [];
        }

        ClientId = message.ClientId;
        ClientName = message.ClientName;
        Amount = message.Amount;
        Currency = message.Currency;
        Compliance = message.Compliance ?? Compliance;
        Steps.Add(new DealStep(DealStage.Review, "Передано на рассмотрение", null, message.ByName, false, message.At));
        var messages = Enter(DealStage.Review, message.At, options.Value);

        // DEAL-1: the deal managers above the application hear about it; its author knows already.
        messages.Add(new Notify(
            NotificationKind.ApplicationUnderReview,
            $"application:{Id.ToString(CultureInfo.InvariantCulture)}:review:{message.At.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}",
            $"Заявление № {Number} на рассмотрении",
            string.Join(" · ", new[] { ClientName, ProductName, message.ByName is { } name ? $"передал {name}" : null }.OfType<string>()),
            ApplicationLink,
            [Permissions.ApplicationWrite],
            OwnerUnitPath,
            message.By,
            message.At));
        DealsLog.Moved(logger, Number, Id, nameof(DealStage.Draft), nameof(DealStage.Review));
        return messages;
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealApproved message, IOptions<DealsOptions> options, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        if (Stage != DealStage.Review)
        {
            return [];
        }

        Steps.Add(new DealStep(DealStage.Approved, "Одобрено", null, message.ByName, false, message.At));
        DealsLog.Moved(logger, Number, Id, nameof(DealStage.Review), nameof(DealStage.Approved));
        return Enter(DealStage.Approved, message.At, options.Value);
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealApplicationClosed message, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsOpen || Stage == DealStage.Contracted)
        {
            return [];
        }

        var title = message.Outcome switch
        {
            DealOutcome.Rejected => "Заявление отклонено",
            DealOutcome.Abandoned => "Черновик отозван",
            DealOutcome.Expired => "Одобрение истекло",
            _ => "Заявление отозвано",
        };
        var messages = Close(message.Outcome, title, message.Reason, message.ByName, message.Automatic, message.At, logger);
        if (message.Automatic)
        {
            messages.Add(Notification(
                NotificationKind.DealClosed, "closed", $"Заявление № {Number}: {title.ToLowerInvariant()} автоматически", message.Reason, message.At));
        }

        return messages;
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealContracted message, IOptions<DealsOptions> options, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        if (Stage is not (DealStage.Approved or DealStage.Review))
        {
            return [];
        }

        ContractId = message.ContractId;
        BatchContractIds = message.ContractIds?.ToArray() ?? [];
        ContractNumber = message.ContractNumber;
        Amount = message.Cost;
        Currency = message.Currency ?? Currency;
        FirstPaymentDue = message.FirstPaymentDue;
        FirstPaymentAmount = message.FirstPaymentAmount;
        var title = BatchContractIds.Length > 1 ? $"Заключено договоров: {BatchContractIds.Length}" : $"Заключён договор № {message.ContractNumber}";
        Steps.Add(new DealStep(DealStage.Contracted, title, null, message.ByName, false, message.At));
        DealsLog.Moved(logger, Number, Id, Stage.ToString(), nameof(DealStage.Contracted));
        if (message.FirstPaymentDue is null)
        {
            // Nothing to wait for: a schedule without a payment.
            return Win("Договор без платежей по графику", message.At, logger);
        }

        return Enter(DealStage.Contracted, message.At, options.Value);
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealPaymentReceived message, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Stage != DealStage.Contracted)
        {
            return [];
        }

        var amount = $"{message.Amount.ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} {message.Currency}";
        return Win($"Получен первый платёж {amount} от {message.ValueDate:dd.MM.yyyy}", message.At, logger);
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealContractTerminated message, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Stage != DealStage.Contracted)
        {
            return [];
        }

        if (BatchContractIds.Length > 1)
        {
            if (message.ContractId is { } id && BatchContractIds.Contains(id) && !TerminatedContractIds.Contains(id))
            {
                TerminatedContractIds = [.. TerminatedContractIds, id];
            }
            if (TerminatedContractIds.Length < BatchContractIds.Length)
            {
                return [];
            }
        }

        var title = BatchContractIds.Length > 1 ? "Договоры расторгнуты до первого платежа" : "Договор расторгнут до первого платежа";
        return Close(DealOutcome.Terminated, title, $"с {message.On:dd.MM.yyyy}", null, false, message.At, logger);
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealComplianceDecided message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsOpen || Compliance == message.Status)
        {
            return [];
        }

        var before = Compliance;
        Compliance = message.Status;
        if (Stage is not (DealStage.Review or DealStage.Approved) || message.Status is not (ClientComplianceStatus.Approved or ClientComplianceStatus.Rejected))
        {
            return [];
        }

        var title = message.Status == ClientComplianceStatus.Approved ? "Клиент прошёл комплаенс-проверку" : "Клиент не прошёл комплаенс-проверку";
        Steps.Add(new DealStep(Stage, title, null, null, false, message.DecidedAt));

        // A rejection stops the deal until somebody decides; the managers hear about it at once.
        return message.Status == ClientComplianceStatus.Rejected && before != ClientComplianceStatus.Rejected
            ? [Notification(NotificationKind.DealReminder, "compliance", $"Заявление № {Number}: {title.ToLowerInvariant()}", ClientName, message.DecidedAt)]
            : [];
    }

    [MartenStore(typeof(IDealsStore))]
    public OutgoingMessages Handle(DealDeadline message, IOptions<DealsOptions> options, TimeProvider clock, ILogger<Deal> logger)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        if (!IsOpen || message.Generation != Generation)
        {
            // The deal moved on since the deadline was set.
            return [];
        }

        var now = clock.GetUtcNow();
        var waited = Describe(now - StageSince);
        if (message.Kind == DeadlineKind.Reminder)
        {
            Stalled = true;
            var (title, text) = Stage switch
            {
                DealStage.Draft => ($"Черновик заявления № {Number} без изменений {waited}", $"Отзовём автоматически {DueAt:dd.MM.yyyy}"),
                DealStage.Review => ($"Заявление № {Number} ждёт решения {waited}", $"Отклоним автоматически {DueAt:dd.MM.yyyy}"),
                DealStage.Approved => ($"По заявлению № {Number} нет договора {waited}", $"Одобрение истечёт {DueAt:dd.MM.yyyy}"),
                _ => ($"Сделка по заявлению № {Number} ждёт {waited}", null),
            };
            Steps.Add(new DealStep(Stage, "Напоминание менеджерам", title, null, true, now));
            DealsLog.Reminded(logger, Number, Id, Stage.ToString());
            return [Notification(NotificationKind.DealReminder, "reminder", title, Join(ClientName, text), now)];
        }

        DealsLog.TimedOut(logger, Number, Id, Stage.ToString());
        switch (Stage)
        {
            case DealStage.Draft:
                return [new CloseApplication(Id, ApplicationClosure.Abandon, ApplicationState.Draft, $"Черновик не менялся {waited}")];
            case DealStage.Review:
                return [new CloseApplication(Id, ApplicationClosure.Reject, ApplicationState.UnderReview, $"Нет решения {waited}")];
            case DealStage.Approved:
                return [new CloseApplication(Id, ApplicationClosure.Expire, ApplicationState.Approved, $"Договор не заключён за {waited}")];
            default:
                Stalled = true;
                var title = $"Первый платёж по договору № {ContractNumber} не поступил";
                Steps.Add(new DealStep(Stage, title, $"Срок {FirstPaymentDue:dd.MM.yyyy}", null, true, now));
                return [Notification(NotificationKind.DealReminder, "payment", title, Join(ClientName, FirstPaymentText), now, ContractLink)];
        }
    }

    // ---- When a message comes for a deal the module never started (an application from before it).

    public static void NotFound(DealDraftSaved message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealSubmitted message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealApproved message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealApplicationClosed message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealContracted message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealPaymentReceived message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealContractTerminated message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealComplianceDecided message, ILogger<Deal> logger) => Untracked(message, logger);

    public static void NotFound(DealDeadline message, ILogger<Deal> logger) => Untracked(message, logger);

    // ---- Helpers.

    private string ApplicationLink => $"/applications/{Id.ToString(CultureInfo.InvariantCulture)}";

    private string ContractLink => ContractId is { } id ? $"/contracts/{id.ToString(CultureInfo.InvariantCulture)}" : ApplicationLink;

    private string? FirstPaymentText => FirstPaymentAmount is { } amount
        ? $"{amount.ToString("N2", CultureInfo.GetCultureInfo("ru-RU"))} {Currency} до {FirstPaymentDue:dd.MM.yyyy}"
        : null;

    /// <summary>Moves the deal to <paramref name="stage"/> and schedules its reminder and timeout.</summary>
    private OutgoingMessages Enter(DealStage stage, DateTimeOffset at, DealsOptions options)
    {
        Stage = stage;
        StageSince = at;
        Stalled = false;
        Generation++;
        (DateTimeOffset? Remind, DateTimeOffset? Due) timers = stage switch
        {
            DealStage.Draft => (at + options.DraftReminder, at + options.DraftTimeout),
            DealStage.Review => (at + options.ReviewReminder, at + options.ReviewTimeout),
            DealStage.Approved => (at + options.ApprovalReminder, at + options.ApprovalTimeout),
            DealStage.Contracted when FirstPaymentDue is { } paymentDue =>
                (null, new DateTimeOffset(paymentDue.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) + TimeSpan.FromDays(1) + options.FirstPaymentGrace),
            _ => (null, null),
        };
        (RemindAt, DueAt) = timers;

        var messages = new OutgoingMessages();
        if (RemindAt is { } remind && remind < DueAt)
        {
            messages.Schedule(new DealDeadline(Id, Generation, DeadlineKind.Reminder), remind);
        }

        if (DueAt is { } due)
        {
            messages.Schedule(new DealDeadline(Id, Generation, DeadlineKind.Timeout), due);
        }

        return messages;
    }

    private OutgoingMessages Win(string title, DateTimeOffset at, ILogger<Deal> logger)
    {
        Steps.Add(new DealStep(DealStage.Won, title, null, null, false, at));
        Finish(DealStage.Won, DealOutcome.Won, null, at);
        DealsLog.Closed(logger, Number, Id, nameof(DealOutcome.Won));
        return [new DealWon(Id, Id, ContractId!.Value, ClientId, Amount, Currency, StartedAt, at)];
    }

    private OutgoingMessages Close(DealOutcome outcome, string title, string? reason, string? byName, bool automatic, DateTimeOffset at, ILogger<Deal> logger)
    {
        var lostAt = Stage;
        Steps.Add(new DealStep(DealStage.Lost, title, reason, byName, automatic, at));
        Finish(DealStage.Lost, outcome, reason, at);
        DealsLog.Closed(logger, Number, Id, outcome.ToString());
        return [new DealLost(Id, Id, lostAt, outcome, reason, automatic, StartedAt, at)];
    }

    private void Finish(DealStage stage, DealOutcome outcome, string? reason, DateTimeOffset at)
    {
        Stage = stage;
        StageSince = at;
        Outcome = outcome;
        CloseReason = reason;
        ClosedAt = at;
        Stalled = false;
        RemindAt = null;
        DueAt = null;
        Generation++;
    }

    private Notify Notification(NotificationKind kind, string what, string title, string? text, DateTimeOffset at, string? link = null) => new(
        kind,
        $"deal:{Id.ToString(CultureInfo.InvariantCulture)}:{what}:{Generation.ToString(CultureInfo.InvariantCulture)}",
        title,
        text ?? ProductName,
        link ?? ApplicationLink,
        [Permissions.ApplicationWrite],
        OwnerUnitPath,
        null,
        at);

    private static string? Join(params string?[] parts)
    {
        var present = parts.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        return present.Length == 0 ? null : string.Join(" · ", present);
    }

    /// <summary>A wait in the words of a notification: days, or hours and minutes when it is shorter (a test stand).</summary>
    internal static string Describe(TimeSpan wait) => wait switch
    {
        { TotalDays: >= 1 } => $"{Math.Floor(wait.TotalDays).ToString(CultureInfo.InvariantCulture)} дн.",
        { TotalHours: >= 1 } => $"{Math.Floor(wait.TotalHours).ToString(CultureInfo.InvariantCulture)} ч",
        _ => $"{Math.Max(1, Math.Floor(wait.TotalMinutes)).ToString(CultureInfo.InvariantCulture)} мин",
    };

    private static void Untracked(IDealMessage message, ILogger<Deal> logger) =>
        DealsLog.Untracked(logger, message.GetType().Name, message.DealId);
}
