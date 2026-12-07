using System.Globalization;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Documents;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Contracts.Printing;

/// <summary>
/// DOC-2: the tag catalog and the values of the tags, both from the data model of a contract revision. A template
/// may use every tag of its document type; <c>item.chr.&lt;code&gt;</c> exists for every characteristic of the
/// catalog. Everything comes from the revision's snapshot, so a printed contract never changes with the cards and
/// dictionaries it was copied from (E4). ORG-9: sensitive tags are printed masked without <c>pii.read</c>.
/// </summary>
public static class DocumentTags
{
    public const string Items = "items";
    public const string ItemPrefix = "item";
    public const string Schedule = "schedule";
    public const string PaymentPrefix = "payment";
    public const string ContractQr = "qr.contract";

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly TagDefinition[] Common =
    [
        new("contract.number", "Номер договора", TagKind.String, "Договор"),
        new("contract.date", "Дата договора", TagKind.String, "Договор"),
        new("contract.currency", "Валюта договора", TagKind.String, "Договор"),
        new("contract.settlement_currency", "Валюта платежа по договору", TagKind.String, "Договор"),
        new("contract.cost", "Стоимость предметов", TagKind.String, "Договор"),
        new("contract.advance", "Аванс", TagKind.String, "Договор"),
        new("contract.financed", "Сумма финансирования", TagKind.String, "Договор"),
        new("contract.term", "Срок, месяцев", TagKind.String, "Договор"),
        new("contract.application", "Номер заявления", TagKind.String, "Договор"),
        new("product.name", "Продукт", TagKind.String, "Договор"),
        new("product.version", "Версия продукта", TagKind.String, "Договор"),
        new("terms.scheduleType", "Тип графика", TagKind.String, "Условия"),
        new("terms.advancePercent", "Аванс, %", TagKind.String, "Условия"),
        new("terms.paymentDay", "День платежа", TagKind.String, "Условия"),
        new("terms.vatPercent", "НДС, %", TagKind.String, "Условия"),
        new("terms.buyoutPercent", "Выкупная стоимость, %", TagKind.String, "Условия"),
        new("terms.penaltyRate", "Пеня, % в день", TagKind.String, "Условия"),
        new("client.name", "Наименование или ФИО клиента", TagKind.String, "Клиент"),
        new("client.unp", "УНП клиента", TagKind.String, "Клиент"),
        new("client.legalForm", "ОПФ клиента", TagKind.String, "Клиент"),
        new("client.head", "Руководитель клиента", TagKind.String, "Клиент"),
        new("client.legalAddress", "Юридический адрес клиента", TagKind.String, "Клиент"),
        new("client.actualAddress", "Фактический адрес клиента", TagKind.String, "Клиент"),
        new("client.residenceAddress", "Адрес проживания клиента", TagKind.String, "Клиент", Sensitive: true),
        new("client.document", "Документ клиента", TagKind.String, "Клиент", Sensitive: true),
        new("client.birthDate", "Дата рождения клиента", TagKind.String, "Клиент", Sensitive: true),
        new("client.phone", "Телефон клиента", TagKind.String, "Клиент", Sensitive: true),
        new("client.email", "E-mail клиента", TagKind.String, "Клиент", Sensitive: true),
        new("client.account", "Счёт клиента (IBAN)", TagKind.String, "Клиент", Sensitive: true),
        new("supplier.name", "Поставщик", TagKind.String, "Участники"),
        new("supplier.unp", "УНП поставщика", TagKind.String, "Участники"),
        new("guarantor.name", "Поручитель", TagKind.String, "Участники"),
        new("totals.principal", "Итого возмещение стоимости", TagKind.String, "График"),
        new("totals.income", "Итого доход лизингодателя", TagKind.String, "График"),
        new("totals.vat", "Итого НДС", TagKind.String, "График"),
        new("totals.total", "Итого лизинговые платежи", TagKind.String, "График"),
        new("totals.buyout", "Выкупная стоимость", TagKind.String, "График"),
        new("revision.number", "Номер редакции", TagKind.String, "Редакция"),
        new("revision.signedOn", "Дата подписания редакции", TagKind.String, "Редакция"),
        new("revision.effectiveFrom", "Действует с", TagKind.String, "Редакция"),
        new("today", "Дата печати", TagKind.String, "Редакция"),
        new(ContractQr, "QR-код договора: номер, дата, УНП клиента", TagKind.Qr, "Договор"),
        new(Items, "Таблица предметов: строка с тегами item.* повторяется для каждого предмета", TagKind.Array, "Предметы", ElementPrefix: ItemPrefix),
        new("item.number", "№ предмета", TagKind.String, "Предметы", Array: Items),
        new("item.assetType", "Вид имущества", TagKind.String, "Предметы", Array: Items),
        new("item.cost", "Стоимость предмета в валюте графика", TagKind.String, "Предметы", Array: Items),
        new("item.purchasePrice", "Стоимость покупки предмета", TagKind.String, "Предметы", Array: Items),
        new("item.purchaseCurrency", "Валюта покупки предмета", TagKind.String, "Предметы", Array: Items),
        new("item.manufacturer_subsidy", "Субсидия производителя", TagKind.String, "Предметы", Array: Items),
        new("item.supplier", "Поставщик предмета", TagKind.String, "Предметы", Array: Items),
        new("item.rate", "Ставка, % годовых", TagKind.String, "Предметы", Array: Items),
        new(Schedule, "Таблица графика: строка с тегами payment.* повторяется для каждого платежа", TagKind.Array, "График", ElementPrefix: PaymentPrefix),
        new("payment.number", "№ платежа", TagKind.String, "График", Array: Schedule),
        new("payment.kind", "Вид платежа", TagKind.String, "График", Array: Schedule),
        new("payment.date", "Дата платежа", TagKind.String, "График", Array: Schedule),
        new("payment.principal", "Возмещение стоимости", TagKind.String, "График", Array: Schedule),
        new("payment.income", "Доход лизингодателя", TagKind.String, "График", Array: Schedule),
        new("payment.vat", "НДС", TagKind.String, "График", Array: Schedule),
        new("payment.insurance", "Страховой взнос", TagKind.String, "График", Array: Schedule),
        new("payment.total", "Сумма платежа", TagKind.String, "График", Array: Schedule),
        new("payment.balance", "Остаток стоимости", TagKind.String, "График", Array: Schedule),
    ];

