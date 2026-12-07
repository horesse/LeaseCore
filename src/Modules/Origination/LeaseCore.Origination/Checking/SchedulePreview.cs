using LeaseCore.Contracts.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Origination.Checking;

/// <summary>
/// APP-6: the preliminary schedule of an application, as pure functions. It is built from the form as it is on the
/// screen, saved or not, and is never stored: the contract builds its own schedule when it is concluded (CTR-1).
/// </summary>
public static class SchedulePreview
{
    /// <summary>What the schedule cannot do without: the client (the rate may depend on its type), the terms, the items' costs.</summary>
    public static void CheckInputs(ApplicationDocument document, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(errors);
        ApplicationRules.CheckAdditionalCosts(document, errors);

        if (document.Client?.PartyId is null)
        {
            errors.Add("client.partyId", "Выберите клиента: от его типа может зависеть ставка.");
        }

        var terms = document.Terms;
        if (terms?.Currency is null)
        {
            errors.Add("terms.currency", ApplicationRules.Required);
        }

        if (terms?.TermMonths is null)
        {
            errors.Add("terms.termMonths", ApplicationRules.Required);
        }

        if (terms?.AdvancePercent is null)
        {
            errors.Add("terms.advancePercent", ApplicationRules.Required);
        }

        if (terms?.ScheduleType is null)
        {
            errors.Add("terms.scheduleType", ApplicationRules.Required);
        }

        if (document.ItemList.Count == 0)
        {
            errors.Add("items", "Добавьте хотя бы один предмет лизинга.");
        }

        for (var i = 0; i < document.ItemList.Count; i++)
        {
            var item = document.ItemList[i];
            if (item.AssetTypeId is null)
            {
                errors.Add($"items[{i}].assetTypeId", ApplicationRules.Required);
            }

            if (item.Cost is null)
            {
                errors.Add($"items[{i}].cost", ApplicationRules.Required);
            }
        }
    }

    /// <summary>
    /// The schedule query for the document, with the rate the product gave each item (FRM-6). An item whose rate
    /// could not be computed is an error under its path, and then the result is <c>null</c>.
    /// </summary>
    public static CalculateSchedule? ToRequest(
        ApplicationDocument document, ProductTermsEvaluation evaluation, ScheduleSettings settings, DateOnly start, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(evaluation);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(errors);

        var items = new List<ScheduleItem>();
        for (var i = 0; i < document.ItemList.Count; i++)
        {
            var rate = evaluation.Items.SingleOrDefault(t => t.Index == i)?.Rate;
            if (rate?.Value is not { } value)
            {
                errors.Add($"items[{i}]", $"Ставка: {rate?.Error ?? "продукт её не рассчитал."}");
                continue;
            }

            items.Add(new ScheduleItem(document.ItemList[i].CostIn(document.Terms!.Currency)!.Value, value));
        }

        if (errors.Count > 0)
        {
            return null;
        }

        var terms = document.Terms!;
        return new CalculateSchedule(
            terms.Currency!,
            terms.ScheduleType!.Value,
            start,
            terms.TermMonths!.Value,
            terms.PaymentDay,
            terms.AdvancePercent!.Value,
            settings.BuyoutPercent,
            settings.VatPercent,
            settings.SeasonalCoefficients,
            items,
            terms.MonthlyInsurancePremium ?? 0);
    }

    /// <summary>
    /// Product violations do not stop the preview: the manager sees the schedule and what would stop the
    /// application at submission (APP-4). Rate errors are not repeated here: they already stop the preview.
    /// </summary>
    public static IReadOnlyList<string> Warnings(ProductTermsEvaluation evaluation)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        return evaluation.Violations
            .Where(v => !v.Message.StartsWith("Ставка:", StringComparison.Ordinal))
            .Select(v => v.Message)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}
