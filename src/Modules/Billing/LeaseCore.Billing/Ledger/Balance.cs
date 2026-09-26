using LeaseCore.Billing.Domain;

namespace LeaseCore.Billing.Ledger;

/// <summary>A live charge (penalties included) as the balance sees it.</summary>
public sealed record BalanceCharge(long Id, ChargeKind Kind, DateOnly Due, decimal Amount);

/// <summary>An allocation row, reversals included: a reversal cancels its original in any sum.</summary>
public sealed record BalanceAllocation(DateOnly Date, long ChargeId, decimal Amount);

/// <summary>A live payment bound to the account and converted.</summary>
public sealed record BalancePayment(DateOnly Date, decimal ContractAmount, decimal BynAmount);

/// <summary>PAY-8: the state of a charge on the date.</summary>
public enum ChargeState
{
    /// <summary>Paid in full.</summary>
    Paid = 1,

    /// <summary>Falls due later.</summary>
    Future,

    /// <summary>Falls due on the date.</summary>
    Due,

    /// <summary>Was due before the date and is not paid in full.</summary>
    Overdue,
}

public sealed record ChargeOnDate(long Id, decimal Paid, decimal Outstanding, ChargeState State);

/// <summary>
/// PAY-8: a contract account on a date, in the contract currency. <see cref="Charged"/>: charges due by the date,
/// penalties included; <see cref="Paid"/>: payments received by the date (<see cref="PaidByn"/> in BYN at their own
/// dates' rates); <see cref="Overdue"/>: scheduled charges due before the date and not paid (unpaid penalties count in
/// <see cref="Debt"/> only); <see cref="Advance"/>: money received and not put on any charge; <see cref="Debt"/>:
/// charged and not paid.
/// </summary>
public sealed record AccountBalance(
    DateOnly Date,
    decimal Charged,
    decimal Paid,
    decimal PaidByn,
    decimal Overdue,
    DateOnly? OverdueSince,
    decimal Advance,
    decimal Debt,
    IReadOnlyList<ChargeOnDate> Charges);

/// <summary>PAY-8 as a pure function of the ledger rows: a balance on any date, including a past one.</summary>
public static class BalanceCalculator
{
    public static AccountBalance On(
        DateOnly date, IReadOnlyList<BalanceCharge> charges, IReadOnlyList<BalanceAllocation> allocations, IReadOnlyList<BalancePayment> payments)
    {
        ArgumentNullException.ThrowIfNull(charges);
        ArgumentNullException.ThrowIfNull(allocations);
        ArgumentNullException.ThrowIfNull(payments);

        var paidByCharge = allocations
            .Where(a => a.Date <= date)
            .GroupBy(a => a.ChargeId)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
        var lines = charges
            .Select(c =>
            {
                var paid = paidByCharge.GetValueOrDefault(c.Id);
                var outstanding = c.Amount - paid;
                var state = outstanding <= 0 ? ChargeState.Paid : c.Due > date ? ChargeState.Future : c.Due == date ? ChargeState.Due : ChargeState.Overdue;
                return (Charge: c, Line: new ChargeOnDate(c.Id, paid, outstanding, state));
            })
            .ToList();

        var due = lines.Where(l => l.Charge.Due <= date).ToList();
        var overdue = lines.Where(l => l.Line.State == ChargeState.Overdue && l.Charge.Kind != ChargeKind.Penalty).ToList();
        var paidTotal = payments.Where(p => p.Date <= date).Sum(p => p.ContractAmount);
        return new AccountBalance(
            date,
            due.Sum(l => l.Charge.Amount),
            paidTotal,
            payments.Where(p => p.Date <= date).Sum(p => p.BynAmount),
            overdue.Sum(l => l.Line.Outstanding),
            overdue.Count > 0 ? overdue.Min(l => l.Charge.Due) : null,
            paidTotal - paidByCharge.Values.Sum(),
            due.Sum(l => l.Line.Outstanding),
            lines.Select(l => l.Line).ToList());
    }
}
