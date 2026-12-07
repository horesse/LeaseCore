using System.Text.Json.Nodes;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using static LeaseCore.UnitTests.Products.ProductFixtures;

namespace LeaseCore.UnitTests.Products;

/// <summary>FRM-6: rate, minimum advance and commission per item, PRD-1 ranges and PRD-3 rules; FRM-8 keeps the expression.</summary>
public sealed class ProductCalculatorTests
{
    private static readonly DateOnly Date = new(2026, 3, 1);

    private static ProductVersion Published(ProductTerms terms, params EligibilityRule[] rules)
    {
        var version = Draft(Product());
        version.Save(terms, new ApplicationForm(), rules);
        version.Publish(new DateOnly(2026, 1, 1), null, [], DateTimeOffset.UnixEpoch);
        return version;
    }

    private static ApplicationTerms Terms(decimal advance, params ApplicationItem[] items) =>
        new(Date, ClientType.Organization, "EUR", 36, advance, ScheduleType.Seasonal, items);

    private static ApplicationItem Tractor(int age, bool used = true, decimal cost = 100_000) =>
        new(SpecialMachinery, cost, new JsonObject { ["color"] = "green", ["age"] = age, ["used"] = used });

    private static ProductTermsEvaluation Evaluate(ProductVersion version, ApplicationTerms terms) =>
        ProductCalculator.Evaluate("agro", version, [Machinery], [], terms);

    [Fact]
    public void E2_rule_old_machinery_needs_thirty_percent_advance()
    {
        var version = Published(AgroTerms(), OldMachineryAdvance);

        var old = Evaluate(version, Terms(20, Tractor(7)));
        var enough = Evaluate(version, Terms(30, Tractor(7)));
        var young = Evaluate(version, Terms(20, Tractor(3)));

        var violation = Assert.Single(old.Violations);
        Assert.Equal(("items[0]", "old_advance"), (violation.Path, violation.Rule));
        Assert.Equal(OldMachineryAdvance.Message, violation.Message);
        Assert.True(enough.IsEligible);
        Assert.True(young.IsEligible);
    }

    [Fact]
    public void Object_count_rule_checks_the_application_once()
    {
        var maximum = new EligibilityRule("fleet_size", "Размер партии", null,
            "[app.itemCount] >= 2 and [app.itemCount] <= 20", "Допустимо от 2 до 20 предметов.");
        var version = Published(AgroTerms(), maximum);
        var twenty = Enumerable.Range(0, 20).Select(_ => Tractor(2, cost: 15_000)).ToArray();

        Assert.True(Evaluate(version, Terms(20, twenty)).IsEligible);
        var failed = Evaluate(version, Terms(20, [.. twenty, twenty[0]]));
        var violation = Assert.Single(failed.Violations, v => v.Rule == maximum.Code);
        Assert.Equal("items", violation.Path);
    }

    [Fact]
    public void Rate_formula_from_the_spec_is_computed_per_item_and_keeps_its_expression()
    {
        const string expression = "[product.baseRate] + if([item.chr.used], 2, 0) + if([app.term] > 36, 1.5, 0)";
        var version = Published(AgroTerms(12.25m) with { Rate = new Pricing(PricingKind.Formula, 12.25m, Expression: expression) });

        var result = Evaluate(version, Terms(20, Tractor(3, used: true), Tractor(3, used: false)) with { TermMonths = 48 });

        Assert.True(result.IsEligible);
        Assert.Equal([15.75m, 13.75m], result.Items.Select(i => i.Rate.Value));
        Assert.All(result.Items, i => Assert.Equal(expression, i.Rate.Expression));
        Assert.Equal(new EvaluatedFormula("commission", null, 0m, null), result.Items[0].Commission);
    }

    [Fact]
    public void Minimum_advance_formula_is_enforced()
    {
        var version = Published(AgroTerms() with { Advance = new Pricing(PricingKind.Formula, 10, Expression: "if([item.chr.age] > 5, 30, 10)") });

        var result = Evaluate(version, Terms(20, Tractor(3), Tractor(8)));

        Assert.Equal([10m, 30m], result.Items.Select(i => i.MinAdvance.Value));
        Assert.Equal("terms.advancePercent", Assert.Single(result.Violations).Path);
    }

    [Fact]
    public void Index_plus_margin_needs_the_index_value()
    {
        var version = Published(AgroTerms() with { Rate = new Pricing(PricingKind.IndexMargin, 3, IndexCode: "refinancing") });

        var without = Evaluate(version, Terms(20, Tractor(3)));
        var with = Evaluate(version, Terms(20, Tractor(3)) with { Indexes = new Dictionary<string, decimal> { ["refinancing"] = 9.5m } });

        Assert.Contains("refinancing", Assert.Single(without.Violations).Message);
        Assert.Equal(12.5m, with.Items[0].Rate.Value);
    }

    [Fact]
    public void Ranges_and_lists_of_the_product_are_checked_by_path()
    {
        var version = Published(AgroTerms() with { ClientTypes = [ClientType.Entrepreneur, ClientType.Organization] });

        var result = Evaluate(version, new ApplicationTerms(
            Date, ClientType.Individual, "USD", 72, 60, ScheduleType.Annuity, [new ApplicationItem(999, 5_000, null)]));

        Assert.Equal(
            ["client.type", "terms.currency", "terms.scheduleType", "terms.termMonths", "terms.advancePercent", "items[0].assetTypeId"],
            result.Violations.Select(v => v.Path));
    }

    [Fact]
    public void Financed_amount_limit_uses_cost_less_advance()
    {
        var version = Published(AgroTerms());

        var tooSmall = Evaluate(version, Terms(20, Tractor(3, cost: 12_000)));
        var fits = Evaluate(version, Terms(20, Tractor(3, cost: 12_500)));

        Assert.Equal("terms.amount", Assert.Single(tooSmall.Violations).Path);
        Assert.True(fits.IsEligible);
    }

    [Fact]
    public void Missing_characteristic_in_a_rule_is_a_readable_violation()
    {
        var version = Published(AgroTerms(), OldMachineryAdvance);

        var result = Evaluate(version, Terms(20, new ApplicationItem(SpecialMachinery, 100_000, new JsonObject())));

        var message = Assert.Single(result.Violations).Message;
        Assert.Contains("Старая техника", message);
        Assert.Contains("[item.chr.age]", message);
    }
}
