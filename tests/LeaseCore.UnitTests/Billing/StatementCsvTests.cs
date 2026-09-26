using LeaseCore.Billing.Payments;

namespace LeaseCore.UnitTests.Billing;

/// <summary>PAY-2: the simple CSV statement.</summary>
public sealed class StatementCsvTests
{
    [Fact]
    public void Parses_lines_by_the_header_with_decimal_commas_spaces_and_quotes()
    {
        const string csv = "﻿Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\r\n"
            + "15.10.2026;3 450,00;byn;\"ООО «Бета; Агро»\";192345678;Оплата по дог. AGRO-2026-000009;123\r\n"
            + "2026-11-14;10483.8;BYN;ИП Мельник;;Лизинговый платёж;\r\n";

        var result = StatementCsv.Parse(csv);

        Assert.Empty(result.Errors);
        Assert.Equal(2, result.Lines.Count);
        var first = result.Lines[0];
        Assert.Equal((new DateOnly(2026, 10, 15), 3_450m, "BYN", "ООО «Бета; Агро»", "192345678", "123"), (first.Date, first.Amount, first.Currency, first.Payer, first.PayerUnp, first.Document));
        Assert.Equal((10_483.80m, (string?)null, (string?)null), (result.Lines[1].Amount, result.Lines[1].PayerUnp, result.Lines[1].Document));
    }

    [Fact]
    public void Columns_may_come_in_any_order()
    {
        var result = StatementCsv.Parse("Назначение;Плательщик;Валюта;Сумма;Дата\nАванс;ООО Альфа;EUR;100.50;01.12.2026");

        Assert.Equal((new DateOnly(2026, 12, 1), 100.50m, "EUR", "Аванс"), (result.Lines[0].Date, result.Lines[0].Amount, result.Lines[0].Currency, result.Lines[0].Purpose));
    }

    [Fact]
    public void Every_bad_line_is_reported_by_its_number()
    {
        var result = StatementCsv.Parse("Дата;Сумма;Валюта;Плательщик;УНП;Назначение\n32.10.2026;100;BYN;А;;x\n01.10.2026;-5;BY;;12;x\n01.10.2026;1,005;BYN;Б;;x");

        Assert.Empty(result.Lines);
        Assert.Equal(3, result.Errors.Count);
        Assert.StartsWith("Строка 2: дата", result.Errors[0], StringComparison.Ordinal);
        Assert.Contains("сумма", result.Errors[1], StringComparison.Ordinal);
        Assert.Contains("валюта", result.Errors[1], StringComparison.Ordinal);
        Assert.Contains("УНП", result.Errors[1], StringComparison.Ordinal);
        Assert.StartsWith("Строка 4: сумма", result.Errors[2], StringComparison.Ordinal);
    }

    [Fact]
    public void A_header_without_the_required_columns_is_refused()
    {
        var result = StatementCsv.Parse("Дата;Сумма\n01.10.2026;100");

        Assert.Contains("Валюта, Плательщик, Назначение", Assert.Single(result.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_line_has_the_same_identity()
    {
        var a = StatementCsv.Parse("Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\n01.10.2026;100;BYN;А;192345678;x;7").Lines[0];
        var b = StatementCsv.Parse("Номер;Дата;Сумма;Валюта;Плательщик;УНП;Назначение\n7;2026-10-01;100,00;BYN;А;192345678;другое").Lines[0];

        Assert.Equal(a.ExternalId, b.ExternalId);
    }
}
