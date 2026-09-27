using LeaseCore.Billing.Domain;

namespace LeaseCore.Billing.Ledger;

/// <summary>A charge as the act lists it: due in the contract currency, penalties included.</summary>
public sealed record ActCharge(ChargeKind Kind, int Number, DateOnly Due, decimal Amount);

/// <summary>A payment received (<paramref name="Amount"/> in the contract currency) or a refund (<paramref name="Refund"/>).</summary>
public sealed record ActPayment(DateOnly Date, decimal Amount, string Document, bool Refund = false);

/// <summary>One line of the act: the client owes more (<see cref="Debit"/>) or paid (<see cref="Credit"/>).</summary>
public sealed record ActLine(DateOnly Date, string Document, decimal Debit, decimal Credit);

/// <summary>
/// PAY-11: the reconciliation act of a contract for a period. <see cref="Opening"/> and <see cref="Closing"/> are what the
/// client owes (negative: the lessor owes, an overpayment) at the start of <see cref="From"/> and the end of <see cref="To"/>.
/// </summary>
public sealed record Reconciliation(DateOnly From, DateOnly To, decimal Opening, IReadOnlyList<ActLine> Lines, decimal Debit, decimal Credit, decimal Closing);

/// <summary>
/// PAY-11 as a pure function of the ledger: every charge due in the period is a debit, every payment received a credit,
/// a refund of an overpayment a debit again (money went back to the client). The opening balance is everything before the
/// period, so the closing one equals the account's charged minus paid on the last day.
/// </summary>
public static class ReconciliationAct
{
    public static Reconciliation Build(DateOnly from, DateOnly to, IReadOnlyList<ActCharge> charges, IReadOnlyList<ActPayment> payments, Func<ActCharge, string> describe)
    {
        ArgumentNullException.ThrowIfNull(charges);
        ArgumentNullException.ThrowIfNull(payments);
        ArgumentNullException.ThrowIfNull(describe);
        if (to < from)
        {
            throw new SharedKernel.Errors.DomainException("Конец периода раньше начала.");
        }

        var opening = charges.Where(c => c.Due < from).Sum(c => c.Amount) - payments.Where(p => p.Date < from).Sum(Signed);
        var lines = charges.Where(c => c.Due >= from && c.Due <= to)
            .Select(c => (Order: 0, Line: new ActLine(c.Due, describe(c), c.Amount, 0m)))
            .Concat(payments.Where(p => p.Date >= from && p.Date <= to)
                .Select(p => (Order: 1, Line: p.Refund ? new ActLine(p.Date, p.Document, p.Amount, 0m) : new ActLine(p.Date, p.Document, 0m, p.Amount))))
            .OrderBy(x => x.Line.Date).ThenBy(x => x.Order)
            .Select(x => x.Line)
            .ToList();
        var debit = lines.Sum(l => l.Debit);
        var credit = lines.Sum(l => l.Credit);
        return new Reconciliation(from, to, opening, lines, debit, credit, opening + debit - credit);
    }

    private static decimal Signed(ActPayment p) => p.Refund ? -p.Amount : p.Amount;
}
