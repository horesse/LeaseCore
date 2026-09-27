using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Formulas;

/// <summary>
/// FRM-1: a formula of a product version with its code, name, result type and scope. All formulas are evaluated
/// for each item of an application, so <c>[item.*]</c> variables are available everywhere.
/// </summary>
public sealed record FormulaSlot(string Path, string Code, string Name, string Expression, FormulaType ResultType, string Scope = "item");

/// <summary>Data from other modules a product version refers to.</summary>
/// <param name="Tables">FRM-10: reference tables for <c>lookup()</c> on the date.</param>
public sealed record ProductReferences(
    IReadOnlyList<AssetSchemaInfo> Schemas,
    IReadOnlyList<CharacteristicInfo> ExtraFields,
    IReadOnlySet<string> Currencies,
    IReadOnlyList<LookupTable>? Tables = null);

/// <summary>
/// FRM-4 and PRD-1–3 checks of a product version. A draft is saved with problems and shows them; a version with
/// any problem, an invalid formula included, cannot be published. Problems are keyed by the path of the field.
/// </summary>
public static class ProductCheck
{
    public static IEnumerable<FormulaSlot> Formulas(ProductTerms terms, IReadOnlyList<EligibilityRule> rules)
    {
        foreach (var (path, code, name, pricing) in new[]
                 {
                     ("terms.rate", "rate", "Ставка, % годовых", terms.Rate),
                     ("terms.advance", "minAdvance", "Минимальный аванс, %", terms.Advance),
                     ("terms.commission", "commission", "Комиссия, %", terms.Commission),
                 })
        {
            if (pricing.Kind == PricingKind.Formula)
            {
                yield return new FormulaSlot($"{path}.expression", code, name, pricing.Expression ?? string.Empty, FormulaType.Decimal);
            }
        }

        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (!string.IsNullOrWhiteSpace(rule.Condition))
            {
                yield return new FormulaSlot($"rules[{i}].condition", $"{rule.Code}.condition", $"{rule.Name}: условие", rule.Condition, FormulaType.Boolean);
            }

            yield return new FormulaSlot($"rules[{i}].constraint", $"{rule.Code}.constraint", $"{rule.Name}: ограничение", rule.Constraint ?? string.Empty, FormulaType.Boolean);
        }
    }

    public static Dictionary<string, string[]> Run(
        ProductTerms terms, ApplicationForm form, IReadOnlyList<EligibilityRule> rules, ProductReferences references)
    {
        var problems = new Problems();
        CheckTerms(terms, references, problems);
        CheckForm(form, references, problems);
        CheckRules(rules, problems);

        var catalog = ProductVariables.Build(references.Schemas, references.ExtraFields, references.Tables);
        foreach (var slot in Formulas(terms, rules))
        {
            foreach (var error in FormulaEngine.Check(slot.Expression, slot.ResultType, catalog).Errors)
            {
                problems.Add(slot.Path, error);
            }
        }

        return problems.ToDictionary();
    }

    private static void CheckTerms(ProductTerms terms, ProductReferences references, Problems problems)
    {
        if (terms.AssetTypeIds.Count == 0)
        {
            problems.Add("terms.assetTypeIds", "Выберите хотя бы один вид имущества.");
        }

        var schemas = references.Schemas.ToDictionary(s => s.AssetTypeId);
        foreach (var id in terms.AssetTypeIds.Distinct())
        {
            if (!schemas.TryGetValue(id, out var schema))
            {
                problems.Add("terms.assetTypeIds", $"Вид имущества {id} не найден.");
            }
            else if (schema.SchemaVersionId is null)
            {
                problems.Add("terms.assetTypeIds", $"У вида «{schema.Name}» нет опубликованной схемы характеристик.");
            }
        }

        if (terms.ClientTypes.Count == 0)
        {
            problems.Add("terms.clientTypes", "Выберите хотя бы один тип клиента.");
        }

        if (terms.Currencies.Count == 0)
        {
            problems.Add("terms.currencies", "Выберите хотя бы одну валюту.");
        }

        foreach (var currency in terms.Currencies.Where(c => !references.Currencies.Contains(c)))
        {
            problems.Add("terms.currencies", $"Валюты {currency} нет в справочнике валют.");
        }

        if (terms.ScheduleTypes.Count == 0)
        {
            problems.Add("terms.scheduleTypes", "Выберите хотя бы один тип графика.");
        }

        if (terms.SeasonalCoefficients.Count != 12 || terms.SeasonalCoefficients.Any(c => c is < 0 or > 100))
        {
            problems.Add("terms.seasonalCoefficients", "Сезонные коэффициенты: 12 значений, по одному на месяц, от 0 до 100.");
        }
        else if (terms.ScheduleTypes.Contains(ScheduleType.Seasonal) && terms.SeasonalCoefficients.Sum() <= 0)
        {
            problems.Add("terms.seasonalCoefficients", "Хотя бы один сезонный коэффициент должен быть больше нуля.");
        }

        if (terms.BuyoutPercent < 0 || terms.BuyoutPercent + terms.AdvancePercent.Max > 100)
        {
            problems.Add("terms.buyoutPercent", "Выкупная стоимость: от 0%, вместе с наибольшим авансом не больше 100%.");
        }

        if (terms.VatPercent is < 0 or > 100)
        {
            problems.Add("terms.vatPercent", "Ставка НДС: от 0 до 100%.");
        }

        foreach (var error in ContractNumberMask.Validate(terms.ContractNumberMask))
        {
            problems.Add("terms.contractNumberMask", error);
        }

        CheckRange("terms.termMonths", terms.TermMonths, 1, 600, problems);
        if (terms.TermMonths.Min != decimal.Truncate(terms.TermMonths.Min) || terms.TermMonths.Max != decimal.Truncate(terms.TermMonths.Max))
        {
            problems.Add("terms.termMonths", "Срок задаётся целым числом месяцев.");
        }

        CheckRange("terms.advancePercent", terms.AdvancePercent, 0, 99.99m, problems);

        for (var i = 0; i < terms.Amounts.Count; i++)
        {
            var limit = terms.Amounts[i];
            if (!terms.Currencies.Contains(limit.Currency))
            {
                problems.Add($"terms.amounts[{i}].currency", $"Валюта {limit.Currency} не входит в валюты продукта.");
            }

            if (limit.Min < 0 || limit.Min > limit.Max)
            {
                problems.Add($"terms.amounts[{i}]", "Сумма: минимум не меньше нуля и не больше максимума.");
            }
        }

        if (terms.Amounts.GroupBy(a => a.Currency).Any(g => g.Count() > 1))
        {
            problems.Add("terms.amounts", "Для каждой валюты задаётся один диапазон суммы.");
        }

        CheckPricing("terms.rate", terms.Rate, problems);
        CheckPricing("terms.advance", terms.Advance, problems);
        CheckPricing("terms.commission", terms.Commission, problems);

        if (terms.ExchangeRateMarkupPercent is < -50 or > 50)
        {
            problems.Add("terms.exchangeRateMarkupPercent", "Надбавка к курсу НБ РБ: от −50 до 50%.");
        }

        if (terms.PenaltyRatePerDay is < 0 or > 10)
        {
            problems.Add("terms.penaltyRatePerDay", "Ставка пени: от 0 до 10% в день.");
        }

        if (terms.AgentFeePercent is < 0 or > 20)
        {
            problems.Add("terms.agentFeePercent", "Вознаграждение агента: от 0 до 20% суммы финансирования.");
        }
    }

    private static void CheckPricing(string path, Pricing pricing, Problems problems)
    {
        if (!Enum.IsDefined(pricing.Kind))
        {
            problems.Add(path, "Неизвестный способ расчёта.");
        }

        if (pricing.Kind == PricingKind.Fixed && pricing.Value < 0)
        {
            problems.Add($"{path}.value", "Значение не может быть отрицательным.");
        }

        if (pricing.Kind == PricingKind.IndexMargin && string.IsNullOrWhiteSpace(pricing.IndexCode))
        {
            problems.Add($"{path}.indexCode", "Укажите индекс, к которому прибавляется маржа.");
        }
    }

    private static void CheckForm(ApplicationForm form, ProductReferences references, Problems problems)
    {
        foreach (var section in Enum.GetValues<FormSection>())
        {
            var count = form.Sections.Count(s => s.Section == section);
            if (count != 1)
            {
                problems.Add("form.sections", $"Секция {section} должна быть в форме ровно один раз.");
            }
        }

        foreach (var section in form.Sections.Where(s => ApplicationForm.Mandatory.Contains(s.Section) && !(s.Enabled && s.Required)))
        {
            problems.Add("form.sections", $"Секция {section} обязательна для любого заявления: её нельзя выключить.");
        }

        var characteristics = references.ExtraFields.ToDictionary(c => c.Id);
        for (var i = 0; i < form.ExtraFields.Count; i++)
        {
            var field = form.ExtraFields[i];
            if (!characteristics.TryGetValue(field.CharacteristicId, out var characteristic))
            {
                problems.Add($"form.extraFields[{i}]", $"Характеристика {field.CharacteristicId} не найдена.");
            }
            else if (characteristic.IsArchived)
            {
                problems.Add($"form.extraFields[{i}]", $"Характеристика «{characteristic.Name}» в архиве: в новые версии её не добавить.");
            }
        }

        if (form.ExtraFields.GroupBy(f => f.CharacteristicId).Any(g => g.Count() > 1))
        {
            problems.Add("form.extraFields", "Дополнительное поле повторяется.");
        }

        if (form.ExtraFields.Count > 0 && form.Sections.Any(s => s.Section == FormSection.Extra && !s.Enabled))
        {
            problems.Add("form.sections", "Есть дополнительные поля, но секция Extra выключена.");
        }
    }

    private static void CheckRules(IReadOnlyList<EligibilityRule> rules, Problems problems)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            if (string.IsNullOrWhiteSpace(rule.Code))
            {
                problems.Add($"rules[{i}].code", "Код правила обязателен.");
            }

            if (string.IsNullOrWhiteSpace(rule.Name))
            {
                problems.Add($"rules[{i}].name", "Название правила обязательно.");
            }

            if (string.IsNullOrWhiteSpace(rule.Message))
            {
                problems.Add($"rules[{i}].message", "Текст ошибки для пользователя обязателен.");
            }
        }

        if (rules.GroupBy(r => r.Code).Any(g => g.Count() > 1))
        {
            problems.Add("rules", "Коды правил повторяются.");
        }
    }

    private static void CheckRange(string path, NumberRange range, decimal lowest, decimal highest, Problems problems)
    {
        if (range.Min < lowest || range.Max > highest)
        {
            problems.Add(path, $"Допустимые значения: от {lowest} до {highest}.");
        }

        if (range.Min > range.Max)
        {
            problems.Add(path, "Минимум больше максимума.");
        }
    }

    private sealed class Problems
    {
        private readonly Dictionary<string, List<string>> _problems = new(StringComparer.Ordinal);

        public void Add(string path, string message)
        {
            if (!_problems.TryGetValue(path, out var list))
            {
                _problems[path] = list = [];
            }

            if (!list.Contains(message))
            {
                list.Add(message);
            }
        }

        public Dictionary<string, string[]> ToDictionary() => _problems.ToDictionary(p => p.Key, p => p.Value.ToArray(), StringComparer.Ordinal);
    }
}
