using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Revisions;

/// <param name="Rates">Annual rate per item, in the order of the snapshot's items.</param>
public sealed record RestructuringTerms(
    ScheduleType Type,
    int TermMonths,
    int PaymentDay,
    decimal BuyoutPercent,
    IReadOnlyList<decimal>? SeasonalCoefficients,
    IReadOnlyList<decimal> Rates);

/// <summary>
/// SCH-4: the schedule belongs to the revision. A new revision keeps the previous revision's lines due before its
/// effective date (the advance always) and builds the rest from that date, a pure function of the previous schedule
/// and the new terms.
/// <list type="bullet">
/// <item>Restructuring: the cost left to reimburse after the inherited lines is spread over the rest of the new term
/// (<see cref="RestructuringTerms.TermMonths"/> counts from the start of the contract) with the new type, payment
/// day, rates and buyout; items share it in proportion to their cost. SCH-3 holds for the whole schedule.</item>
/// <item>Rate change (SCH-6): as a restructuring with the same terms and the new rates.</item>
/// <item>Early buyout: the cost left is due at once, on the effective date.</item>
/// <item>Termination: nothing is due after the effective date; what is left is settled outside the schedule.</item>
/// <item>The other kinds keep the previous schedule as it is.</item>
/// </list>
/// </summary>
public static class RevisionSchedule
{
    public static PaymentSchedule Rebuild(
        PaymentSchedule previous, RevisionKind kind, DateOnly effectiveFrom, IReadOnlyList<decimal> itemCosts, RestructuringTerms terms, decimal vatPercent, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(itemCosts);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(calendar);
        if (kind is not (RevisionKind.Restructuring or RevisionKind.RateChange or RevisionKind.EarlyBuyout or RevisionKind.Termination))
        {
            return previous;
        }

        var inherited = Inherited(previous, effectiveFrom);
        var remaining = previous.Financed - inherited.Where(l => l.Kind != ScheduleLineKind.Advance).Sum(l => l.Principal);
        if (kind == RevisionKind.Termination)
        {
            return Assemble(previous, inherited, [], 0m, 0m);
        }

        if (remaining <= 0 || inherited.Any(l => l.Kind == ScheduleLineKind.Buyout))
        {
            throw new DomainException($"К {effectiveFrom:dd.MM.yyyy} график предыдущей редакции уже закончился: менять нечего.");
        }

        if (kind == RevisionKind.EarlyBuyout)
        {
            var vat = Round(remaining * vatPercent / 100m);
            var line = new ScheduleLine(0, ScheduleLineKind.Buyout, calendar.NextWorkingDay(effectiveFrom), effectiveFrom, remaining, 0m, vat, remaining + vat, 0m);
            return Assemble(previous, inherited, [line], remaining, 0m);
        }

        var paid = inherited.Count(l => l.Kind == ScheduleLineKind.Lease);
        var months = terms.TermMonths - paid;
        if (months < 1)
        {
            throw new DomainValidationException(
                "График не построить.",
                new Dictionary<string, string[]> { ["terms.termMonths"] = [$"До {effectiveFrom:dd.MM.yyyy} прошло {paid} платежей: срок должен быть больше."] });
        }

        if (terms.Rates.Count != itemCosts.Count)
        {
            throw new DomainException("Ставка задаётся для каждого предмета.");
        }

        // Items share what is left in proportion to their cost, cut to cents; the remainder goes to the last one.
        var total = itemCosts.Sum();
        var parts = new decimal[itemCosts.Count];
        for (var i = 0; i < parts.Length - 1; i++)
        {
            parts[i] = Math.Floor(remaining * itemCosts[i] / total * 100m) / 100m;
        }

        parts[^1] = remaining - parts[..^1].Sum();
        var items = parts.Select((part, i) => new ScheduleItem(part, terms.Rates[i])).Where(i => i.Cost > 0).ToList();

        // The buyout stays a share of the full cost; the calculator takes it as a share of what is left.
        var buyout = Math.Min(Round(total * terms.BuyoutPercent / 100m), remaining);
        var first = FirstPayment(effectiveFrom, terms.PaymentDay, calendar);
        var rest = ScheduleCalculator.Calculate(
            new CalculateSchedule(
                previous.Currency,
                terms.Type,
                first.AddMonths(-1),
                months,
                terms.PaymentDay,
                0m,
                buyout * 100m / remaining,
                vatPercent,
                terms.SeasonalCoefficients,
                items,
                previous.Lines.FirstOrDefault(l => l.Kind == ScheduleLineKind.Lease)?.Insurance ?? 0),
            calendar);
        var lines = rest.Lines.Select(l => l.Kind == ScheduleLineKind.Lease ? l with { Number = l.Number + paid } : l).ToList();
        return Assemble(previous, inherited, lines, rest.Buyout, rest.RoundingAdjustment) with { Type = terms.Type };
    }

    /// <summary>The lines of <paramref name="previous"/> the new revision keeps: the advance and everything due before <paramref name="effectiveFrom"/>.</summary>
    public static IReadOnlyList<ScheduleLine> Inherited(PaymentSchedule previous, DateOnly effectiveFrom)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return previous.Lines.Where(l => l.Kind == ScheduleLineKind.Advance || l.Date < effectiveFrom).ToList();
    }

    /// <summary>
    /// The first planned date with the payment day (the month's last day in a short month) that falls due on or after
    /// <paramref name="from"/>. A payment day on a day off just before <paramref name="from"/> is due after it, so it is
    /// the new revision's: <see cref="Inherited"/> leaves it out, and skipping it would lose that month's payment.
    /// </summary>
    public static DateOnly FirstPayment(DateOnly from, int paymentDay, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        for (var month = from.AddMonths(-1); ; month = month.AddMonths(1))
        {
            var candidate = OnDay(month.Year, month.Month, paymentDay);
            if (calendar.NextWorkingDay(candidate) >= from)
            {
                return candidate;
            }
        }
    }

    private static DateOnly OnDay(int year, int month, int day) => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));

    private static PaymentSchedule Assemble(PaymentSchedule previous, IReadOnlyList<ScheduleLine> inherited, IReadOnlyList<ScheduleLine> added, decimal buyout, decimal adjustment)
    {
        var lines = inherited.Concat(added).ToList();
        var payments = lines.Where(l => l.Kind != ScheduleLineKind.Advance).ToList();
        var totals = new ScheduleTotals(payments.Sum(l => l.Principal), payments.Sum(l => l.Income), payments.Sum(l => l.Vat), payments.Sum(l => l.Total));
        return previous with { Buyout = buyout, Lines = lines, Totals = totals, RoundingAdjustment = adjustment };
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