    /// <summary>DOC-2: the catalog of a document type. The same model serves all three documents.</summary>
    public static IReadOnlyList<TagDefinition> Catalog(DocumentType type, IReadOnlyList<CharacteristicInfo> characteristics)
    {
        ArgumentNullException.ThrowIfNull(characteristics);
        _ = type;
        return
        [
            .. Common,
            .. characteristics.Select(c => new TagDefinition(
                $"item.chr.{c.Code}", $"{c.Name}{(c.Unit is null ? string.Empty : $", {c.Unit}")}", TagKind.String, "Предметы", Array: Items, Sensitive: c.IsSensitive)),
        ];
    }

    public static DocumentTag ToContract(TagDefinition tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return new DocumentTag(tag.Code, tag.Name, (DocumentTagKind)(int)tag.Kind, tag.Group, tag.Array, tag.ElementPrefix, tag.Sensitive);
    }

    /// <summary>DOC-2: the values of every tag for a revision, masked where the catalog says so and the reader may not see it.</summary>
    public static DocumentData Data(Contract contract, Revision revision, IReadOnlyList<TagDefinition> catalog, bool canReadSensitive, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentNullException.ThrowIfNull(catalog);
        var snapshot = revision.Snapshot;
        var schedule = revision.Schedule;
        var client = snapshot.Client.Party;
        var sensitive = catalog.Where(t => t.Sensitive).Select(t => t.Code).ToHashSet(StringComparer.Ordinal);
        string? Guard(string code, string? value) =>
            value is null || canReadSensitive || !sensitive.Contains(code) ? value : Mask.Apply(value, code.EndsWith("Address", StringComparison.Ordinal) ? MaskMode.Full : MaskMode.Partial);

        var data = new DocumentData();
        void Set(string code, string? value) => data.Values[code] = Guard(code, value);

        Set("contract.number", contract.Number);
        Set("contract.date", Date(contract.SignedOn));
        Set("contract.currency", contract.Currency);
        Set("contract.settlement_currency", snapshot.Terms.BynSettlement ? "BYN" : contract.Currency);
        Set("contract.cost", Money(schedule.Cost));
        Set("contract.advance", Money(schedule.Advance));
        Set("contract.financed", Money(schedule.Financed));
        Set("contract.term", snapshot.Terms.TermMonths.ToString(Russian));
        Set("contract.application", snapshot.Application.Number);
        Set("product.name", snapshot.Product.Name);
        Set("product.version", snapshot.Product.VersionNumber.ToString(Russian));
        Set("terms.scheduleType", snapshot.Terms.ScheduleType switch
        {
            ScheduleType.Annuity => "аннуитетный",
            ScheduleType.Differentiated => "дифференцированный",
            _ => "сезонный",
        });
        Set("terms.advancePercent", Number(snapshot.Terms.AdvancePercent));
        Set("terms.paymentDay", snapshot.Terms.PaymentDay.ToString(Russian));
        Set("terms.vatPercent", Number(snapshot.Terms.VatPercent));
        Set("terms.buyoutPercent", Number(snapshot.Terms.BuyoutPercent));
        Set("terms.penaltyRate", Number(snapshot.Terms.PenaltyRatePerDay));

        Set("client.name", client.DisplayName);
        Set("client.unp", client.Unp);
        Set("client.legalForm", snapshot.Client.LegalFormName ?? client.Organization?.LegalForm);
        Set("client.head", client.Organization?.HeadName);
        Set("client.legalAddress", Address(client, "Legal"));
        Set("client.actualAddress", Address(client, "Actual"));
        Set("client.residenceAddress", Address(client, "Residence"));
        Set("client.document", client.Person is { DocumentNumber: not null } person ? $"{snapshot.Client.DocumentTypeName ?? person.DocumentType} {person.DocumentNumber}" : null);
        Set("client.birthDate", client.Person?.BirthDate is { } birthDate ? Date(birthDate) : null);
        Set("client.phone", client.Contacts.FirstOrDefault(c => c.Kind == "Phone")?.Value);
        Set("client.email", client.Contacts.FirstOrDefault(c => c.Kind == "Email")?.Value);
        Set("client.account", client.BankAccounts.FirstOrDefault()?.Iban);

        var supplier = snapshot.Suppliers.FirstOrDefault()?.Party;
        Set("supplier.name", supplier?.DisplayName);
        Set("supplier.unp", supplier?.Unp);
        Set("guarantor.name", snapshot.Participants.FirstOrDefault(p => p.Role == "Guarantor")?.Card.Party.DisplayName);

        Set("totals.principal", Money(schedule.Totals.Principal));
        Set("totals.income", Money(schedule.Totals.Income));
        Set("totals.vat", Money(schedule.Totals.Vat));
        Set("totals.total", Money(schedule.Totals.Total));
        Set("totals.buyout", Money(schedule.Buyout));
        Set("revision.number", revision.Number.ToString(Russian));
        Set("revision.signedOn", Date(revision.SignedOn));
        Set("revision.effectiveFrom", Date(revision.EffectiveFrom));
        Set("today", Date(today));

        data.Qr[ContractQr] = $"LeaseCore; договор {contract.Number} от {Date(contract.SignedOn)}; УНП клиента {client.Unp ?? "—"}";

        var suppliers = snapshot.Suppliers.ToDictionary(s => s.Party.Id, s => s.Party.DisplayName);
        data.Arrays[ItemPrefix] = snapshot.Items.Select(item =>
        {
            var row = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["item.number"] = (item.Index + 1).ToString(Russian),
                ["item.assetType"] = item.AssetTypeName,
                ["item.cost"] = Money(item.Cost),
                ["item.purchasePrice"] = Money(item.OriginalPrice),
                ["item.purchaseCurrency"] = item.PurchaseCurrency ?? snapshot.Terms.Currency,
                ["item.manufacturer_subsidy"] = Money(item.ManufacturerSubsidy ?? 0),
                ["item.supplier"] = item.SupplierId is { } id ? suppliers.GetValueOrDefault(id) : null,
                ["item.rate"] = item.Rate.Value is { } rate ? Number(rate) : null,
            };
            foreach (var characteristic in item.Characteristics)
            {
                var code = $"item.chr.{characteristic.Code}";
                var value = Characteristic(characteristic);
                row[code] = value is not null && (characteristic.Sensitive || sensitive.Contains(code)) && !canReadSensitive ? Mask.Hidden : value;
            }

            return (IReadOnlyDictionary<string, string?>)row;
        }).ToList();

