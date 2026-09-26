using System.Globalization;
using System.Text;

namespace LeaseCore.Billing.Payments;

/// <summary>A payment line of a bank statement.</summary>
/// <param name="Line">The line number in the file, from 1 (the header).</param>
public sealed record StatementLine(int Line, DateOnly Date, decimal Amount, string Currency, string Payer, string? PayerUnp, string Purpose, string? Document)
{
    /// <summary>PAY-2: the same line imported again is recognized by its date, document, payer and amount.</summary>
    public string ExternalId => string.Create(
        CultureInfo.InvariantCulture, $"{Date:yyyy-MM-dd}|{Document ?? "-"}|{PayerUnp ?? Payer}|{Amount:0.00}|{Currency}");
}

public sealed record StatementParseResult(IReadOnlyList<StatementLine> Lines, IReadOnlyList<string> Errors);

/// <summary>
/// PAY-2: the bank statement in the simple CSV format (the bank client is emulated by it). A header line, then one
/// payment per line, separated by <c>;</c> (or <c>,</c> when the header uses it), quotes allowed:
/// <code>Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер</code>
/// Dates as <c>15.10.2026</c> or <c>2026-10-15</c>, amounts with a comma or a point and spaces between thousands.
/// The columns are found by the header, in any order; УНП and Номер may be missing. A pure function: a file with an
/// error is refused whole, with every error listed by line.
/// </summary>
public static class StatementCsv
{
    public const int MaxLines = 5_000;

    private static readonly Dictionary<string, string> Columns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["дата"] = "date",
        ["date"] = "date",
        ["сумма"] = "amount",
        ["amount"] = "amount",
        ["валюта"] = "currency",
        ["currency"] = "currency",
        ["плательщик"] = "payer",
        ["payer"] = "payer",
        ["унп"] = "unp",
        ["унп плательщика"] = "unp",
        ["unp"] = "unp",
        ["назначение"] = "purpose",
        ["назначение платежа"] = "purpose",
        ["purpose"] = "purpose",
        ["номер"] = "document",
        ["номер документа"] = "document",
        ["document"] = "document",
    };

    private static readonly string[] Required = ["date", "amount", "currency", "payer", "purpose"];

    public static StatementParseResult Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var rows = text.TrimStart('﻿').Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var errors = new List<string>();
        var lines = new List<StatementLine>();
        if (rows.Length == 0 || string.IsNullOrWhiteSpace(rows[0]))
        {
            return new StatementParseResult(lines, ["Файл пуст: нужна строка заголовка и строки платежей."]);
        }

        var separator = rows[0].Contains(';', StringComparison.Ordinal) ? ';' : ',';
        var header = Split(rows[0], separator).Select(h => Columns.GetValueOrDefault(h.Trim())).ToList();
        var missing = Required.Where(r => !header.Contains(r)).ToList();
        if (missing.Count > 0)
        {
            return new StatementParseResult(lines, [$"В заголовке нет колонок: {string.Join(", ", missing.Select(Title))}. Ожидается «Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер»."]);
        }

        for (var i = 1; i < rows.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(rows[i]))
            {
                continue;
            }

            if (lines.Count + errors.Count >= MaxLines)
            {
                errors.Add($"В выписке больше {MaxLines} строк: разбейте её на части.");
                break;
            }

            var number = i + 1;
            var cells = Split(rows[i], separator);
            string? Cell(string column)
            {
                var index = header.IndexOf(column);
                var value = index >= 0 && index < cells.Count ? cells[index].Trim() : null;
                return string.IsNullOrEmpty(value) ? null : value;
            }

            var problems = new List<string>();
            var date = ParseDate(Cell("date"));
            if (date is null)
            {
                problems.Add($"дата «{Cell("date")}» не распознана");
            }

            var amount = ParseAmount(Cell("amount"));
            if (amount is not > 0 || amount != decimal.Round(amount.Value, 2))
            {
                problems.Add($"сумма «{Cell("amount")}» должна быть положительной, с точностью до копейки");
            }

            var currency = Cell("currency")?.ToUpperInvariant();
            if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
            {
                problems.Add($"валюта «{Cell("currency")}» не код ISO 4217");
            }

            var payer = Cell("payer");
            if (payer is null)
            {
                problems.Add("нет плательщика");
            }

            var unp = Cell("unp");
            if (unp is not null && (unp.Length != 9 || !unp.All(char.IsAsciiDigit)))
            {
                problems.Add($"УНП «{unp}» должен состоять из 9 цифр");
            }

            if (problems.Count > 0)
            {
                errors.Add($"Строка {number}: {string.Join("; ", problems)}.");
                continue;
            }

            lines.Add(new StatementLine(number, date!.Value, amount!.Value, currency!, payer!, unp, Cell("purpose") ?? "", Cell("document")));
        }

        if (lines.Count == 0 && errors.Count == 0)
        {
            errors.Add("В выписке нет строк платежей.");
        }

        return new StatementParseResult(lines, errors);
    }

    private static string Title(string column) => column switch
    {
        "date" => "Дата",
        "amount" => "Сумма",
        "currency" => "Валюта",
        "payer" => "Плательщик",
        _ => "Назначение",
    };

    private static DateOnly? ParseDate(string? value) =>
        DateOnly.TryParseExact(value, ["dd.MM.yyyy", "yyyy-MM-dd", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private static decimal? ParseAmount(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var normalized = new string(value.Where(c => !char.IsWhiteSpace(c) && c != ' ').ToArray()).Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ? amount : null;
    }

    /// <summary>Splits a CSV line; a quoted cell may hold the separator and doubled quotes.</summary>
    private static List<string> Split(string line, char separator)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == separator)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        cells.Add(cell.ToString());
        return cells;
    }
}
