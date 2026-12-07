using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Conclusion;

/// <summary>Dictionary entries by dictionary code, as Reference answered for one date.</summary>
public sealed class DictionaryNames(DateOnly date, IReadOnlyDictionary<string, IReadOnlyList<DictionaryEntryRef>> entries)
{
    public DateOnly Date { get; } = date;

    public string? Find(string dictionaryCode, string code) =>
        entries.TryGetValue(dictionaryCode, out var list) ? list.FirstOrDefault(e => e.Code == code)?.Name : null;
}

/// <summary>What the other modules answered about an application, gathered before a contract is concluded from it.</summary>
/// <param name="Names">On the signing date first, then on the application date for a value that ended in between.</param>
public sealed record ConclusionInputs(
    ApplicationForContract Application,
    ProductVersionSummary Product,
    IReadOnlyList<PartySnapshot> Parties,
    IReadOnlyList<AssetSchemaInfo> Schemas,
    ProductTermsEvaluation Evaluation,
    IReadOnlyList<DictionaryNames> Names);

/// <summary>
/// CTR-1, FRM-8: the snapshot of the first revision and the schedule query, as pure functions of what the other
/// modules answered. Names of dictionary values are taken on the signing date, the product's formulas keep their
/// expressions next to their results.
/// </summary>
public static class SnapshotBuilder
{
    public const string LegalForms = "legal-forms";
    public const string DocumentTypes = "document-types";

    private static readonly Dictionary<string, string> RoleNames = new(StringComparer.Ordinal)
    {
        ["Guarantor"] = "Поручитель",
        ["CoLessee"] = "Солизингополучатель",
        ["Agent"] = "Агент",
    };

    /// <summary>Why a contract cannot be concluded from the application on <paramref name="signedOn"/>; empty when it can.</summary>
    public static IReadOnlyList<string> Check(ApplicationForContract application, PartySnapshot? client, DateOnly signedOn, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(application);
        var problems = new List<string>();
        if (application.Status == ApplicationState.Contracted)
        {
            problems.Add($"По заявлению {application.Number} договор уже заключён.");
            return problems;
        }

        if (application.Status != ApplicationState.Approved)
        {
            problems.Add("Договор заключается только из одобренного заявления.");
            return problems;
        }

        if (client is null)
        {
            problems.Add("Клиент заявления не найден или недоступен.");
        }
        else if (client.Compliance != ClientComplianceStatus.Approved)
        {
            problems.Add($"Комплаенс клиента «{client.DisplayName}»: {Describe(client.Compliance)}. Договор заключается после одобрения.");
        }
        else if (client.Person is { } person && (person.BirthDate is null || string.IsNullOrWhiteSpace(person.DocumentType) || string.IsNullOrWhiteSpace(person.DocumentNumber)))
        {
            problems.Add("До заключения договора заполните сведения об идентификации клиента.");
        }

        if (signedOn < application.Date)
        {
            problems.Add($"Дата подписания не может быть раньше даты заявления ({application.Date:dd.MM.yyyy}).");
        }

        if (signedOn > today)
        {
            problems.Add("Дата подписания не может быть в будущем.");
        }

        return problems;
    }

    /// <summary>Every party the application names: the client, the suppliers and the participants.</summary>
    public static IReadOnlyList<long> PartyIds(ApplicationForContract application)
    {
        ArgumentNullException.ThrowIfNull(application);
        return new[] { application.ClientId }
            .Concat(application.Items.Select(i => i.SupplierId))
            .Concat(application.Participants.Select(p => (long?)p.PartyId))
            .OfType<long>()
            .Distinct()
            .ToList();
    }

    /// <summary>The dictionaries whose names the snapshot needs: of the characteristics and of the parties' details.</summary>
    public static IReadOnlyList<string> DictionaryCodes(IReadOnlyList<AssetSchemaInfo> schemas)
    {
        ArgumentNullException.ThrowIfNull(schemas);
        return schemas.SelectMany(s => s.Fields)
            .Select(f => f.Characteristic.DictionaryCode)
            .OfType<string>()
            .Append(LegalForms)
            .Append(DocumentTypes)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>FRM-6 input: the application's terms for the product check on the application date (FRM-7).</summary>
    public static ApplicationTerms ToProductTerms(ApplicationForContract application, PartySnapshot client)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(client);
        var terms = application.Terms ?? throw new DomainException("В заявлении не заполнены условия.");
        return new ApplicationTerms(
            application.Date,
            (ClientType)client.Type,
            terms.Currency,
            terms.TermMonths,
            terms.AdvancePercent,
            terms.ScheduleType,
            application.Items.Select(i => new ApplicationItem(i.AssetTypeId, i.Cost, i.Characteristics)).ToList(),
            application.Extra);
    }