        data.Arrays[PaymentPrefix] = schedule.Lines.Select(line => (IReadOnlyDictionary<string, string?>)new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["payment.number"] = line.Kind == ScheduleLineKind.Lease ? line.Number.ToString(Russian) : string.Empty,
            ["payment.kind"] = line.Kind switch
            {
                ScheduleLineKind.Advance => "аванс",
                ScheduleLineKind.Buyout => "выкуп",
                _ => "лизинговый платёж",
            },
            ["payment.date"] = Date(line.Date),
            ["payment.principal"] = Money(line.Principal),
            ["payment.income"] = Money(line.Income),
            ["payment.vat"] = Money(line.Vat),
            ["payment.insurance"] = Money(line.Insurance),
            ["payment.total"] = Money(line.Total),
            ["payment.balance"] = Money(line.Balance),
        }).ToList();

        return data;
    }

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("N2", Russian);

    private static string Number(decimal value) => value.ToString("0.####", Russian);

    private static string? Address(PartySnapshot party, string kind) => party.Addresses.FirstOrDefault(a => a.Kind == kind) is { } a
        ? string.Join(", ", new[] { a.PostalCode, a.City, a.Line }.Where(p => !string.IsNullOrWhiteSpace(p)))
        : null;

    private static string? Characteristic(CharacteristicValue value)
    {
        if (value.Display is not null)
        {
            return value.Display;
        }

        return value.Value switch
        {
            null => null,
            JsonValue v when v.TryGetValue<bool>(out var flag) => flag ? "да" : "нет",
            JsonValue v when v.TryGetValue<decimal>(out var number) => Number(number) + (value.Unit is null ? string.Empty : $" {value.Unit}"),
            JsonValue v when v.TryGetValue<string>(out var text) => DateOnly.TryParse(text, CultureInfo.InvariantCulture, out var date) ? Date(date) : text,
            var node => node.ToJsonString(),
        };
    }
}
