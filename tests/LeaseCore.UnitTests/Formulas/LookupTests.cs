using LeaseCore.Formulas;

namespace LeaseCore.UnitTests.Formulas;

/// <summary>FRM-10 table coefficients from reference data and FRM-9 the trace of what a formula read.</summary>
public sealed class LookupTests
{
    private static readonly LookupTable Coefficients = new(
        "asset-coef", "Коэффициент по виду техники", new Dictionary<string, decimal> { ["tractor"] = 1.2m, ["combine"] = 1.5m });

    private static readonly Dictionary<string, LookupTable> Tables = new() { [Coefficients.Code] = Coefficients };

    private static readonly VariableCatalog Catalog = new(
        [new FormulaVariable("item.assetType", FormulaType.String, "Вид"), new FormulaVariable("product.baseRate", FormulaType.Decimal, "Ставка")],
        [Coefficients]);

    [Theory]
    [InlineData("tractor", 12)]
    [InlineData("combine", 15)]
    public void Lookup_reads_the_row_by_key(string type, int expected)
    {
        var result = FormulaEngine.Evaluate(
            "[product.baseRate] * lookup('asset-coef', [item.assetType])",
            new Dictionary<string, object?> { ["product.baseRate"] = 10m, ["item.assetType"] = type },
            FormulaType.Decimal,
            Tables);

        Assert.Equal((decimal)expected, result.Value);
    }

    [Fact]
    public void Missing_row_is_an_error_not_a_default()
    {
        var result = FormulaEngine.Evaluate(
            "lookup('asset-coef', [item.assetType])", new Dictionary<string, object?> { ["item.assetType"] = "truck" }, FormulaType.Decimal, Tables);

        Assert.False(result.Succeeded);
        Assert.Contains("нет строки «truck»", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_knows_the_tables_and_wants_the_code_as_a_literal()
    {
        Assert.True(FormulaEngine.Check("[product.baseRate] * lookup('asset-coef', [item.assetType])", FormulaType.Decimal, Catalog).IsValid);
        Assert.Contains("Таблицы «nope» нет в НСИ", FormulaEngine.Check("lookup('nope', 'x')", FormulaType.Decimal, Catalog).Errors[0], StringComparison.Ordinal);
        Assert.Contains("строкой в кавычках", FormulaEngine.Check("lookup([item.assetType], 'x')", FormulaType.Decimal, Catalog).Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Tables_used_by_a_formula_are_listed()
    {
        Assert.Equal(["asset-coef", "region"], FormulaEngine.LookupTables("lookup('asset-coef', 'a') + lookup('region', 'b') + lookup('asset-coef', 'c')"));
        Assert.Empty(FormulaEngine.LookupTables("[product.baseRate] + 1"));
    }

    [Fact]
    public void Trace_lists_the_variables_and_rows_the_value_came_from()
    {
        var result = FormulaEngine.Evaluate(
            "[product.baseRate] * lookup('asset-coef', [item.assetType])",
            new Dictionary<string, object?> { ["product.baseRate"] = 10m, ["item.assetType"] = "tractor" },
            FormulaType.Decimal,
            Tables);

        Assert.Equal(
            [new FormulaInput("product.baseRate", 10m), new FormulaInput("item.assetType", "tractor"), new FormulaInput("lookup('asset-coef', 'tractor')", 1.2m)],
            result.Inputs);
    }

    [Fact]
    public void Trace_is_kept_when_a_variable_is_empty()
    {
        var result = FormulaEngine.Evaluate("[product.baseRate] + 1", new Dictionary<string, object?>(), FormulaType.Decimal);

        Assert.False(result.Succeeded);
        Assert.Equal([new FormulaInput("product.baseRate", null)], result.Inputs);
    }
}
