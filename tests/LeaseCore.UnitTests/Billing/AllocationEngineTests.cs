using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;

namespace LeaseCore.UnitTests.Billing;

/// <summary>
/// PAY-3–5, PAY-8 on the E5 ledger from the design: a EUR contract with payments of 2 000 on the 15th, 0.1% a day of
/// penalty, and three payments: partial on the due date, the rest 30 days late with the next payment, then an overpayment.
/// </summary>
public sealed class AllocationEngineTests
{
    private static readonly LedgerTerms Terms = new(0.1m, AllocationStrategy.PenaltiesOverdueCurrent);

    private static readonly List<LedgerCharge> Schedule =
    [
        new(1, ChargeKind.Lease, 1, new DateOnly(2026, 10, 15), 2_000m),
        new(2, ChargeKind.Lease, 2, new DateOnly(2026, 11, 16), 2_000m),
        new(3, ChargeKind.Lease, 3, new DateOnly(2026, 12, 15), 2_000m),
        new(4, ChargeKind.Lease, 4, new DateOnly(2027, 1, 15), 2_000m),
    ];

    // 3 450 BYN at 3.45, 10 483.80 BYN at 3.46, 8 600 BYN at 3.44.
    private static readonly List<LedgerPayment> Payments =
    [
        new(10, new DateOnly(2026, 10, 15), 1_000m, 3_450m),
        new(11, new DateOnly(2026, 11, 14), 3_030m, 10_483.80m),
        new(12, new DateOnly(2026, 12, 15), 2_500m, 8_600m),
    ];

    [Fact]
    public void Partial_payment_closes_part_of_the_charge_and_the_rest_accrues_a_penalty_from_the_next_day()
    {
        var result = AllocationEngine.Run(Terms, Schedule, Payments.Take(1).ToList(), new DateOnly(2026, 10, 20));

        var allocation = Assert.Single(result.Allocations);
        Assert.Equal((ChargeKey.Stored(1), 1_000m, 3_450m, false), (allocation.Charge, allocation.Amount, allocation.PaymentAmount, allocation.FromAdvance));
        Assert.Equal(Enumerable.Range(16, 5).Select(d => new PenaltyAccrual(new DateOnly(2026, 10, d), 1_000m, 1m)), result.Penalties);
    }

    [Fact]
    public void Late_payment_pays_penalties_first_then_the_overdue_rest_and_leaves_the_next_payment_to_the_advance()
    {
        var result = AllocationEngine.Run(Terms, Schedule, Payments, new DateOnly(2026, 11, 16));

        // 16.10–14.11: 30 days of 1.00 on the 1 000 left; the payment on 14.11 stops them.
        Assert.Equal(30, result.Penalties.Count);
        Assert.Equal(new DateOnly(2026, 11, 14), result.Penalties[^1].Day);
        var late = result.Allocations.Where(a => a.PaymentId == 11).ToList();
        Assert.Equal(30m, late.Where(a => a.Charge.PenaltyDay is not null).Sum(a => a.Amount));
        Assert.Equal(1_000m, late.Single(a => a.Charge == ChargeKey.Stored(1)).Amount);

        // The 2 000 left lies on the account and is set off when payment 2 falls due.
        var setOff = late.Single(a => a.Charge == ChargeKey.Stored(2));
        Assert.Equal((new DateOnly(2026, 11, 16), 2_000m, true), (setOff.Date, setOff.Amount, setOff.FromAdvance));
        Assert.Equal(10_483.80m, late.Sum(a => a.PaymentAmount));
    }

    [Fact]
    public void Overpayment_stays_as_an_advance_and_the_balance_matches_the_design()
    {
        var through = new DateOnly(2026, 12, 15);
        var result = AllocationEngine.Run(Terms, Schedule, Payments, through);
        var balance = Balance(result, through);

        Assert.Equal((6_030m, 6_530m, 0m, 500m, 0m), (balance.Charged, balance.Paid, balance.Overdue, balance.Advance, balance.Debt));
        Assert.Equal(3_450m + 10_483.80m + 8_600m, balance.PaidByn);

        // 15.01: the advance of 500 goes to payment 4.
        var january = AllocationEngine.Run(Terms, Schedule, Payments, new DateOnly(2027, 1, 15));
        var setOff = january.Allocations.Single(a => a.Charge == ChargeKey.Stored(4));
        Assert.Equal((12L, 500m, true), (setOff.PaymentId, setOff.Amount, setOff.FromAdvance));
        Assert.Equal(8_600m, january.Allocations.Where(a => a.PaymentId == 12).Sum(a => a.PaymentAmount));
    }

    [Fact]
    public void Balance_on_a_past_date_shows_the_overdue_amount_since_its_due_date()
    {
        var result = AllocationEngine.Run(Terms, Schedule, Payments, new DateOnly(2026, 12, 31));
        var balance = Balance(result, new DateOnly(2026, 11, 1));

        Assert.Equal((1_000m, new DateOnly(2026, 10, 15)), (balance.Overdue, balance.OverdueSince!.Value));
        Assert.Equal(2_000m + 17m, balance.Charged);
        Assert.Equal(1_017m, balance.Debt);
        Assert.Equal(ChargeState.Overdue, balance.Charges.Single(c => c.Id == 1).State);
        Assert.Equal(ChargeState.Future, balance.Charges.Single(c => c.Id == 2).State);
    }

    [Fact]
    public void By_purpose_the_named_charge_is_paid_first_even_before_it_is_due()
    {
        var terms = Terms with { Strategy = AllocationStrategy.ByPurpose };
        var payments = new List<LedgerPayment> { new(20, new DateOnly(2026, 10, 20), 2_000m, 2_000m, TargetChargeId: 3) };

        var result = AllocationEngine.Run(terms, Schedule, payments, new DateOnly(2026, 10, 20));

        var allocation = Assert.Single(result.Allocations);
        Assert.Equal((ChargeKey.Stored(3), 2_000m), (allocation.Charge, allocation.Amount));
    }

    [Fact]
    public void Without_a_penalty_rate_nothing_accrues()
    {
        var result = AllocationEngine.Run(Terms with { PenaltyRatePerDay = 0 }, Schedule, [], new DateOnly(2027, 3, 1));

        Assert.Empty(result.Penalties);
        Assert.Empty(result.Allocations);
    }

    private static AccountBalance Balance(LedgerResult result, DateOnly date)
    {
        var charges = Schedule.Select(c => new BalanceCharge(c.Id, c.Kind, c.Due, c.Amount))
            .Concat(result.Penalties.Select(p => new BalanceCharge(-p.Day.DayNumber, ChargeKind.Penalty, p.Day, p.Amount)))
            .ToList();
        var allocations = result.Allocations
            .Select(a => new BalanceAllocation(a.Date, a.Charge.PenaltyDay is { } day ? -day.DayNumber : a.Charge.Id, a.Amount))
            .ToList();
        var payments = Payments.Select(p => new BalancePayment(p.Date, p.ContractAmount, p.Amount)).ToList();
        return BalanceCalculator.On(date, charges, allocations, payments);
    }
}
