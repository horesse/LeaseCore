using System.Globalization;
using System.Text.RegularExpressions;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Revisions;

/// <param name="Snapshot">The revision's snapshot with the items' new rates.</param>
/// <param name="Schedule">SCH-4: lines due before the effective date kept, the rest rebuilt at the new rates.</param>
public sealed record RateChangeResult(RevisionSnapshot Snapshot, PaymentSchedule Schedule, string Basis);

/// <summary>
/// SCH-6: a floating rate follows its index. The revision stores a rate of kind «index + margin» as the expression
/// <c>[index.code] + margin</c> next to its value (FRM-8); a new index value gives the new rate, and the schedule is
/// rebuilt from the value's date as a restructuring with the same terms. Pure: no I/O.
/// </summary>
public static partial class FloatingRate
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>The margin over <paramref name="indexCode"/> when the rate follows it; <c>null</c> for any other rate.</summary>
    public static decimal? Margin(EvaluatedFormula rate, string indexCode)
    {
        ArgumentNullException.ThrowIfNull(rate);
        if (rate.Expression is null || IndexMargin().Match(rate.Expression) is not { Success: true } match
            || !string.Equals(match.Groups["code"].Value, indexCode, StringComparison.Ordinal))
        {
            return null;
        }

        return decimal.Parse(match.Groups["margin"].Value.Replace(" ", string.Empty, StringComparison.Ordinal), NumberStyles.Number, Russian);
    }

    /// <summary>Whether any item of the revision follows the index.</summary>
    public static bool Follows(RevisionSnapshot snapshot, string indexCode)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.Items.Any(i => Margin(i.Rate, indexCode) is not null);
    }

    /// <returns><c>null</c> when no item follows the index or its rate does not change.</returns>
    public static RateChangeResult? Apply(Revision latest, string indexCode, decimal indexValue, DateOnly effectiveFrom, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(latest);
        var snapshot = latest.Snapshot;
        var changed = false;
        var items = snapshot.Items.Select(item =>
        {
            if (Margin(item.Rate, indexCode) is not { } margin)
            {
                return item;
            }

            var rate = indexValue + margin;
            if (item.Rate.Value == rate)
            {
                return item;
            }

            changed = true;
            return item with { Rate = item.Rate with { Value = rate, Error = null } };
        }).ToList();
        if (!changed)
        {
            return null;
        }

        var terms = snapshot.Terms;
        var schedule = RevisionSchedule.Rebuild(
            latest.Schedule,
            RevisionKind.RateChange,
            effectiveFrom,
            items.Select(i => i.Cost).ToList(),
            new RestructuringTerms(terms.ScheduleType, terms.TermMonths, terms.PaymentDay, terms.BuyoutPercent, terms.SeasonalCoefficients, items.Select(i => i.Rate.Value ?? 0m).ToList()),
            terms.VatPercent,
            calendar);
        var before = string.Join(", ", snapshot.Items.Where(i => Margin(i.Rate, indexCode) is not null).Select(i => Percent(i.Rate.Value)).Distinct());
        var after = string.Join(", ", items.Where(i => Margin(i.Rate, indexCode) is not null).Select(i => Percent(i.Rate.Value)).Distinct());
        var basis = $"Индекс «{indexCode}» с {effectiveFrom:dd.MM.yyyy}: {Percent(indexValue)}. Ставка {before} → {after}.";
        // SCH-7: a rate change rebuilds the rest by the calculator, so a manual schedule of the base does not carry over.
        return new RateChangeResult(snapshot with { Items = items, Terms = terms with { ManualPrincipal = null } }, schedule, basis);
    }

    private static string Percent(decimal? value) => value is null ? "—" : $"{value.Value.ToString("0.####", Russian)}%";

    [GeneratedRegex(@"^\[index\.(?<code>[a-z0-9-]+)\] \+ (?<margin>-?[\d\s ]+(,\d+)?)$")]
    private static partial Regex IndexMargin();
}
