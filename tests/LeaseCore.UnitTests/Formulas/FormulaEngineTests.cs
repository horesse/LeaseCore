using LeaseCore.Formulas;

namespace LeaseCore.UnitTests.Formulas;

/// <summary>FRM-3 functions, FRM-4 check on save, FRM-7 determinism, with the formulas from section 4.12.</summary>
public sealed class FormulaEngineTests
{
    private static readonly VariableCatalog Catalog = new([
        new FormulaVariable("item.chr.age", FormulaType.Decimal, "Возраст"),
        new FormulaVariable("item.chr.used", FormulaType.Boolean, "Б/у"),
        new FormulaVariable("item.chr.year", FormulaType.Decimal, "Год выпуска"),
        new FormulaVariable("item.chr.color", FormulaType.String, "Цвет"),
        new FormulaVariable("product.baseRate", FormulaType.Decimal, "Базовая ставка"),
        new FormulaVariable("app.term", FormulaType.Decimal, "Срок"),
        new FormulaVariable("app.advance", FormulaType.Decimal, "Аванс"),
        new FormulaVariable("app.date", FormulaType.Date, "Дата заявления"),
    ]);

    private static Dictionary<string, object?> Values(params (string Name, object? Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);

    [Theory]
    [InlineData(7, 30)]
    [InlineData(5, 10)]
    public void Minimum_advance_from_the_spec(int age, int expected)
    {
        var result = FormulaEngine.Evaluate("if([item.chr.age] > 5, 30, 10)", Values(("item.chr.age", (decimal)age)), FormulaType.Decimal);

        Assert.Equal((decimal)expected, result.Value);
    }

    [Fact]
    public void Rate_from_the_spec_stays_in_decimal()
    {
        var result = FormulaEngine.Evaluate(
            "[product.baseRate] + if([item.chr.used], 2, 0) + if([app.term] > 36, 1.5, 0)",
            Values(("product.baseRate", 12.1m), ("item.chr.used", true), ("app.term", 48m)),
            FormulaType.Decimal);

        Assert.Equal(15.6m, result.Value);
    }

    [Fact]
    public void Integer_division_is_decimal_not_double()
    {
        Assert.Equal(new FormulaResult(10m / 3m, null), FormulaEngine.Evaluate("10 / 3", Values(), FormulaType.Decimal));
        Assert.Equal(0.3m, FormulaEngine.Evaluate("0.1 + 0.2", Values(), FormulaType.Decimal).Value);
        Assert.Equal(3.33m, FormulaEngine.Evaluate("round(10 / 3, 2)", Values(), FormulaType.Decimal).Value);
        Assert.Equal(2.5m, FormulaEngine.Evaluate("Round(2.45, 1)", Values(), FormulaType.Decimal).Value);
    }

    [Fact]
    public void Eligibility_condition_from_the_spec()
    {
        var result = FormulaEngine.Evaluate("[item.chr.used] && [app.term] > 36", Values(("item.chr.used", true), ("app.term", 48m)), FormulaType.Boolean);

        Assert.Equal(true, result.Value);
    }

    [Fact]
    public void Computed_characteristic_uses_the_application_date_not_the_clock()
    {
        var values = Values(("app.date", new DateOnly(2026, 3, 1)), ("item.chr.year", 2019m));

        var first = FormulaEngine.Evaluate("year([app.date]) - [item.chr.year]", values, FormulaType.Decimal);
        var second = FormulaEngine.Evaluate("year([app.date]) - [item.chr.year]", values, FormulaType.Decimal);

        Assert.Equal(7m, first.Value);
        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData(2026, 1, 15, 2026, 4, 14, 2)]
    [InlineData(2026, 1, 15, 2026, 4, 15, 3)]
    [InlineData(2026, 4, 15, 2026, 1, 15, -3)]
    [InlineData(2026, 4, 15, 2026, 1, 16, -2)]
    public void MonthsBetween_counts_whole_months(int y1, int m1, int d1, int y2, int m2, int d2, int expected)
    {
        var result = FormulaEngine.Evaluate(
            "monthsBetween([a], [b])", Values(("a", new DateOnly(y1, m1, d1)), ("b", new DateOnly(y2, m2, d2))), FormulaType.Decimal);

        Assert.Equal((decimal)expected, result.Value);
    }

    [Fact]
    public void Coalesce_min_max_abs_and_in()
    {
        Assert.Equal(3m, FormulaEngine.Evaluate("coalesce([a], 3)", Values(("a", null)), FormulaType.Decimal).Value);
        Assert.Equal(2m, FormulaEngine.Evaluate("min(2, 3)", Values(), FormulaType.Decimal).Value);
        Assert.Equal(3m, FormulaEngine.Evaluate("max(2, 3)", Values(), FormulaType.Decimal).Value);
        Assert.Equal(2.5m, FormulaEngine.Evaluate("abs(-2.5)", Values(), FormulaType.Decimal).Value);
        Assert.Equal(true, FormulaEngine.Evaluate("[c] in ('red', 'blue')", Values(("c", "red")), FormulaType.Boolean).Value);
        Assert.Equal(false, FormulaEngine.Evaluate("in([c], 'red', 'blue')", Values(("c", "green")), FormulaType.Boolean).Value);
    }

    [Fact]
    public void Missing_value_is_an_error_not_a_zero()
    {
        var result = FormulaEngine.Evaluate("[item.chr.age] + 1", Values(), FormulaType.Decimal);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Division_by_zero_is_reported()
    {
        var result = FormulaEngine.Evaluate("1 / [a]", Values(("a", 0m)), FormulaType.Decimal);

        Assert.Contains("деление на ноль", result.Error);
    }

    [Theory]
    [InlineData("if([item.chr.age] > 5, 30, 10)", FormulaType.Decimal)]
    [InlineData("[item.chr.used] && [app.term] > 36", FormulaType.Boolean)]
    [InlineData("[app.advance] >= 30", FormulaType.Boolean)]
    [InlineData("year([app.date]) - [item.chr.year]", FormulaType.Decimal)]
    [InlineData("if([item.chr.color] == 'red', 'Красный', 'Другой')", FormulaType.String)]
    [InlineData("[app.date]", FormulaType.Date)]
    [InlineData("100 / ([item.chr.age] - 1)", FormulaType.Decimal)]
    public void Check_accepts_valid_formulas(string expression, FormulaType type) =>
        Assert.Empty(FormulaEngine.Check(expression, type, Catalog).Errors);

    [Theory]
    [InlineData("", "не заполнена")]
    [InlineData("1 +", "не разбирается")]
    [InlineData("[item.chr.weight] > 5", "Неизвестная переменная [item.chr.weight]")]
    [InlineData("sqrt([app.term])", "Функция «sqrt» недоступна")]
    [InlineData("[app.term] > 36", "ожидается число, получено да/нет")]
    [InlineData("if([item.chr.used], 1, 'x')", "ожидается число, получено строка")]
    [InlineData("'abc' + [app.term]", "Ошибка вычисления")]
    public void Check_rejects_invalid_formulas(string expression, string error)
    {
        var check = FormulaEngine.Check(expression, FormulaType.Decimal, Catalog);

        Assert.Contains(check.Errors, e => e.Contains(error, StringComparison.Ordinal));
    }
}