    /// <summary>
    /// SCH-1–3: the schedule starts on the signing date with the rate the product gives each item. A product that
    /// no longer computes a rate, or whose rules the terms now break, stops the conclusion with the reasons.
    /// </summary>
    public static CalculateSchedule ToScheduleQuery(ApplicationForContract application, ProductVersionSummary product, ProductTermsEvaluation evaluation, DateOnly start)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(evaluation);
        var terms = application.Terms ?? throw new DomainException("В заявлении не заполнены условия.");
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var violation in evaluation.Violations)
        {
            errors[violation.Path] = [.. errors.GetValueOrDefault(violation.Path) ?? [], violation.Message];
        }

        var items = new List<ScheduleItem>();
        for (var i = 0; i < application.Items.Count; i++)
        {
            var rate = evaluation.Items.SingleOrDefault(t => t.Index == i)?.Rate;
            if (rate?.Value is { } value)
            {
                items.Add(new ScheduleItem(application.Items[i].Cost, value));
            }
            else
            {
                errors[$"items[{i}]"] = [$"Ставка: {rate?.Error ?? "продукт её не рассчитал."}"];
            }
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Договор не заключить: условия заявления не проходят проверку продукта.", errors);
        }

        return new CalculateSchedule(
            terms.Currency,
            terms.ScheduleType,
            start,
            terms.TermMonths,
            terms.PaymentDay,
            terms.AdvancePercent,
            product.Schedule.BuyoutPercent,
            product.Schedule.VatPercent,
            terms.ScheduleType == ScheduleType.Seasonal ? product.Schedule.SeasonalCoefficients : null,
            items,
            terms.MonthlyInsurancePremium ?? 0);
    }

    public static RevisionSnapshot Build(ConclusionInputs inputs, PaymentSchedule schedule, DateOnly signedOn)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(schedule);
        var application = inputs.Application;
        var terms = application.Terms ?? throw new DomainException("В заявлении не заполнены условия.");
        var parties = inputs.Parties.ToDictionary(p => p.Id);
        var used = new List<DictionaryValue>();

        PartyCard Card(long id)
        {
            if (!parties.TryGetValue(id, out var party))
            {
                throw new DomainException($"Лицо {id} из заявления не найдено или недоступно.");
            }

            return new PartyCard(
                party,
                party.Organization is { } organization ? Name(LegalForms, organization.LegalForm) : null,
                party.Person?.DocumentType is { } documentType ? Name(DocumentTypes, documentType) : null);
        }

        string? Name(string dictionaryCode, string code)
        {
            foreach (var names in inputs.Names)
            {
                if (names.Find(dictionaryCode, code) is { } name)
                {
                    Use(new DictionaryValue(dictionaryCode, code, name, names.Date));
                    return name;
                }
            }

            Use(new DictionaryValue(dictionaryCode, code, null, signedOn));
            return null;
        }

        void Use(DictionaryValue value)
        {
            if (!used.Any(u => u.DictionaryCode == value.DictionaryCode && u.Code == value.Code))
            {
                used.Add(value);
            }
        }

        var client = Card(application.ClientId ?? throw new DomainException("В заявлении не выбран клиент."));
        var participants = application.Participants
            .Select(p => new ParticipantCard(p.Role, RoleNames.GetValueOrDefault(p.Role, p.Role), Card(p.PartyId)))
            .ToList();
        var suppliers = application.Items.Select(i => i.SupplierId).OfType<long>().Distinct().Select(Card).ToList();

        var schemas = inputs.Schemas.Where(s => s.SchemaVersionId is not null).ToDictionary(s => s.SchemaVersionId!.Value);
        var items = new List<ItemSnapshot>();
        for (var i = 0; i < application.Items.Count; i++)
        {
            var item = application.Items[i];
            if (!schemas.TryGetValue(item.SchemaVersionId, out var schema))
            {
                throw new DomainException($"Схема характеристик предмета {i + 1} не найдена.");
            }

            var values = item.Characteristics is null ? new JsonObject() : (JsonObject)item.Characteristics.DeepClone();
            var characteristics = schema.Fields
                .OrderBy(f => f.Order)
                .Select(f => f.Characteristic)
                .Select(c =>
                {
                    var value = values[c.Code]?.DeepClone();
                    return new CharacteristicValue(c.Code, c.Name, c.Type.ToString(), c.Unit, c.DictionaryCode, value, Display(c, value, Name), c.IsSensitive);
                })
                .ToList();

            var itemTerms = inputs.Evaluation.Items.SingleOrDefault(t => t.Index == i)
                ?? throw new DomainException($"Продукт не рассчитал условия предмета {i + 1}.");
            items.Add(new ItemSnapshot(
                i, schema.AssetTypeId, schema.Code, schema.Name, item.SchemaVersionId, schema.SchemaVersion ?? 0, item.Cost, item.SupplierId,
                characteristics, values, itemTerms.Rate, itemTerms.MinAdvance, itemTerms.Commission, item.ManufacturerSubsidy, item.SubsidyBasis,
                schema.Operations ?? AssetOperationsConfiguration.Legacy(schema.Fields.Select(f => f.Characteristic.Code)),
                item.PurchasePrice, item.PurchaseCurrency, item.PurchaseExchangeRate));
        }

        var product = inputs.Product;
        return new RevisionSnapshot(
            new ApplicationRef(application.Id, application.Number, application.Date),
            new ProductRef(product.ProductId, product.ProductCode, product.ProductName, product.ProductVersionId, product.Number, product.ValidFrom, product.ValidTo),
            client,
            participants,
            suppliers,
            items,
            new TermsSnapshot(
                terms.Currency,
                terms.TermMonths,
                terms.AdvancePercent,
                terms.ScheduleType,
                terms.PaymentDay,
                signedOn,
                product.Schedule.VatPercent,
                product.Schedule.BuyoutPercent,
                terms.ScheduleType == ScheduleType.Seasonal ? product.Schedule.SeasonalCoefficients : null,
                terms.BynSettlement ? 0 : product.Contract.ExchangeRateMarkupPercent,
                product.Contract.AllocationStrategy,
                product.Contract.PenaltyRatePerDay,
                product.Contract.AgentFeePercent,
                AgentFee(participants, schedule.Financed, product.Contract.AgentFeePercent),
                BynSettlement: terms.BynSettlement,
                MonthlyInsurancePremium: terms.MonthlyInsurancePremium),
            schedule.Financed,
            (application.Extra ?? []).Select(e => new ExtraValue(e.Key, e.Value?.DeepClone())).ToList(),
            application.Files.Select(f => new FileRef(f.FileId, f.Name, f.Internal)).ToList(),
            used,
            application.Leaseback,
            application.Collateral);
    }

    /// <summary>PRD-7: the agent's fee in the contract currency, rounded once to 0.01; none without an agent.</summary>
    public static decimal? AgentFee(IReadOnlyList<ParticipantCard> participants, decimal financed, decimal percent) =>
        percent > 0 && participants.Any(p => p.Role == "Agent")
            ? Math.Round(financed * percent / 100m, 2, MidpointRounding.AwayFromZero)
            : null;

    public static string Describe(ClientComplianceStatus status) => status switch
    {
        ClientComplianceStatus.Approved => "одобрен",
        ClientComplianceStatus.Rejected => "отклонён",
        ClientComplianceStatus.ManualReview => "на ручной проверке",
        _ => "не проверен",
    };

    /// <summary>The name of a dictionary value (or of each value of a multi-dictionary), recorded as used.</summary>
    private static string? Display(CharacteristicInfo characteristic, JsonNode? value, Func<string, string, string?> name)
    {
        if (characteristic.DictionaryCode is not { } dictionary || value is null)
        {
            return null;
        }

        return value switch
        {
            JsonValue single when single.GetValueKind() == JsonValueKind.String => name(dictionary, single.GetValue<string>()) ?? single.GetValue<string>(),
            JsonArray many => string.Join(", ", many
                .OfType<JsonValue>()
                .Where(v => v.GetValueKind() == JsonValueKind.String)
                .Select(v => v.GetValue<string>())
                .Select(code => name(dictionary, code) ?? code)),
            _ => null,
        };
    }
}
