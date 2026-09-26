using CsCheck;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;

namespace LeaseCore.UnitTests.Billing;

/// <summary>
/// NFR «Инварианты разнесения», PAY-3–5 over random ledgers (CsCheck): no payment and no charge is overspent, the
/// payment-currency parts add up to the payment, money never lies idle while something is due, penalties follow the
/// overdue amount, and replaying through a later date only extends the result (what the append-only ledger relies on).
/// </summary>
public sealed class AllocationPropertyTests
{
    private static readonly DateOnly Epoch = new(2026, 1, 1);

    private static readonly Gen<ChargeKind> Kind = Gen.OneOfConst(ChargeKind.Advance, ChargeKind.Lease, ChargeKind.Buyout, ChargeKind.Commission);

    private static readonly Gen<List<LedgerCharge>> Charges =
        from list in Gen.Select(Kind, Gen.Int[0, 400], Gen.Long[1, 1_000_000]).List[0, 25]
        select list.Select((c, i) => new LedgerCharge(i + 1, c.Item1, i, Epoch.AddDays(c.Item2), c.Item3 / 100m)).ToList();

    private static readonly Gen<(LedgerTerms Terms, List<LedgerCharge> Charges, List<LedgerPayment> Payments, DateOnly Through)> Ledger =
        from strategy in Gen.OneOfConst(AllocationStrategy.PenaltiesOverdueCurrent, AllocationStrategy.ByPurpose)
        from rate in Gen.Int[0, 100]
        from charges in Charges
        from payments in Gen.Select(Gen.Int[0, 450], Gen.Long[1, 2_000_000], Gen.Int[30, 400], Gen.Int[-1, 30]).List[0, 12]
        from through in Gen.Int[0, 520]
        select (
            new LedgerTerms(rate / 100m, strategy),
            charges,
            payments.Select((p, i) => new LedgerPayment(
                    100 + i,
                    Epoch.AddDays(p.Item1),
                    p.Item2 / 100m,
                    Math.Max(0.01m, Math.Round(p.Item2 / 100m * p.Item3 / 100m, 2)),
                    p.Item4 >= 0 && p.Item4 < charges.Count ? charges[p.Item4].Id : null))
                .ToList(),
            Epoch.AddDays(through));

    private static LedgerResult Run((LedgerTerms Terms, List<LedgerCharge> Charges, List<LedgerPayment> Payments, DateOnly Through) l) =>
        AllocationEngine.Run(l.Terms, l.Charges, l.Payments, l.Through);

    private static bool InCents(decimal value) => value == decimal.Round(value, 2);

    [Fact]
    public void A_payment_is_never_overspent_and_its_parts_add_up_to_it_in_both_currencies()
    {
        Ledger.Sample(l =>
        {
            var result = Run(l);
            foreach (var payment in l.Payments)
            {
                var own = result.Allocations.Where(a => a.PaymentId == payment.Id).ToList();
                Assert.All(own, a => Assert.True(a.Amount > 0 && a.PaymentAmount >= 0 && InCents(a.Amount) && InCents(a.PaymentAmount), a.ToString()));
                Assert.True(own.Sum(a => a.Amount) <= payment.ContractAmount);
                Assert.True(own.Sum(a => a.PaymentAmount) <= payment.Amount);
                if (own.Sum(a => a.Amount) == payment.ContractAmount)
                {
                    Assert.Equal(payment.Amount, own.Sum(a => a.PaymentAmount));
                }
            }
        });
    }

    [Fact]
    public void A_charge_is_never_paid_over_its_amount()
    {
        Ledger.Sample(l =>
        {
            var result = Run(l);
            var amounts = l.Charges.ToDictionary(c => ChargeKey.Stored(c.Id), c => c.Amount);
            foreach (var penalty in result.Penalties)
            {
                amounts[ChargeKey.Penalty(penalty.Day)] = penalty.Amount;
            }

            foreach (var group in result.Allocations.GroupBy(a => a.Charge))
            {
                Assert.True(group.Sum(a => a.Amount) <= amounts[group.Key], $"{group.Key} paid {group.Sum(a => a.Amount)} of {amounts[group.Key]}");
            }
        });
    }

