using System.Text.Json.Nodes;
using LeaseCore.Origination.Domain;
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
                else if (!supplier.IsSupplier)
                {
                    errors.Add($"items[{i}].supplierId", $"«{supplier.DisplayName}» не партнёр-поставщик.");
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
            || document.ItemList.Count == 0 || document.ItemList.Any(i => i.AssetTypeId is null || i.Cost is null))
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
            document.ItemList.Select(i => new ApplicationItem(i.AssetTypeId!.Value, i.Cost!.Value, i.Characteristics)).ToList(),
            document.Extra);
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
