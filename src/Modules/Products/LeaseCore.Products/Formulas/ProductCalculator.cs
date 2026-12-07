using System.Globalization;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Formulas;

/// <summary>
/// FRM-6: applies a product version to application terms, a pure function. For each item it computes the rate,
/// the minimum advance and the commission (fixed, index + margin, or formula) and checks the eligibility rules
/// (PRD-3); for the application it checks the ranges and lists of PRD-1. Violations carry the path of the field.
/// </summary>
public static class ProductCalculator
{
    public static ProductTermsEvaluation Evaluate(
        string productCode, ProductVersion version, IReadOnlyList<AssetSchemaInfo> schemas, IReadOnlyList<CharacteristicInfo> extraFields,
        ApplicationTerms terms, IReadOnlyList<LookupTable>? tables = null)
    {
        var lookups = (tables ?? []).ToDictionary(t => t.Code, StringComparer.Ordinal);
        var product = version.Terms;
        var violations = new List<TermsViolation>();
        CheckTerms(product, terms, violations);

        var extraTypes = extraFields.ToDictionary(c => c.Code, c => c.Type, StringComparer.Ordinal);
        var application = ProductVariables.Application(productCode, product, terms, extraTypes);
        var schemasById = schemas.ToDictionary(s => s.AssetTypeId);
        var items = new List<ItemTerms>();
        var rulesByItemScope = version.Rules.ToLookup(rule =>
        {
            var expressions = $"{rule.Condition} {rule.Constraint}";
            return expressions.Contains("app.itemCount", StringComparison.Ordinal)
                && !expressions.Contains("item.", StringComparison.Ordinal);
        });
        foreach (var rule in rulesByItemScope[true])
        {
            if (CheckRule(rule, application, lookups) is { } message)
            {
                violations.Add(new TermsViolation("items", message, rule.Code));
            }
        }

        for (var i = 0; i < terms.Items.Count; i++)
        {
            var item = terms.Items[i];
            var path = $"items[{i}]";
            if (!product.AssetTypeIds.Contains(item.AssetTypeId))
            {
                violations.Add(new TermsViolation($"{path}.assetTypeId", "Этот вид имущества продукт не финансирует."));
            }

            if (item.Cost <= 0)
            {
                violations.Add(new TermsViolation($"{path}.cost", "Стоимость предмета должна быть больше нуля."));
            }

            var values = ProductVariables.Item(application, item, schemasById.GetValueOrDefault(item.AssetTypeId));
            var rate = Price("rate", product.Rate, values, terms.Indexes, lookups);
            var minAdvance = Price("minAdvance", product.Advance, values, terms.Indexes, lookups);
            var commission = Price("commission", product.Commission, values, terms.Indexes, lookups);
            items.Add(new ItemTerms(i, rate, minAdvance, commission));

            foreach (var (name, result) in new[] { ("Ставка", rate), ("Минимальный аванс", minAdvance), ("Комиссия", commission) })
            {
                if (result.Error is { } error)
                {
                    violations.Add(new TermsViolation(path, $"{name}: {error}"));
                }
            }

            if (minAdvance.Value is { } min && terms.AdvancePercent < min)
            {
                violations.Add(new TermsViolation("terms.advancePercent", $"Аванс по предмету {i + 1} должен быть не меньше {Percent(min)}."));
            }

            foreach (var rule in rulesByItemScope[false])
            {
                if (CheckRule(rule, values, lookups) is { } message)
                {
                    violations.Add(new TermsViolation(path, message, rule.Code));
                }
            }
        }

        return new ProductTermsEvaluation(items, violations, product.AgentFeePercent);
    }

    private static void CheckTerms(ProductTerms product, ApplicationTerms terms, List<TermsViolation> violations)
    {
        if (!product.ClientTypes.Contains(terms.ClientType))
        {
            violations.Add(new TermsViolation("client.type", "Продукт не предназначен для клиентов этого типа."));
        }

        if (!product.Currencies.Contains(terms.Currency))
        {
            violations.Add(new TermsViolation("terms.currency", $"Валюта продукта: {string.Join(", ", product.Currencies)}."));
        }

        if (!product.ScheduleTypes.Contains(terms.ScheduleType))
        {
            violations.Add(new TermsViolation("terms.scheduleType", "Продукт не допускает этот тип графика."));
        }

        if (terms.TermMonths < product.TermMonths.Min || terms.TermMonths > product.TermMonths.Max)
        {
            violations.Add(new TermsViolation("terms.termMonths", $"Срок: от {Number(product.TermMonths.Min)} до {Number(product.TermMonths.Max)} мес."));
        }

        if (terms.AdvancePercent < product.AdvancePercent.Min || terms.AdvancePercent > product.AdvancePercent.Max)
        {
            violations.Add(new TermsViolation(
                "terms.advancePercent", $"Аванс: от {Percent(product.AdvancePercent.Min)} до {Percent(product.AdvancePercent.Max)}."));
        }

        if (terms.Items.Count == 0)
        {
            violations.Add(new TermsViolation("items", "Добавьте хотя бы один предмет лизинга."));
        }

        var amount = ProductVariables.FinancedAmount(terms.Items.Sum(i => i.Cost), terms.AdvancePercent);
        if (product.Amounts.FirstOrDefault(a => a.Currency == terms.Currency) is { } limit && (amount < limit.Min || amount > limit.Max))
        {
            violations.Add(new TermsViolation(
                "terms.amount", $"Сумма финансирования: от {Number(limit.Min)} до {Number(limit.Max)} {limit.Currency}."));
        }
    }

    private static EvaluatedFormula Price(
        string code, Pricing pricing, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, decimal>? indexes,
        IReadOnlyDictionary<string, LookupTable> tables)
    {
        switch (pricing.Kind)
        {
            case PricingKind.Fixed:
                return new EvaluatedFormula(code, null, pricing.Value, null);

            case PricingKind.IndexMargin:
                var expression = $"[index.{pricing.IndexCode}] + {Number(pricing.Value)}";
                return indexes is not null && indexes.TryGetValue(pricing.IndexCode!, out var index)
                    ? new EvaluatedFormula(code, expression, index + pricing.Value, null, [new FormulaTrace($"index.{pricing.IndexCode}", Invariant(index))])
                    : new EvaluatedFormula(code, expression, null, $"нет значения индекса «{pricing.IndexCode}» на дату заявления.");

            default:
                var result = FormulaEngine.Evaluate(pricing.Expression ?? string.Empty, values, FormulaType.Decimal, tables);
                return new EvaluatedFormula(code, pricing.Expression, result.Value as decimal?, result.Error, ProductVariables.Trace(result.Inputs));
        }
    }

    /// <summary>The rule's message when its condition holds and its constraint does not, else <c>null</c>.</summary>
    private static string? CheckRule(EligibilityRule rule, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, LookupTable> tables)
    {
        if (!string.IsNullOrWhiteSpace(rule.Condition))
        {
            var condition = FormulaEngine.Evaluate(rule.Condition, values, FormulaType.Boolean, tables);
            if (!condition.Succeeded)
            {
                return $"Правило «{rule.Name}»: {condition.Error}";
            }

            if (condition.Value is false)
            {
                return null;
            }
        }

        var constraint = FormulaEngine.Evaluate(rule.Constraint, values, FormulaType.Boolean, tables);
        return !constraint.Succeeded
            ? $"Правило «{rule.Name}»: {constraint.Error}"
            : constraint.Value is true ? null : rule.Message;
    }

    private static string Invariant(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private static string Percent(decimal value) => $"{Number(value)}%";
}
