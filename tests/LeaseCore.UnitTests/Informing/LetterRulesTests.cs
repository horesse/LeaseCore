using CsCheck;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;

namespace LeaseCore.UnitTests.Informing;

/// <summary>
/// INF-1: a subscription's condition from the builder or a formula, checked and evaluated by the formula engine, and the
/// template's tags filled in.
/// </summary>
public sealed class LetterRulesTests
{
    private static readonly EventDefinition PaymentDue = EventCatalog.For(InformingEvent.PaymentDue);

    private static Dictionary<string, object?> Values(bool paid, string status, decimal daysLeft) => new(StringComparer.Ordinal)
    {
        ["payment.paid"] = paid,
        ["contract.status"] = status,
        ["payment.daysLeft"] = daysLeft,
    };

    [Fact]
    public void Builder_lines_join_with_and_into_a_formula_the_engine_accepts()
    {
        ConditionRow[] rows = [new("payment.paid", "eq", "false"), new("contract.status", "ne", "Terminated"), new("payment.daysLeft", "le", "1,5")];

        var formula = ConditionFormula.Of(rows, null, PaymentDue);

        Assert.Equal("([payment.paid] = false) and ([contract.status] != 'Terminated') and ([payment.daysLeft] <= 1.5)", formula);
        Assert.Empty(ConditionFormula.Check(rows, null, PaymentDue));
        Assert.Equal(
            "Платёж оплачен (с учётом аванса): нет; Статус договора не равно Расторгнут; Дней до срока (после срока меньше нуля) не больше 1,5",
            ConditionFormula.Describe(rows, null, PaymentDue));
    }

    [Fact]
    public void Formula_mode_wins_over_the_builder_lines()
    {
        Assert.Equal("[payment.daysLeft] < 0", ConditionFormula.Of([new("payment.paid", "eq", "true")], "  [payment.daysLeft] < 0 ", PaymentDue));
        Assert.Null(ConditionFormula.Of([], null, PaymentDue));
    }

    [Fact]
    public void Check_names_the_wrong_line_and_the_wrong_formula()
    {
        var lines = ConditionFormula.Check([new("payment.paid", "eq", "false"), new("payment.amount", "gt", "много"), new("nope", "eq", "1")], null, PaymentDue);
        Assert.Equal(["conditions[1]", "conditions[2]"], lines.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("нужно число", lines["conditions[1]"][0], StringComparison.Ordinal);

        var formula = ConditionFormula.Check([], "[payment.amount] + 1", PaymentDue);
        Assert.Equal(["formula"], formula.Keys);
    }

    [Fact]
    public void Remind_one_day_before_unless_paid_holds_only_for_an_unpaid_payment_of_a_live_contract()
    {
        var formula = ConditionFormula.Of([.. PaymentDue.DefaultConditions.Select(d => new ConditionRow(d.Field, d.Op, d.Value))], null, PaymentDue);

        Assert.Equal((true, null), LetterFacts.Holds(formula, Values(false, "Active", 1)));
        Assert.False(LetterFacts.Holds(formula, Values(true, "Active", 1)).Holds);
        Assert.False(LetterFacts.Holds(formula, Values(false, "Terminated", 1)).Holds);
        Assert.Equal((true, null), LetterFacts.Holds(null, Values(true, "Terminated", 1)));
    }

    [Fact]
    public void Missing_value_fails_the_condition_with_an_error_rather_than_sending()
    {
        var (holds, error) = LetterFacts.Holds("[payment.paid] = false", new Dictionary<string, object?>(StringComparer.Ordinal) { ["payment.paid"] = null });

        Assert.False(holds);
        Assert.NotNull(error);
    }

    [Fact]
    public void Builder_condition_agrees_with_the_same_comparison_in_CSharp()
    {
        var gen =
            from op in Gen.OneOfConst("eq", "ne", "gt", "ge", "lt", "le")
            from threshold in Gen.Int[-30, 30]
            from daysLeft in Gen.Int[-30, 30]
            select (Op: op, Threshold: threshold, DaysLeft: daysLeft);

        gen.Sample(c =>
        {
            var formula = ConditionFormula.Of([new("payment.daysLeft", c.Op, c.Threshold.ToString(System.Globalization.CultureInfo.InvariantCulture))], null, PaymentDue);
            var expected = c.Op switch
            {
                "eq" => c.DaysLeft == c.Threshold,
                "ne" => c.DaysLeft != c.Threshold,
                "gt" => c.DaysLeft > c.Threshold,
                "ge" => c.DaysLeft >= c.Threshold,
                "lt" => c.DaysLeft < c.Threshold,
                _ => c.DaysLeft <= c.Threshold,
            };

            Assert.Equal((expected, (string?)null), LetterFacts.Holds(formula, Values(false, "Active", c.DaysLeft)));
        });
    }

    [Fact]
    public void Tags_are_found_once_each_and_unknown_ones_are_named()
    {
        Assert.Equal(["contract.number", "client.contactName"], TemplateText.Tags("{{contract.number}} {{ client.contactName }} {{contract.number}} {{1bad}}"));
        Assert.Equal(["contract.nuber"], TemplateText.Unknown("{{contract.nuber}}", "{{contract.number}}", EventCatalog.AllTags));
    }

    [Fact]
    public void Render_fills_every_tag_and_leaves_no_braces_for_known_values()
    {
        var gen =
            from names in Gen.String[Gen.Char['a', 'z'], 1, 8].HashSet[1, 6]
            from texts in Gen.String[Gen.Char['а', 'я'], 0, 10].Array[names.Count + 1]
            select (Names: names.Select(n => "tag." + n).ToList(), Texts: texts);

        gen.Sample(c =>
        {
            var template = string.Concat(c.Names.Select((n, i) => c.Texts[i] + "{{" + n + "}}")) + c.Texts[^1];
            var values = c.Names.ToDictionary(n => n, n => $"<{n}>", StringComparer.Ordinal);

            var text = TemplateText.Render(template, values);

            Assert.DoesNotContain("{{", text, StringComparison.Ordinal);
            Assert.All(c.Names, n => Assert.Contains($"<{n}>", text, StringComparison.Ordinal));
            Assert.Equal(c.Names, TemplateText.Tags(template));
        });
    }

    [Fact]
    public void Html_escapes_the_text_and_keeps_paragraphs_and_line_breaks()
    {
        var html = TemplateText.Html("Здравствуйте, <ООО \"Ромашка\">!\n\nДоговор Д-1\nот 01.10.2026");

        Assert.Contains("<p>Здравствуйте, &lt;ООО &quot;Ромашка&quot;&gt;!</p><p>Договор Д-1<br>от 01.10.2026</p>", html, StringComparison.Ordinal);
    }
}
