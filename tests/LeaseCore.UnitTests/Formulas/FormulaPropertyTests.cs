using CsCheck;
using LeaseCore.Formulas;

namespace LeaseCore.UnitTests.Formulas;

/// <summary>
/// Section 5 «Формулы»: whatever an author types, the engine answers with text and never throws, so a broken formula
/// reaches the user as a message and not as a 500; and the same formula on the same values gives the same answer (FRM-7).
/// </summary>
public sealed class FormulaPropertyTests
{
    private static readonly VariableCatalog Catalog = new([
        new FormulaVariable("item.chr.age", FormulaType.Decimal, "Возраст"),
        new FormulaVariable("item.chr.used", FormulaType.Boolean, "Б/у"),
        new FormulaVariable("item.chr.color", FormulaType.String, "Цвет"),
        new FormulaVariable("app.term", FormulaType.Decimal, "Срок"),
        new FormulaVariable("app.date", FormulaType.Date, "Дата заявления"),
    ]);

    /// <summary>Formula tokens glued at random: mostly nonsense, sometimes a valid formula, often an almost valid one.</summary>
    private static readonly Gen<string> Expression = Gen.OneOfConst(
            "[item.chr.age]", "[item.chr.used]", "[item.chr.color]", "[app.term]", "[app.date]", "[item.chr.weight]", "[", "]",
            "0", "1", "5", "36", "0.5", "-", "+", "*", "/", "%", ">", "<", "==", "!=", "&&", "||", "!", "(", ")", ",", "'red'", "'",
            "if(", "in(", "min(", "max(", "abs(", "round(", "year(", "monthsBetween(", "coalesce(", "sqrt(", "true", "false", " ", "\"", "#2026-01-01#")
        .Array[1, 12]
        .Select(tokens => string.Concat(tokens));

    private static readonly Gen<Dictionary<string, object?>> Values =
        from age in Gen.Int[-2, 40]
        from used in Gen.Bool
        from term in Gen.Int[0, 120]
        from color in Gen.OneOfConst("red", "green", "")
        from days in Gen.Int[0, 3_650]
        select new Dictionary<string, object?>
        {
            ["item.chr.age"] = (decimal)age,
            ["item.chr.used"] = used,
            ["item.chr.color"] = color,
            ["app.term"] = (decimal)term,
            ["app.date"] = new DateOnly(2020, 1, 1).AddDays(days),
        };

    [Fact]
    public void Check_answers_every_expression_with_text_and_never_throws()
    {
        Gen.Select(Expression, Gen.OneOfConst(FormulaType.Decimal, FormulaType.Boolean, FormulaType.String, FormulaType.Date)).Sample((expression, type) =>
        {
            var check = FormulaEngine.Check(expression, type, Catalog);
            Assert.All(check.Errors, e => Assert.False(string.IsNullOrWhiteSpace(e)));
        });
    }

    [Fact]
    public void Evaluation_either_gives_a_value_or_a_message_and_repeats_itself()
    {
        Gen.Select(Expression, Values).Sample((expression, values) =>
        {
            var first = FormulaEngine.Evaluate(expression, values);
            var second = FormulaEngine.Evaluate(expression, values);

            Assert.True(first.Succeeded || !string.IsNullOrWhiteSpace(first.Error), expression);
            Assert.Equal(first, second);
            Assert.False(first.Value is double or float, $"{expression} gave a binary floating point value");
        });
    }
}
