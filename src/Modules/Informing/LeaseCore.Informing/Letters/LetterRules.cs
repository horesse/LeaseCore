using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using LeaseCore.Formulas;
using LeaseCore.Informing.Domain;

namespace LeaseCore.Informing.Letters;

/// <summary>
/// The condition of a subscription as a formula of the formula engine (FRM, NCalc): the builder's lines joined with
/// «and», or the formula written by hand. No condition means every occurrence gets a letter.
/// </summary>
public static class ConditionFormula
{
    public static readonly IReadOnlyDictionary<string, string> Operators = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["eq"] = "=",
        ["ne"] = "!=",
        ["gt"] = ">",
        ["ge"] = ">=",
        ["lt"] = "<",
        ["le"] = "<=",
    };

    private static readonly Dictionary<string, string> OperatorNames = new(StringComparer.Ordinal)
    {
        ["eq"] = "равно",
        ["ne"] = "не равно",
        ["gt"] = "больше",
        ["ge"] = "не меньше",
        ["lt"] = "меньше",
        ["le"] = "не больше",
    };

    /// <summary>The formula the subscription is checked with, or <c>null</c> when it has no condition.</summary>
    public static string? Of(IReadOnlyList<ConditionRow> rows, string? formula, EventDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!string.IsNullOrWhiteSpace(formula))
        {
            return formula.Trim();
        }

        return rows.Count == 0 ? null : string.Join(" and ", rows.Select(r => $"({Line(r, definition)})"));
    }

    /// <summary>The errors of the builder's lines and of the resulting formula, keyed as the form names its fields.</summary>
    public static IReadOnlyDictionary<string, string[]> Check(IReadOnlyList<ConditionRow> rows, string? formula, EventDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(definition);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(formula))
        {
            for (var i = 0; i < rows.Count; i++)
            {
                try
                {
                    Line(rows[i], definition);
                }
                catch (FormatException e)
                {
                    errors[$"conditions[{i}]"] = [e.Message];
                }
            }

            if (errors.Count > 0)
            {
                return errors;
            }
        }

        if (Of(rows, formula, definition) is { } text && FormulaEngine.Check(text, FormulaType.Boolean, definition.Variables) is { IsValid: false } check)
        {
            errors[string.IsNullOrWhiteSpace(formula) ? "conditions" : "formula"] = [.. check.Errors];
        }

        return errors;
    }

    /// <summary>The condition as a person reads it: «Платёж оплачен (с учётом аванса): нет; Статус договора: не равно Расторгнут».</summary>
    public static string Describe(IReadOnlyList<ConditionRow> rows, string? formula, EventDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(definition);
        if (!string.IsNullOrWhiteSpace(formula))
        {
            return formula.Trim();
        }

        return string.Join("; ", rows.Select(r =>
        {
            var field = definition.Fields.FirstOrDefault(f => f.Name == r.Field);
            if (field is null)
            {
                return r.Field;
            }

            var value = field.Type switch
            {
                FormulaType.Boolean => r.Value == "true" ? "да" : "нет",
                _ => field.Options?.FirstOrDefault(o => o.Code == r.Value)?.Name ?? r.Value,
            };
            return field.Type == FormulaType.Boolean && r.Op == "eq"
                ? $"{field.Label}: {value}"
                : $"{field.Label} {OperatorNames.GetValueOrDefault(r.Op, r.Op)} {value}";
        }));
    }

    private static string Line(ConditionRow row, EventDefinition definition)
    {
        var field = definition.Fields.FirstOrDefault(f => f.Name == row.Field)
            ?? throw new FormatException($"Поля «{row.Field}» нет у события «{definition.Name}».");
        if (!Operators.TryGetValue(row.Op, out var op))
        {
            throw new FormatException($"Неизвестное сравнение «{row.Op}».");
        }

        var value = row.Value?.Trim() ?? string.Empty;
        switch (field.Type)
        {
            case FormulaType.Boolean:
                if (row.Op is not ("eq" or "ne") || value is not ("true" or "false"))
                {
                    throw new FormatException($"«{field.Label}»: выберите да или нет.");
                }

                return $"[{field.Name}] {op} {value}";
            case FormulaType.Decimal:
                if (!decimal.TryParse(value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                {
                    throw new FormatException($"«{field.Label}»: нужно число.");
                }

                return $"[{field.Name}] {op} {number.ToString(CultureInfo.InvariantCulture)}";
            case FormulaType.String:
                if (row.Op is not ("eq" or "ne"))
                {
                    throw new FormatException($"«{field.Label}»: строку можно только сравнить на равенство.");
                }

                if (field.Options is { } options && options.All(o => o.Code != value))
                {
                    throw new FormatException($"«{field.Label}»: выберите значение из списка.");
                }

                return $"[{field.Name}] {op} '{value.Replace("'", "\\'", StringComparison.Ordinal)}'";
            default:
                throw new FormatException($"«{field.Label}»: даты сравниваются только в формуле.");
        }
    }
}

/// <summary>Tags <c>{{name}}</c> of a letter template: which are used, and the text with them filled in.</summary>
public static partial class TemplateText
{
    /// <summary>The tags of the text, in order, each once.</summary>
    public static IReadOnlyList<string> Tags(string? text) =>
        string.IsNullOrEmpty(text) ? [] : TagPattern().Matches(text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Tags of the subject and the body that are not in <paramref name="known"/>.</summary>
    public static IReadOnlyList<string> Unknown(string subject, string body, IReadOnlySet<string> known) =>
        Tags(subject).Concat(Tags(body)).Distinct(StringComparer.Ordinal).Where(t => !known.Contains(t)).ToList();

    /// <summary>Fills the tags; a tag with no value gives an empty string.</summary>
    public static string Render(string text, IReadOnlyDictionary<string, string> values) =>
        TagPattern().Replace(text, m => values.GetValueOrDefault(m.Groups[1].Value) ?? string.Empty);

    /// <summary>The letter's text as HTML: escaped, a blank line starts a paragraph, a line break stays a break.</summary>
    public static string Html(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var html = new StringBuilder("<!doctype html><html><body style=\"font-family:Arial,sans-serif;font-size:14px;line-height:1.5;color:#09090b\">");
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            html.Append("<p>").Append(string.Join("<br>", paragraph.Split('\n').Select(WebUtility.HtmlEncode))).Append("</p>");
        }

        return html.Append("</body></html>").ToString();
    }

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9_.]*)\s*\}\}")]
    private static partial Regex TagPattern();
}

