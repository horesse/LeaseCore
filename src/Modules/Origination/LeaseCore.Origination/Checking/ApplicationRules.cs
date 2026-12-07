using System.Text.Json.Nodes;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Origination.Checking;

/// <summary>Errors keyed by the path of the field, as the form names it: <c>items[1].characteristics.color</c>.</summary>
public sealed class FieldErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public int Count => _errors.Count;

    public void Add(string path, string message)
    {
        if (!_errors.TryGetValue(path, out var messages))
        {
            _errors[path] = messages = [];
        }

        if (!messages.Contains(message))
        {
            messages.Add(message);
        }
    }

    public bool Has(string path) => _errors.ContainsKey(path);

    public IReadOnlyDictionary<string, string[]> ToDictionary() => _errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal);
}

/// <summary>
/// APP-4, second level: the checks before an application goes to review, as pure functions over the document and
/// what other modules answered. The first level is the draft: it is saved incomplete and never checked like this.
/// </summary>
public static class ApplicationRules
{
    public const string Required = "Обязательное поле.";

    /// <summary>Required sections and fields of the product's form (PRD-2) and of the application itself (APP-2).</summary>
    public static void CheckCompleteness(ApplicationDocument document, ProductVersionSummary product, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(errors);

        if (document.Client?.PartyId is null)
        {
            errors.Add("client.partyId", "Выберите клиента.");
        }

        CheckItems(document, product, errors);
        CheckTerms(document.Terms, errors);
        CheckSecurity(document, errors);
        CheckAdditionalCosts(document, errors);
        CheckFormOptions(document, product.FormOptions, errors);

        var sections = product.Sections.ToDictionary(s => s.Section);
        if (sections.TryGetValue(ApplicationSection.Participants, out var participants) && participants.Required && document.ParticipantList.Count == 0)
        {
            errors.Add("participants", "Добавьте хотя бы одного участника.");
        }

        for (var i = 0; i < document.ParticipantList.Count; i++)
        {
            var participant = document.ParticipantList[i];
            if (participant.Role is null)
            {
                errors.Add($"participants[{i}].role", "Выберите роль участника.");
            }

            if (participant.PartyId is null)
            {
                errors.Add($"participants[{i}].partyId", "Выберите лицо.");
            }
        }

        if (sections.TryGetValue(ApplicationSection.Files, out var files) && files.Required && document.FileList.Count == 0)
        {
            errors.Add("files", "Приложите хотя бы один файл.");
        }

        foreach (var field in product.ExtraFields.Where(f => f.Required))
        {
            if (IsEmpty(document.Extra?[field.Code]))
            {
                errors.Add($"extra.{field.Code}", Required);
            }
        }
    }

    /// <summary>
    /// The client, suppliers and participants exist, are visible to the author (ORG-4) and hold the roles their place
    /// needs (PER-2): the client the client role, a supplier and an agent the partner role of that subtype.
    /// </summary>
    public static void CheckParties(ApplicationDocument document, ProductVersionSummary product, IReadOnlyList<PartySummary> parties, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(errors);
        var byId = parties.ToDictionary(p => p.Id);

        if (document.Client?.PartyId is { } clientId)
        {
            if (!byId.TryGetValue(clientId, out var client))
            {
                errors.Add("client.partyId", "Лицо не найдено или недоступно.");
            }
            else if (!client.IsClient)
            {
                errors.Add("client.partyId", $"У лица «{client.DisplayName}» нет роли «Клиент».");
            }
            else if (!product.ClientTypes.Contains((ClientType)client.Type))
            {
                errors.Add("client.partyId", "Продукт не предназначен для клиентов этого типа.");
            }
        }

        for (var i = 0; i < document.ItemList.Count; i++)
        {
            if (document.ItemList[i].SupplierId is { } supplierId)
            {
                if (!byId.TryGetValue(supplierId, out var supplier))
                {
                    errors.Add($"items[{i}].supplierId", "Лицо не найдено или недоступно.");
                }
                else if (document.Leaseback is not null ? supplierId != document.Client?.PartyId : !supplier.IsSupplier)
                {
                    errors.Add($"items[{i}].supplierId", document.Leaseback is null ? $"«{supplier.DisplayName}» не партнёр-поставщик."
                        : "При возвратном лизинге продавцом выступает сам клиент.");
                }
            }
        }

        for (var i = 0; i < document.ParticipantList.Count; i++)
        {
            var participant = document.ParticipantList[i];
            if (participant.PartyId is not { } partyId)
            {
                continue;
            }

            if (!byId.TryGetValue(partyId, out var party))
            {
                errors.Add($"participants[{i}].partyId", "Лицо не найдено или недоступно.");
            }
            else if (participant.Role == ParticipantRole.Agent && !party.IsAgent)
            {
                errors.Add($"participants[{i}].partyId", $"«{party.DisplayName}» не партнёр-агент.");
            }
            else if (partyId == document.Client?.PartyId)
            {
                errors.Add($"participants[{i}].partyId", "Клиент не может быть участником своего же заявления.");
            }
        }
    }