    [Fact]
    public void Money_goes_to_a_charge_only_once_it_is_due_unless_the_payer_named_it()
    {
        Ledger.Sample(l =>
        {
            var result = Run(l);
            var charges = l.Charges.ToDictionary(c => c.Id);
            foreach (var a in result.Allocations)
            {
                var payment = l.Payments.Single(p => p.Id == a.PaymentId);
                Assert.True(a.Date >= payment.Date && a.Date <= l.Through);
                Assert.Equal(a.Date > payment.Date, a.FromAdvance);
                var due = a.Charge.PenaltyDay ?? charges[a.Charge.Id].Due;
                var named = l.Terms.Strategy == AllocationStrategy.ByPurpose && payment.TargetChargeId == a.Charge.Id && a.Charge.PenaltyDay is null;
                Assert.True(due <= a.Date || named, $"{a} before its due date {due}");
            }
        });
    }

    [Fact]
    public void Money_does_not_lie_on_the_account_while_a_due_charge_is_open()
    {
        Ledger.Sample(l =>
        {
            var result = Run(l);
            var received = l.Payments.Where(p => p.Date <= l.Through).Sum(p => p.ContractAmount);
            var advance = received - result.Allocations.Sum(a => a.Amount);
            if (advance == 0)
            {
                return;
            }

            var paid = result.Allocations.GroupBy(a => a.Charge).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
            var open = l.Charges.Where(c => c.Due <= l.Through && c.Amount > paid.GetValueOrDefault(ChargeKey.Stored(c.Id)))
                .Select(c => c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Concat(result.Penalties.Where(p => p.Amount > paid.GetValueOrDefault(ChargeKey.Penalty(p.Day))).Select(p => $"penalty {p.Day}"))
                .ToList();
            Assert.True(open.Count == 0, $"{advance} on the account while open: {string.Join(", ", open)}");
        });
    }

    [Fact]
    public void A_penalty_is_the_rate_on_what_was_overdue_at_the_end_of_the_day_before()
    {
        Ledger.Sample(l =>
        {
            var result = Run(l);
            var days = result.Penalties.ToDictionary(p => p.Day);
            var first = l.Charges.Count == 0 ? l.Through : l.Charges.Min(c => c.Due);
            for (var day = first.AddDays(1); day <= l.Through; day = day.AddDays(1))
            {
                var current = day;
                var overdue = l.Charges.Where(c => c.Due < current).Sum(c => c.Amount)
                    - result.Allocations.Where(a => a.Date < current && a.Charge.PenaltyDay is null && l.Charges.Single(c => c.Id == a.Charge.Id).Due < current).Sum(a => a.Amount);
                var expected = Math.Round(overdue * l.Terms.PenaltyRatePerDay / 100m, 2, MidpointRounding.AwayFromZero);
                if (expected > 0)
                {
                    Assert.True(days.TryGetValue(day, out var penalty) && penalty.Amount == expected && penalty.Base == overdue, $"{day}: expected {expected} on {overdue}");
                }
                else
                {
                    Assert.False(days.ContainsKey(day), $"{day}: no penalty expected");
                }
            }
        }, iter: 20);
    }

    [Fact]
    public void Replaying_through_a_later_date_only_extends_the_result()
    {
        Gen.Select(Ledger, Gen.Int[0, 120]).Sample((l, extra) =>
        {
            var earlier = Run(l);
            var later = AllocationEngine.Run(l.Terms, l.Charges, l.Payments, l.Through.AddDays(extra));

            Assert.Equal(earlier.Penalties, later.Penalties.Where(p => p.Day <= l.Through));
            Assert.Equal(earlier.Allocations, later.Allocations.Where(a => a.Date <= l.Through));
        });
    }

    [Fact]
    public void The_order_payments_are_listed_in_does_not_matter()
    {
        Gen.Select(Ledger, Gen.Int).Sample((l, seed) =>
        {
            var shuffled = l.Payments.OrderBy(p => HashCode.Combine(p.Id, seed)).ToList();

            Assert.Equal(Run(l).Allocations, AllocationEngine.Run(l.Terms, l.Charges, shuffled, l.Through).Allocations);
        });
    }
}