/// <summary>
/// When letters go: the send date of a dated event, moved off days off, and the next batch window. Pure functions of
/// the calendar and the clock.
/// </summary>
public static class SendCalendar
{
    /// <summary>Is <paramref name="day"/> a working day: a weekday that is no holiday, or a weekend made working (REF-3).</summary>
    public static bool IsWorkingDay(DateOnly day, IReadOnlySet<DateOnly> holidays, IReadOnlySet<DateOnly> workingWeekends)
    {
        ArgumentNullException.ThrowIfNull(holidays);
        ArgumentNullException.ThrowIfNull(workingWeekends);
        return day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? workingWeekends.Contains(day) : !holidays.Contains(day);
    }

    /// <summary>
    /// The day a letter of a dated event goes: <paramref name="eventDate"/> plus <paramref name="offsetDays"/> plus the
    /// repeats, moved to the working day before it when <paramref name="workingDaysOnly"/>.
    /// </summary>
    public static DateOnly SendDate(DateOnly eventDate, int offsetDays, int repeat, int? repeatEveryDays, bool workingDaysOnly, Func<DateOnly, bool> isWorkingDay)
    {
        ArgumentNullException.ThrowIfNull(isWorkingDay);
        var day = eventDate.AddDays(offsetDays + (repeat * (repeatEveryDays ?? 0)));
        if (!workingDaysOnly)
        {
            return day;
        }

        for (var i = 0; i < 31 && !isWorkingDay(day); i++)
        {
            day = day.AddDays(-1);
        }

        return day;
    }

    /// <summary>
    /// The first batch at or after <paramref name="notBefore"/>: the next of <paramref name="batchTimes"/> (local times of
    /// <paramref name="zone"/>), on a working day when <paramref name="skipDaysOff"/>. Without batch times a letter goes at once.
    /// </summary>
    public static DateTimeOffset NextBatch(
        DateTimeOffset notBefore, IReadOnlyList<TimeOnly> batchTimes, TimeZoneInfo zone, bool skipDaysOff, Func<DateOnly, bool> isWorkingDay)
    {
        ArgumentNullException.ThrowIfNull(batchTimes);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(isWorkingDay);
        if (batchTimes.Count == 0)
        {
            return notBefore;
        }

        var local = TimeZoneInfo.ConvertTime(notBefore, zone);
        var day = DateOnly.FromDateTime(local.DateTime);
        for (var i = 0; i < 60; i++, day = day.AddDays(1))
        {
            if (skipDaysOff && !isWorkingDay(day))
            {
                continue;
            }

            foreach (var time in batchTimes.Order())
            {
                var at = day.ToDateTime(time, DateTimeKind.Unspecified);
                var candidate = new DateTimeOffset(at, zone.GetUtcOffset(at));
                if (candidate >= notBefore)
                {
                    return candidate;
                }
            }
        }

        return notBefore;
    }

    /// <summary>The time zone of the settings; a zone the system does not know falls back to Minsk time (UTC+3, no daylight saving).</summary>
    public static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.CreateCustomTimeZone("UTC+03", TimeSpan.FromHours(3), "UTC+03", "UTC+03");

    public static IReadOnlyList<TimeOnly> Times(IEnumerable<string> batchTimes) =>
        batchTimes.Select(t => TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture)).Order().ToList();

    /// <summary>
    /// Design I7, «Тихие часы»: <paramref name="at"/> when it falls outside [<paramref name="from"/>, <paramref name="to"/>)
    /// in <paramref name="zone"/>, else the end of that window. The window crosses midnight when <paramref name="from"/> is
    /// later than <paramref name="to"/> (21:00–08:00); an empty window (equal times) changes nothing.
    /// </summary>
    public static DateTimeOffset AfterQuietHours(DateTimeOffset at, TimeOnly from, TimeOnly to, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (from == to)
        {
            return at;
        }

        var local = TimeZoneInfo.ConvertTime(at, zone);
        var day = DateOnly.FromDateTime(local.DateTime);
        var time = TimeOnly.FromDateTime(local.DateTime);
        DateOnly? endDay = from < to
            ? (time >= from && time < to ? day : null)
            : time >= from ? day.AddDays(1) : time < to ? day : null;
        if (endDay is not { } end)
        {
            return at;
        }

        var wall = end.ToDateTime(to, DateTimeKind.Unspecified);
        return new DateTimeOffset(wall, zone.GetUtcOffset(wall));
    }
}