    private static void CheckSecurity(ApplicationDocument document, FieldErrors errors)
    {
        var files = document.FileList.Select(f => f.FileId).ToHashSet();
        if (document.Leaseback is { } leaseback)
        {
            if (leaseback.OwnershipFileId is not { } ownership || !files.Contains(ownership))
                errors.Add("leaseback.ownershipFileId", "Выберите загруженное подтверждение права собственности.");
            if (leaseback.EncumbranceFileId is not { } lien || !files.Contains(lien))
                errors.Add("leaseback.encumbranceFileId", "Выберите загруженное подтверждение об отсутствии обременения.");
            if (leaseback.ApprovalRequired && (leaseback.ApprovalFileId is not { } approval || !files.Contains(approval)))
                errors.Add("leaseback.approvalFileId", "Приложите решение о согласии на продажу.");

            var valuations = leaseback.Valuations ?? [];
            for (var index = 0; index < document.ItemList.Count; index++)
            {
                var matching = valuations.Where(v => v.ItemIndex == index).ToList();
                if (matching.Count != 1)
                {
                    errors.Add("leaseback.valuations", $"Укажите одну оценку для предмета № {index + 1}.");
                    continue;
                }
                var value = matching[0];
                if (string.IsNullOrWhiteSpace(value.InventoryNumber) || value.InventoryNumber.Length > 150
                    || value.BookValue is null or < 0 || value.MarketValue is null or <= 0
                    || value.BookValue > 1_000_000_000_000m || value.MarketValue > 1_000_000_000_000m
                    || value.ValuedOn is null || string.IsNullOrWhiteSpace(value.Valuer) || value.Valuer.Length > 300)
                    errors.Add("leaseback.valuations", $"Заполните инвентарный номер, стоимость, оценщика и дату оценки предмета № {index + 1}.");
                var basis = value.Basis switch
                {
                    LeasebackBasis.BookValue => value.BookValue,
                    LeasebackBasis.MarketDiscount when value.MarketPercent is > 0 and <= 100 => value.MarketValue * (value.MarketPercent / 100),
                    LeasebackBasis.AgreedPrice => document.ItemList[index].Cost,
                    _ => null,
                };
                if (basis is null or <= 0 || basis > value.MarketValue
                    || decimal.Round(basis.Value, 2, MidpointRounding.AwayFromZero) != document.ItemList[index].Cost)
                    errors.Add("leaseback.valuations", $"Стоимость предмета № {index + 1} должна соответствовать выбранной базе и укладываться в оценку.");
            }
            if (valuations.Any(v => v.ItemIndex < 0 || v.ItemIndex >= document.ItemList.Count))
                errors.Add("leaseback.valuations", "В заявлении осталась оценка удалённого предмета.");
        }
        foreach (var collateral in document.Collateral ?? [])
        {
            if (string.IsNullOrWhiteSpace(collateral.Name) || collateral.Name.Length > 300 || collateral.Identifier?.Length > 150
                || collateral.Value is null or <= 0 or > 1_000_000_000_000m || collateral.Value != decimal.Round(collateral.Value.Value, 2)
                || collateral.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper)
                || collateral.DocumentFileId is not { } proof || !files.Contains(proof))
                errors.Add("collateral", "Укажите наименование, оценку, валюту и документ для каждого предмета залога.");
        }
    }

    /// <summary>Everyone the application refers to, to ask Parties about in one query.</summary>
    public static IReadOnlyList<long> PartyIds(ApplicationDocument document) =>
        new[] { document.Client?.PartyId }
            .Concat(document.ItemList.Select(i => i.SupplierId))
            .Concat(document.ParticipantList.Select(p => p.PartyId))
            .OfType<long>()
            .Distinct()
            .ToList();

    /// <summary>
    /// The terms for the product check (FRM-6, PRD-3), or <c>null</c> while the document lacks what the check needs:
    /// then the missing fields are already reported by <see cref="CheckCompleteness"/>.
    /// </summary>
    public static ApplicationTerms? ToProductTerms(ApplicationDocument document, DateOnly date, PartySummary? client)
    {
        ArgumentNullException.ThrowIfNull(document);
        var terms = document.Terms;
        if (client is null || terms is not { Currency: { } currency, TermMonths: { } months, AdvancePercent: { } advance, ScheduleType: { } schedule }
            || document.ItemList.Count == 0 || document.ItemList.Any(i => i.AssetTypeId is null || i.CostIn(currency) is null or <= 0))
        {
            return null;
        }

        return new ApplicationTerms(
            date,
            (ClientType)client.Type,
            currency,
            months,
            advance,
            schedule,
            document.ItemList.Select(i => new ApplicationItem(i.AssetTypeId!.Value, i.CostIn(currency)!.Value, i.Characteristics)).ToList(),
            document.Extra);
    }

    public static void CheckAdditionalCosts(ApplicationDocument document, FieldErrors errors)
    {
        if (document.Terms?.MonthlyInsurancePremium is { } premium
            && (premium < 0 || premium > 1_000_000_000m || premium != decimal.Round(premium, 2)))
            errors.Add("terms.monthlyInsurancePremium", "Взнос указывается в валюте графика с точностью до копейки.");
        for (var index = 0; index < document.ItemList.Count; index++)
        {
            var item = document.ItemList[index];
            if (item.ManufacturerSubsidy is not { } subsidy) continue;
            if (subsidy < 0 || subsidy >= item.Cost || subsidy != decimal.Round(subsidy, 2))
                errors.Add($"items[{index}].manufacturerSubsidy", "Субсидия должна быть меньше стоимости предмета.");
            if (subsidy > 0 && (string.IsNullOrWhiteSpace(item.SubsidyBasis) || item.SubsidyBasis.Length > 300))
                errors.Add($"items[{index}].subsidyBasis", "Укажите программу или документ производителя.");
        }
    }

    public static void CheckFormOptions(ApplicationDocument document, ApplicationFormOptions? options, FieldErrors errors)
    {
        if (options is null) return;
        const string message = "Поле отключено в настройках версии продукта.";
        if (!options.MonthlyInsurancePremium && document.Terms?.MonthlyInsurancePremium is not null)
            errors.Add("terms.monthlyInsurancePremium", message);
        if (!options.BynSettlement && document.Terms?.BynSettlement == true)
            errors.Add("terms.bynSettlement", message);
        if (!options.Leaseback && document.Leaseback is not null) errors.Add("leaseback", message);
        if (!options.Collateral && document.Collateral is { Count: > 0 }) errors.Add("collateral", message);
        if (!options.ManufacturerSubsidy)
        {
            for (var index = 0; index < document.ItemList.Count; index++)
            {
                var item = document.ItemList[index];
                if (item.ManufacturerSubsidy is not null || !string.IsNullOrWhiteSpace(item.SubsidyBasis))
                    errors.Add($"items[{index}].manufacturerSubsidy", message);
            }
        }
    }

    /// <summary>PRD-3 and PRD-1 violations under the form's paths.</summary>
    public static void AddViolations(ProductTermsEvaluation evaluation, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        ArgumentNullException.ThrowIfNull(errors);
        foreach (var violation in evaluation.Violations)
        {
            errors.Add(violation.Path == "client.type" ? "client.partyId" : violation.Path, violation.Message);
        }
    }

    private static void CheckItems(ApplicationDocument document, ProductVersionSummary product, FieldErrors errors)
    {
        if (document.ItemList.Count == 0)
        {
            errors.Add("items", "Добавьте хотя бы один предмет лизинга.");
        }

        for (var i = 0; i < document.ItemList.Count; i++)
        {
            var item = document.ItemList[i];
            if (item.AssetTypeId is not { } typeId)
            {
                errors.Add($"items[{i}].assetTypeId", "Выберите вид имущества.");
            }
            else if (!product.AssetTypeIds.Contains(typeId))
            {
                errors.Add($"items[{i}].assetTypeId", "Этот вид имущества продукт не финансирует.");
            }
            else if (item.SchemaVersionId is null)
            {
                errors.Add($"items[{i}].assetTypeId", "У вида имущества нет опубликованной схемы характеристик.");
            }

            if (item.Cost is not { } cost)
            {
                errors.Add($"items[{i}].cost", Required);
            }
            else if (cost <= 0)
            {
                errors.Add($"items[{i}].cost", "Стоимость должна быть больше нуля.");
            }
            else if (decimal.Round(cost, 2) != cost)
            {
                errors.Add($"items[{i}].cost", "Стоимость указывается с точностью до копейки.");
            }
        }
    }

    private static void CheckTerms(LeaseTerms? terms, FieldErrors errors)
    {
        if (string.IsNullOrEmpty(terms?.Currency))
        {
            errors.Add("terms.currency", Required);
        }
        else if (terms.BynSettlement && terms.Currency == "BYN")
        {
            errors.Add("terms.currency", "Для валютной оговорки выберите иностранную валюту графика.");
        }

        if (terms?.TermMonths is null)
        {
            errors.Add("terms.termMonths", Required);
        }

        if (terms?.AdvancePercent is null)
        {
            errors.Add("terms.advancePercent", Required);
        }

        if (terms?.ScheduleType is null)
        {
            errors.Add("terms.scheduleType", Required);
        }

        if (terms?.PaymentDay is not { } day)
        {
            errors.Add("terms.paymentDay", Required);
        }
        else if (day is < 1 or > 28)
        {
            errors.Add("terms.paymentDay", "День платежа: от 1 до 28.");
        }
    }

    private static bool IsEmpty(JsonNode? value) => value switch
    {
        null => true,
        JsonValue v when v.TryGetValue<string>(out var text) => string.IsNullOrWhiteSpace(text),
        JsonArray array => array.Count == 0,
        _ => false,
    };
}
