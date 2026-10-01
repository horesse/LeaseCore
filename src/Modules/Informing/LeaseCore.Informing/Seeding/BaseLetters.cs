using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;

namespace LeaseCore.Informing.Seeding;

/// <summary>A base letter: a template and the subscription that sends it, both editable after the seed.</summary>
public sealed record BaseLetter(
    string Name,
    InformingEvent Event,
    string Subject,
    string Body,
    int OffsetDays,
    DeliveryMode Mode,
    IReadOnlyList<ConditionRow> Conditions,
    IReadOnlyList<AttachmentSpec> Attachments,
    int? RepeatEveryDays = null,
    int? RepeatTimes = null);

/// <summary>
/// The letters a new stand starts with: one per key event of a contract. The subscriptions come switched off, so nothing
/// goes to clients until an administrator reads the texts and turns them on.
/// </summary>
public static class BaseLetters
{
    private const string Signature = "\n\nС уважением,\n{{manager.name}}\nЛизинговая компания";

    public static readonly IReadOnlyList<BaseLetter> All =
    [
        new(
            "Договор заключён",
            InformingEvent.ContractConcluded,
            "Договор лизинга {{contract.number}} заключён",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "Договор лизинга {{contract.number}} от {{contract.date}} по продукту «{{product.name}}» заключён.\n"
            + "Сумма финансирования {{contract.financed}} {{contract.currency}}, срок {{contract.term}} мес.\n\n"
            + "Копия договора во вложении." + Signature,
            0,
            DeliveryMode.Urgent,
            [],
            [new(AttachmentKind.Contract, AttachmentFormat.Pdf, null)]),
        new(
            "Подписано допсоглашение",
            InformingEvent.RevisionSigned,
            "Дополнительное соглашение к договору {{contract.number}}",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "К договору лизинга {{contract.number}} подписано дополнительное соглашение (редакция {{contract.revision}}).\n"
            + "Соглашение и новый график платежей во вложении." + Signature,
            0,
            DeliveryMode.Urgent,
            [],
            [new(AttachmentKind.SupplementaryAgreement, AttachmentFormat.Pdf, null), new(AttachmentKind.Schedule, AttachmentFormat.Pdf, null)]),
        new(
            "Статус договора изменился",
            InformingEvent.ContractStatusChanged,
            "Договор {{contract.number}}: {{contract.status}}",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "С {{status.date}} статус договора лизинга {{contract.number}}: {{contract.status}}." + Signature,
            0,
            DeliveryMode.Batch,
            [],
            []),
        new(
            "Платёж получен",
            InformingEvent.PaymentReceived,
            "Платёж по договору {{contract.number}} получен",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "{{received.date}} мы получили ваш платёж {{received.amount}} {{received.currency}} по договору лизинга {{contract.number}}.\n"
            + "Спасибо!" + Signature,
            0,
            DeliveryMode.Batch,
            [],
            []),
        new(
            "Просрочка по договору",
            InformingEvent.AccountWentOverdue,
            "Просроченная задолженность по договору {{contract.number}}",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "По договору лизинга {{contract.number}} с {{overdue.since}} есть просроченная задолженность {{account.overdue}} {{contract.currency}}.\n"
            + "Просим погасить её как можно скорее: на просроченную сумму начисляется пеня по условиям договора.\n\n"
            + "Если вы уже оплатили, не обращайте внимания на это письмо." + Signature,
            0,
            DeliveryMode.Urgent,
            [new("contract.status", "ne", "Terminated")],
            []),
        new(
            "Напоминание о платеже",
            InformingEvent.PaymentDue,
            "Напоминание: платёж по договору {{contract.number}} до {{payment.dueDate}}",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "Напоминаем, что {{payment.dueDate}} наступает срок платежа № {{payment.number}} по договору лизинга {{contract.number}}.\n"
            + "К оплате с учётом аванса: {{payment.toPay}} {{contract.currency}}.\n\n"
            + "Если вы уже оплатили, не обращайте внимания на это письмо." + Signature,
            -1,
            DeliveryMode.Urgent,
            [new("payment.paid", "eq", "false"), new("contract.status", "ne", "Terminated")],
            []),
        new(
            "Платёж не поступил",
            InformingEvent.PaymentDue,
            "Платёж по договору {{contract.number}} не поступил",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "Срок платежа № {{payment.number}} по договору лизинга {{contract.number}} наступил {{payment.dueDate}}, "
            + "к оплате остаётся {{payment.toPay}} {{contract.currency}}.\n"
            + "Акт сверки во вложении.\n\n"
            + "Если вы уже оплатили, не обращайте внимания на это письмо." + Signature,
            3,
            DeliveryMode.Batch,
            [new("payment.paid", "eq", "false"), new("contract.status", "ne", "Terminated")],
            [new(AttachmentKind.ReconciliationAct, AttachmentFormat.Pdf, null)],
            RepeatEveryDays: 7,
            RepeatTimes: 2),
        new(
            "Скоро окончание договора",
            InformingEvent.ContractEnds,
            "Договор {{contract.number}} заканчивается {{contract.endDate}}",
            "Здравствуйте, {{client.contactName}}!\n\n"
            + "{{contract.endDate}} заканчивается срок договора лизинга {{contract.number}}. "
            + "Последний платёж по графику: {{payment.amount}} {{contract.currency}}.\n"
            + "Если хотите выкупить предмет лизинга досрочно или продлить договор, ответьте на это письмо." + Signature,
            -30,
            DeliveryMode.Batch,
            [new("contract.status", "eq", "Active")],
            []),
    ];
}
