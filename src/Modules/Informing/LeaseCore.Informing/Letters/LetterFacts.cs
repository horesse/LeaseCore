using System.Globalization;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Formulas;

namespace LeaseCore.Informing.Letters;

/// <summary>What the event of a letter says, read from the occurrence and from the contract when the letter is composed.</summary>
/// <param name="Data">What the occurrence carried (<see cref="OccurrenceData"/>).</param>
public sealed record LetterSource(
    InformingContract Contract, AccountSummary? Account, ScheduledCharge? Charge, string? ContactName, IReadOnlyDictionary<string, string> Data, DateOnly Today);

/// <summary>Keys of <see cref="LetterSource.Data"/>: invariant strings the occurrence carries beyond the contract.</summary>
public static class OccurrenceData
{
    public const string ChargeId = "chargeId";
    public const string RevisionId = "revisionId";
    public const string On = "on";
    public const string Amount = "amount";
    public const string Currency = "currency";

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Number(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The fields of an event's catalog (<see cref="EventCatalog"/>) for one letter: typed for the condition, formatted for
/// the template. A pure function of what was read.
/// </summary>
public static class LetterFacts
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly HashSet<string> Counts = new(StringComparer.Ordinal)
    {
        "contract.term", "contract.revision", "payment.number", "payment.daysLeft", "account.overdueDays",
    };

    /// <summary>The value of every field of <paramref name="definition"/>; a text with no value is empty, a missing number or date is <c>null</c>.</summary>
    public static IReadOnlyDictionary<string, object?> Values(EventDefinition definition, LetterSource source)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(source);
        var c = source.Contract;
        var all = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["contract.number"] = c.Number,
            ["contract.date"] = c.SignedOn,
            ["contract.status"] = c.Status,
            ["contract.currency"] = c.Currency,
            ["contract.cost"] = c.Cost,
            ["contract.advance"] = c.Advance,
            ["contract.financed"] = c.Financed,
            ["contract.term"] = (decimal)c.TermMonths,
            ["contract.revision"] = (decimal)c.RevisionNumber,
            ["product.name"] = c.ProductName,
            ["manager.name"] = c.ManagerName ?? string.Empty,
            ["client.name"] = c.ClientName,
            ["client.unp"] = c.ClientUnp ?? string.Empty,
            ["client.contactName"] = string.IsNullOrWhiteSpace(source.ContactName) ? c.ClientName : source.ContactName,
            ["account.overdue"] = source.Account?.Overdue ?? 0m,
            ["account.overdueDays"] = source.Account?.OverdueSince is { } since && since < source.Today ? (decimal)(source.Today.DayNumber - since.DayNumber) : 0m,
            ["account.advance"] = source.Account?.Advance ?? 0m,
            ["today"] = source.Today,
        };

        if (source.Charge is { } charge)
        {
            var toPay = Math.Max(0m, charge.Amount - charge.Paid - charge.Advance);
            all["payment.kind"] = charge.Kind.ToString();
            all["payment.number"] = (decimal)charge.Number;
            all["payment.dueDate"] = charge.Due;
            all["payment.daysLeft"] = (decimal)(charge.Due.DayNumber - source.Today.DayNumber);
            all["payment.amount"] = charge.Amount;
            all["payment.paidAmount"] = charge.Paid;
            all["payment.toPay"] = toPay;
            all["payment.paid"] = toPay == 0m;
            all["contract.endDate"] = charge.Due;
        }

        all["status.date"] = Date(source.Data, OccurrenceData.On);
        all["overdue.since"] = Date(source.Data, OccurrenceData.On);
        all["received.date"] = Date(source.Data, OccurrenceData.On);
        all["received.amount"] = source.Data.TryGetValue(OccurrenceData.Amount, out var amount)
            && decimal.TryParse(amount, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? number : null;
        all["received.currency"] = source.Data.GetValueOrDefault(OccurrenceData.Currency) ?? string.Empty;

        return definition.Fields.ToDictionary(f => f.Name, f => all.GetValueOrDefault(f.Name), StringComparer.Ordinal);
    }

    /// <summary>The fields as the letter shows them: money «1 234,50», dates «05.10.2026», statuses and kinds by name.</summary>
    public static IReadOnlyDictionary<string, string> Tags(EventDefinition definition, IReadOnlyDictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(values);
        return definition.Fields.ToDictionary(
            f => f.Name,
            f => Format(f, values.GetValueOrDefault(f.Name)),
            StringComparer.Ordinal);
    }

    public static string Format(EventField field, object? value)
    {
        ArgumentNullException.ThrowIfNull(field);
        return value switch
        {
            null => string.Empty,
            bool b => b ? "да" : "нет",
            DateOnly d => d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
            decimal n when Counts.Contains(field.Name) => n.ToString("0", Russian),
            decimal n => n.ToString("N2", Russian),
            string s when field.Options is { } options => options.FirstOrDefault(o => o.Code == s)?.Name ?? s,
            string s => s,
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }

    /// <summary>Is the condition true for these values; the error is the formula engine's when it cannot tell.</summary>
    public static (bool Holds, string? Error) Holds(string? formula, IReadOnlyDictionary<string, object?> values)
    {
        if (formula is null)
        {
            return (true, null);
        }

        var result = FormulaEngine.Evaluate(formula, values, FormulaType.Boolean);
        return result.Succeeded ? ((bool)result.Value!, null) : (false, result.Error);
    }

    private static DateOnly? Date(IReadOnlyDictionary<string, string> data, string key) =>
        data.TryGetValue(key, out var text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
