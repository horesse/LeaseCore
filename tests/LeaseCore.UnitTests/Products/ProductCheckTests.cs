using LeaseCore.Catalog.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using static LeaseCore.UnitTests.Products.ProductFixtures;

namespace LeaseCore.UnitTests.Products;

/// <summary>FRM-1, FRM-2 and FRM-4 on a product version, PRD-1–3 consistency checks.</summary>
public sealed class ProductCheckTests
{
    [Fact]
    public void Valid_version_has_no_problems()
    {
        var terms = AgroTerms() with { Advance = new Pricing(PricingKind.Formula, 10, Expression: "if([item.chr.age] > 5, 30, [product.baseAdvance])") };

        var problems = ProductCheck.Run(terms, new ApplicationForm(), [OldMachineryAdvance], References);

        Assert.Empty(problems);
    }

    [Fact]
    public void Catalog_is_built_from_the_schemas_and_extra_fields()
    {
        var catalog = ProductVariables.Build([Machinery], [Region]);

        Assert.True(catalog.TryGet("item.chr.age", out var age));
        Assert.Equal(LeaseCore.Formulas.FormulaType.Decimal, age.Type);
        Assert.True(catalog.TryGet("item.chr.used", out var used));
        Assert.Equal(LeaseCore.Formulas.FormulaType.Boolean, used.Type);
        Assert.True(catalog.TryGet("item.chr.color", out _));
        Assert.True(catalog.TryGet("app.chr.region", out _));
        Assert.True(catalog.TryGet("client.type", out _));
        Assert.True(catalog.TryGet("product.baseRate", out _));
    }

    [Fact]
    public void Variables_say_where_their_values_come_from()
    {
        var variables = ProductVariables.Describe([Machinery], [Region]);

        var age = Assert.Single(variables, v => v.Name == "item.chr.age");
        var region = Assert.Single(variables, v => v.Name == "app.chr.region");
        Assert.Equal(VariableGroup.Item, age.Group);
        Assert.StartsWith("Заявление › Предметы › «", age.Source, StringComparison.Ordinal);
        Assert.Contains($"«{Machinery.Name}»", age.Source, StringComparison.Ordinal);
        Assert.Equal(VariableGroup.Application, region.Group);
        Assert.Equal("База ставки", Assert.Single(variables, v => v.Name == "product.baseRate").Label);
        Assert.Equal(variables.Count, variables.Select(v => v.Name).Distinct().Count());
    }

    [Fact]
    public void Invalid_formulas_are_reported_by_path()
    {
        var terms = AgroTerms() with { Rate = new Pricing(PricingKind.Formula, 12, Expression: "[product.baseRate] + sqrt(4)") };
        EligibilityRule[] rules =
        [
            OldMachineryAdvance with { Condition = "[item.chr.weight] > 5" },
            OldMachineryAdvance with { Code = "second", Constraint = "[app.advance] + 30" },
        ];

        var problems = ProductCheck.Run(terms, new ApplicationForm(), rules, References);

        Assert.Contains("sqrt", Assert.Single(problems["terms.rate.expression"]));
        Assert.Contains("[item.chr.weight]", Assert.Single(problems["rules[0].condition"]));
        Assert.Contains("ожидается да/нет", Assert.Single(problems["rules[1].constraint"]));
    }

    [Fact]
    public void Formulas_list_code_type_and_path()
    {
        var terms = AgroTerms() with { Rate = new Pricing(PricingKind.Formula, 12, Expression: "[product.baseRate] + 1") };

        var formulas = ProductCheck.Formulas(terms, [OldMachineryAdvance]).ToList();

        Assert.Equal(["terms.rate.expression", "rules[0].condition", "rules[0].constraint"], formulas.Select(f => f.Path));
        Assert.Equal(["rate", "old_advance.condition", "old_advance.constraint"], formulas.Select(f => f.Code));
    }

    [Fact]
    public void Terms_form_and_references_are_checked()
    {
        var draftSchema = Machinery with { AssetTypeId = 11, Name = "Черновой вид", SchemaVersionId = null, SchemaVersion = null };
        var archived = Characteristic(9, "old", CharacteristicKind.String) with { IsArchived = true };
        var references = new ProductReferences([Machinery, draftSchema], [archived], References.Currencies);
        var terms = AgroTerms() with
        {
            AssetTypeIds = [SpecialMachinery, 11, 404],
            Currencies = ["EUR", "XXX"],
            TermMonths = new NumberRange(60, 12),
            Amounts = [new AmountLimit("USD", 1, 2)],
            Rate = new Pricing(PricingKind.IndexMargin, 3),
        };
        var form = new ApplicationForm
        {
            Sections = [.. new ApplicationForm().Sections.Select(s => s.Section == FormSection.Items ? s with { Enabled = false } : s)],
            ExtraFields = [new ExtraField(9, "old", 1, false, null)],
        };

        var problems = ProductCheck.Run(terms, form, [], references);

        Assert.Equal(2, problems["terms.assetTypeIds"].Length);
        Assert.Contains("XXX", Assert.Single(problems["terms.currencies"]));
        Assert.Contains("Минимум больше максимума.", problems["terms.termMonths"]);
        Assert.True(problems.ContainsKey("terms.amounts[0].currency"));
        Assert.True(problems.ContainsKey("terms.rate.indexCode"));
        Assert.True(problems.ContainsKey("form.extraFields[0]"));
        Assert.Contains(problems["form.sections"], p => p.Contains("Items", StringComparison.Ordinal));
        Assert.Contains(problems["form.sections"], p => p.Contains("Extra", StringComparison.Ordinal));
    }
}
