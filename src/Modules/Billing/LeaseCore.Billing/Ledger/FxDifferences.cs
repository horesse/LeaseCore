using LeaseCore.Billing.Domain;

namespace LeaseCore.Billing.Ledger;

/// <summary>A standing allocation of a payment to a charge, as the FX difference sees it.</summary>
/// <param name="PaidOn">The payment's value date.</param>
/// <param name="Amount">Put on the charge, in the contract currency.</param>
public sealed record FxAllocation(long AllocationId, long PaymentId, long ChargeId, ChargeKind Kind, int Number, DateOnly DueDate, DateOnly PaidOn, decimal Amount);

/// <summary>
/// PAY-9: one FX difference line. The charge was recognised in BYN at the NBRB rate of its due date; the money that
/// settled it came at the rate of the payment date. <see cref="Difference"/> is positive when the lessor received more
/// BYN than it recognised (income), negative when less (expense).
/// </summary>
public sealed record FxDifference(
    long AllocationId,
    long PaymentId,
    long ChargeId,
    ChargeKind Kind,
    int Number,
    DateOnly DueDate,
    DateOnly PaidOn,
    decimal Amount,
    decimal DueRate,
    decimal PaidRate,
    decimal DueByn,
    decimal PaidByn,
    decimal Difference);

/// <summary>
/// PAY-9: FX differences between the rate on the charge date and the rate on the payment date, one line per
/// allocation, in BYN. A contract in BYN has none. A payment received before the charge fell due was an advance: its
/// rate was fixed when it came in, so it makes no difference. Rates are NBRB official, without the contract's markup:
/// the markup is the lessor's price, not an exchange difference. A pure function; the rates are looked up by the
/// caller (<c>null</c> when there is none yet, and that line is left out until there is).
/// </summary>
public static class FxDifferences
{
    public static IReadOnlyList<FxDifference> Compute(string currency, IEnumerable<FxAllocation> allocations, Func<DateOnly, decimal?> rate)
    {
        ArgumentNullException.ThrowIfNull(allocations);
        ArgumentNullException.ThrowIfNull(rate);
        if (string.Equals(currency, "BYN", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var lines = new List<FxDifference>();
        foreach (var a in allocations.Where(a => a.PaidOn > a.DueDate && a.Amount != 0))
        {
            if (rate(a.DueDate) is not { } due || rate(a.PaidOn) is not { } paid)
            {
                continue;
            }

            var dueByn = Round(a.Amount * due);
            var paidByn = Round(a.Amount * paid);
            if (dueByn != paidByn)
            {
                lines.Add(new FxDifference(a.AllocationId, a.PaymentId, a.ChargeId, a.Kind, a.Number, a.DueDate, a.PaidOn, a.Amount, due, paid, dueByn, paidByn, paidByn - dueByn));
            }
        }

        return lines.OrderBy(l => l.PaidOn).ThenBy(l => l.DueDate).ThenBy(l => l.AllocationId).ToList();
    }

    /// <summary>The dates whose rates <see cref="Compute"/> needs.</summary>
    public static IReadOnlySet<DateOnly> Dates(IEnumerable<FxAllocation> allocations) =>
        allocations.Where(a => a.PaidOn > a.DueDate).SelectMany(a => new[] { a.DueDate, a.PaidOn }).ToHashSet();

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
