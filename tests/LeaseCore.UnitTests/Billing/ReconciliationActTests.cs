using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;

namespace LeaseCore.UnitTests.Billing;

/// <summary>PAY-11: the reconciliation act from the ledger rows.</summary>
public sealed class ReconciliationActTests
{
    private static readonly ActCharge[] Charges =
    [
        new(ChargeKind.Advance, 0, new DateOnly(2026, 1, 10), 3000m),
        new(ChargeKind.Lease, 1, new DateOnly(2026, 2, 15), 1000m),
        new(ChargeKind.Penalty, 0, new DateOnly(2026, 2, 16), 1m),
        new(ChargeKind.Lease, 2, new DateOnly(2026, 3, 15), 1000m),
    ];

    private static readonly ActPayment[] Payments =
    [
        new(new DateOnly(2026, 1, 10), 3000m, "Оплата"),
        new(new DateOnly(2026, 2, 20), 1500m, "Оплата"),
        new(new DateOnly(2026, 3, 1), 200m, "Возврат", Refund: true),
    ];

    [Fact]
    public void Opening_is_everything_before_the_period_and_the_closing_follows_the_turnover()
    {
        var act = ReconciliationAct.Build(new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 31), Charges, Payments, c => $"{c.Kind} {c.Number}");

        Assert.Equal(0m, act.Opening);
        Assert.Equal(
            [("Lease 1", 1000m, 0m), ("Penalty 0", 1m, 0m), ("Оплата", 0m, 1500m), ("Возврат", 200m, 0m), ("Lease 2", 1000m, 0m)],
            act.Lines.Select(l => (l.Document, l.Debit, l.Credit)));
        Assert.Equal((2201m, 1500m, 701m), (act.Debit, act.Credit, act.Closing));
    }

    [Fact]
    public void Overpayment_before_the_period_opens_it_negative()
    {
        var act = ReconciliationAct.Build(new DateOnly(2026, 2, 21), new DateOnly(2026, 2, 28), Charges, Payments, c => c.Kind.ToString());

        Assert.Equal(-499m, act.Opening);
        Assert.Empty(act.Lines);
        Assert.Equal(-499m, act.Closing);
    }

    [Fact]
    public void Closing_of_one_period_is_the_opening_of_the_next()
    {
        var first = ReconciliationAct.Build(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 17), Charges, Payments, c => "");
        var second = ReconciliationAct.Build(new DateOnly(2026, 2, 18), new DateOnly(2026, 12, 31), Charges, Payments, c => "");

        Assert.Equal(first.Closing, second.Opening);
    }
}
