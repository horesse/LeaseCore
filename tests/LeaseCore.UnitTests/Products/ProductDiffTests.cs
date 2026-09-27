using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using static LeaseCore.UnitTests.Products.ProductFixtures;

namespace LeaseCore.UnitTests.Products;

/// <summary>PRD-6: the difference between two versions of a product; PRD-7 the agent's fee in the checks.</summary>
public sealed class ProductDiffTests
{
    [Fact]
    public void Same_version_has_no_changes()
    {
        var version = Draft(Product());
        version.Save(AgroTerms(), new ApplicationForm(), [OldMachineryAdvance]);

        Assert.Empty(ProductDiff.Compare(version, Draft(Product(), 2, version)));
    }

    [Fact]
    public void Changed_rate_rule_and_currency_are_listed_field_by_field()
    {
        var before = Draft(Product());
        before.Save(AgroTerms(12), new ApplicationForm(), [OldMachineryAdvance]);
        var after = Draft(Product(), 2, before);
        after.Save(
            AgroTerms(13) with { Currencies = ["EUR", "USD"], AgentFeePercent = 1.5m },
            new ApplicationForm(),
            [OldMachineryAdvance with { Constraint = "[app.advance] >= 35" }, new EligibilityRule("young", "Новая", null, "true", "—")]);

        var changes = ProductDiff.Compare(before, after).ToDictionary(c => c.Path);

        Assert.Equal(("12", "13"), (changes["terms.rate.value"].Before, changes["terms.rate.value"].After));
        Assert.Equal("[\"EUR\",\"USD\"]", changes["terms.currencies"].After);
        Assert.Equal(("0", "1.5"), (changes["terms.agentFeePercent"].Before, changes["terms.agentFeePercent"].After));
        Assert.Equal("\"[app.advance] >= 35\"", changes["rules[old_advance].constraint"].After);
        Assert.Null(changes["rules[young].name"].Before);
        Assert.DoesNotContain(changes.Keys, k => k.StartsWith("rules[old_advance].name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(21)]
    public void Agent_fee_out_of_range_blocks_publishing(decimal percent)
    {
        var problems = ProductCheck.Run(AgroTerms() with { AgentFeePercent = percent }, new ApplicationForm(), [], References);

        Assert.Contains("terms.agentFeePercent", problems.Keys);
    }
}
