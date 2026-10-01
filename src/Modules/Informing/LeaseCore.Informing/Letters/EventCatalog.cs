using LeaseCore.Formulas;
using LeaseCore.Informing.Contracts;

namespace LeaseCore.Informing.Letters;

/// <summary>Whether a letter goes when the event happens or on a date counted from the event's date.</summary>
public enum EventTiming
{
    Instant = 1,
    Dated,
}

/// <summary>A value of a string field the condition builder offers as a choice: the code in the formula, the name on screen.</summary>
public sealed record FieldOption(string Code, string Name);

/// <summary>
/// A field of an event: a variable of the condition (<c>[payment.paid]</c>) and a tag of the template
/// (<c>{{payment.paid}}</c>) at once. The condition reads the typed value, the letter the formatted one.
/// </summary>
public sealed record EventField(string Name, FormulaType Type, string Label, string Group, IReadOnlyList<FieldOption>? Options = null);

/// <param name="DateLabel">For a dated event: what its date is, as the form says «за 1 день до …».</param>
public sealed record EventDefinition(
    InformingEvent Event, string Name, string Description, EventTiming Timing, string? DateLabel, IReadOnlyList<EventField> Fields, IReadOnlyList<ConditionDefault> DefaultConditions)
{
    public VariableCatalog Variables { get; } = new(Fields.Select(f => new FormulaVariable(f.Name, f.Type, f.Label)));

    public bool Has(string field) => Fields.Any(f => f.Name == field);
}

/// <summary>A condition line a new subscription to the event starts with.</summary>
public sealed record ConditionDefault(string Field, string Op, string Value);

/// <summary>
/// The fixed catalog of the events letters are about: the key events of a contract. A new event is added here, with the
/// integration event or the schedule query it comes from (docs/informing.md).
/// </summary>
public static class EventCatalog
{
    public static readonly IReadOnlyList<FieldOption> Statuses =
    [
        new("Signed", "Подписан"),
        new("Active", "Действует"),
        new("Completed", "Завершён"),
        new("BoughtOut", "Выкуплен"),
        new("Terminated", "Расторгнут"),
    ];

    public static readonly IReadOnlyList<FieldOption> ChargeKinds =
    [
        new("Advance", "Аванс"),
        new("Lease", "Лизинговый платёж"),
        new("Buyout", "Выкупная стоимость"),
        new("Commission", "Комиссия"),
    ];

    private static readonly EventField[] Contract =
    [
        new("contract.number", FormulaType.String, "Номер договора", "Договор"),
        new("contract.date", FormulaType.Date, "Дата договора", "Договор"),
        new("contract.status", FormulaType.String, "Статус договора", "Договор", Statuses),
        new("contract.currency", FormulaType.String, "Валюта договора", "Договор"),
        new("contract.cost", FormulaType.Decimal, "Стоимость предметов", "Договор"),
        new("contract.advance", FormulaType.Decimal, "Аванс по договору", "Договор"),
        new("contract.financed", FormulaType.Decimal, "Сумма финансирования", "Договор"),
        new("contract.term", FormulaType.Decimal, "Срок, месяцев", "Договор"),
        new("contract.revision", FormulaType.Decimal, "Номер редакции", "Договор"),
        new("product.name", FormulaType.String, "Продукт", "Договор"),
        new("manager.name", FormulaType.String, "Менеджер договора", "Договор"),
        new("client.name", FormulaType.String, "Клиент", "Клиент"),
        new("client.unp", FormulaType.String, "УНП клиента", "Клиент"),
        new("client.contactName", FormulaType.String, "Обращение: имя и отчество или руководитель", "Клиент"),
        new("account.overdue", FormulaType.Decimal, "Просрочено по договору", "Счёт"),
        new("account.overdueDays", FormulaType.Decimal, "Дней просрочки", "Счёт"),
        new("account.advance", FormulaType.Decimal, "Аванс на лицевом счёте", "Счёт"),
        new("today", FormulaType.Date, "Дата отправки", "Письмо"),
    ];

    private static readonly EventField[] Payment =
    [
        new("payment.kind", FormulaType.String, "Вид платежа", "Платёж", ChargeKinds),
        new("payment.number", FormulaType.Decimal, "Номер платежа по графику", "Платёж"),
        new("payment.dueDate", FormulaType.Date, "Срок платежа", "Платёж"),
        new("payment.daysLeft", FormulaType.Decimal, "Дней до срока (после срока меньше нуля)", "Платёж"),
        new("payment.amount", FormulaType.Decimal, "Сумма платежа", "Платёж"),
        new("payment.paidAmount", FormulaType.Decimal, "Оплачено по платежу", "Платёж"),
        new("payment.toPay", FormulaType.Decimal, "Осталось внести с учётом аванса", "Платёж"),
        new("payment.paid", FormulaType.Boolean, "Платёж оплачен (с учётом аванса)", "Платёж"),
    ];

    public static readonly IReadOnlyList<EventDefinition> Events =
    [
        new(
            InformingEvent.ContractConcluded,
            "Договор заключён",
            "Сразу после заключения договора по заявлению.",
            EventTiming.Instant,
            null,
            Contract,
            []),
        new(
            InformingEvent.RevisionSigned,
            "Подписано допсоглашение",
            "Сразу после подписания новой редакции договора. Первая редакция (сам договор) сюда не попадает.",
            EventTiming.Instant,
            null,
            Contract,
            []),
        new(
            InformingEvent.ContractStatusChanged,
            "Изменился статус договора",
            "Договор начал действовать, завершён, выкуплен или расторгнут.",
            EventTiming.Instant,
            null,
            [.. Contract, new("status.date", FormulaType.Date, "Дата смены статуса", "Статус")],
            []),
        new(
            InformingEvent.PaymentReceived,
            "Поступил платёж",
            "Платёж клиента привязан к договору: из выписки, вручную или разделением.",
            EventTiming.Instant,
            null,
            [
                .. Contract,
                new("received.amount", FormulaType.Decimal, "Сумма поступления", "Поступление"),
                new("received.currency", FormulaType.String, "Валюта поступления", "Поступление"),
                new("received.date", FormulaType.Date, "Дата поступления", "Поступление"),
            ],
            []),
        new(
            InformingEvent.AccountWentOverdue,
            "Возникла просрочка",
            "Задолженность по договору стала просроченной (была без долга, стала с долгом).",
            EventTiming.Instant,
            null,
            [.. Contract, new("overdue.since", FormulaType.Date, "Просрочка с", "Просрочка")],
            []),
        new(
            InformingEvent.PaymentDue,
            "Срок платежа по графику",
            "Дата платежа по графику: письмо уходит за N дней до неё, в день срока или через N дней после.",
            EventTiming.Dated,
            "срока платежа",
            [.. Contract, .. Payment],
            [new("payment.paid", "eq", "false"), new("contract.status", "ne", "Terminated")]),
        new(
            InformingEvent.ContractEnds,
            "Окончание договора",
            "Дата последнего платежа по графику.",
            EventTiming.Dated,
            "окончания договора",
            [.. Contract, .. Payment, new("contract.endDate", FormulaType.Date, "Дата окончания договора", "Договор")],
            [new("contract.status", "eq", "Active")]),
    ];

    public static EventDefinition For(InformingEvent @event) => Events.Single(e => e.Event == @event);

    /// <summary>Every tag a template may use with some event.</summary>
    public static IReadOnlySet<string> AllTags { get; } = Events.SelectMany(e => e.Fields).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

    public static string Describe(InformingEvent @event) => For(@event).Name;
}
