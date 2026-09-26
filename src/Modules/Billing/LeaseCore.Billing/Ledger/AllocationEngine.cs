using LeaseCore.Billing.Domain;

namespace LeaseCore.Billing.Ledger;

/// <summary>A charge as the engine sees it: a stored charge by its id, a penalty by the day it accrued for.</summary>
public readonly record struct ChargeKey(long Id, DateOnly? PenaltyDay) : IComparable<ChargeKey>
{
    public static ChargeKey Stored(long id) => new(id, null);

    public static ChargeKey Penalty(DateOnly day) => new(0, day);

    public static bool operator <(ChargeKey left, ChargeKey right) => left.CompareTo(right) < 0;

    public static bool operator >(ChargeKey left, ChargeKey right) => left.CompareTo(right) > 0;

    public static bool operator <=(ChargeKey left, ChargeKey right) => left.CompareTo(right) <= 0;

    public static bool operator >=(ChargeKey left, ChargeKey right) => left.CompareTo(right) >= 0;

    /// <summary>Penalties by day, then stored charges by id.</summary>
    public int CompareTo(ChargeKey other)
    {
        return (PenaltyDay, other.PenaltyDay) switch
        {
            ({ } day, { } otherDay) => day.CompareTo(otherDay),
            (not null, null) => -1,
            (null, not null) => 1,
            _ => Id.CompareTo(other.Id),
        };
    }
}

/// <summary>PAY-1: a charge from the schedule (or the commission) in the contract currency.</summary>
public sealed record LedgerCharge(long Id, ChargeKind Kind, int Number, DateOnly Due, decimal Amount);

/// <summary>
/// PAY-2, PAY-3: a payment bound to the account, already converted: <paramref name="ContractAmount"/> in the contract
/// currency is what it pays off, <paramref name="Amount"/> in the payment currency is what came in.
/// </summary>
/// <param name="TargetChargeId">PAY-4 «по назначению»: the charge the payer named; used by <see cref="AllocationStrategy.ByPurpose"/>.</param>
public sealed record LedgerPayment(long Id, DateOnly Date, decimal ContractAmount, decimal Amount, long? TargetChargeId = null);

/// <param name="PenaltyRatePerDay">PAY-5: percent of the overdue amount per day.</param>
public sealed record LedgerTerms(decimal PenaltyRatePerDay, AllocationStrategy Strategy);

/// <summary>PAY-5: the penalty for one day: <paramref name="Base"/> overdue at the end of the day before, times the rate.</summary>
public sealed record PenaltyAccrual(DateOnly Day, decimal Base, decimal Amount);

/// <summary>
/// PAY-3, PAY-4: a part of a payment put on a charge on <paramref name="Date"/>. <paramref name="Amount"/> is in the
/// contract currency, <paramref name="PaymentAmount"/> in the payment currency. <paramref name="FromAdvance"/>: the
/// money lay on the account as an advance and was set off when the charge fell due.
/// </summary>
public sealed record LedgerAllocation(DateOnly Date, long PaymentId, ChargeKey Charge, decimal Amount, decimal PaymentAmount, bool FromAdvance);

/// <summary>Penalties and allocations in the order they happened: by date, penalties of a day before its allocations.</summary>
public sealed record LedgerResult(IReadOnlyList<PenaltyAccrual> Penalties, IReadOnlyList<LedgerAllocation> Allocations);

/// <summary>
/// PAY-3–5: the ledger of a contract account replayed day by day, a pure function of the charges, the payments and the
/// terms. Each day first accrues the penalty on what was overdue at the end of the day before (so a payment stops
/// penalties from the next day), then spends money: the advance left by earlier payments first, then that day's
/// payments in the order they came. Money goes only to charges already due, in the order of the strategy: penalties,
/// overdue, current (FIFO); «по назначению» puts the named charge first even before it is due. What is left stays on
/// the account as an advance and is set off when the next charge falls due.
/// <para>
/// The result for a day depends only on what happened up to that day, so replaying through a later date extends the
/// earlier result and never changes it. That is what lets the ledger store it append-only and replay from a date.
/// </para>
/// </summary>
public static class AllocationEngine
{
    public static LedgerResult Run(LedgerTerms terms, IReadOnlyList<LedgerCharge> charges, IReadOnlyList<LedgerPayment> payments, DateOnly through)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(charges);
        ArgumentNullException.ThrowIfNull(payments);

        var penalties = new List<PenaltyAccrual>();
        var allocations = new List<LedgerAllocation>();
        if (charges.Count == 0 && payments.Count == 0)
        {
            return new LedgerResult(penalties, allocations);
        }

        var open = charges.Select(c => new OpenCharge(ChargeKey.Stored(c.Id), c.Kind, c.Number, c.Due, c.Amount)).ToList();
        var sources = payments
            .Where(p => p.ContractAmount > 0)
            .OrderBy(p => p.Date).ThenBy(p => p.Id)
            .Select(p => new Source(p))
            .ToList();

        var start = new[] { charges.Count > 0 ? charges.Min(c => c.Due) : DateOnly.MaxValue, sources.Count > 0 ? sources[0].Payment.Date : DateOnly.MaxValue }.Min();
        for (var day = start; day <= through; day = day.AddDays(1))
        {
            if (terms.PenaltyRatePerDay > 0)
            {
                var overdue = open.Where(c => c.Kind != ChargeKind.Penalty && c.Due < day).Sum(c => c.Outstanding);
                var amount = Round(overdue * terms.PenaltyRatePerDay / 100m);
                if (amount > 0)
                {
                    penalties.Add(new PenaltyAccrual(day, overdue, amount));
                    open.Add(new OpenCharge(ChargeKey.Penalty(day), ChargeKind.Penalty, 0, day, amount));
                }
            }

            foreach (var source in sources)
            {
                if (source.Payment.Date > day)
                {
                    break;
                }

                if (source.Remaining == 0)
                {
                    continue;
                }

                foreach (var charge in Order(open, day, source.Payment, terms.Strategy))
                {
                    var take = Math.Min(source.Remaining, charge.Outstanding);
                    if (take == 0)
                    {
                        continue;
                    }

                    charge.Paid += take;
                    allocations.Add(new LedgerAllocation(day, source.Payment.Id, charge.Key, take, source.Take(take), source.Payment.Date < day));
                    if (source.Remaining == 0)
                    {
                        break;
                    }
                }
            }

            if (day == DateOnly.MaxValue)
            {
                break;
            }
        }

        return new LedgerResult(penalties, allocations);
    }

    /// <summary>
    /// PAY-3: the payment-currency side of <paramref name="contractAmount"/> out of a payment that converted
    /// <paramref name="amount"/> into <paramref name="total"/>; cumulative, so the parts add up to the payment exactly.
    /// </summary>
    public static decimal PaymentSide(decimal contractAmount, decimal total, decimal amount) =>
        contractAmount == total ? amount : Round(contractAmount * amount / total);

    /// <summary>NFR «Арифметика денег»: 0.01, away from zero, only in the lines the ledger stores.</summary>
    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static IEnumerable<OpenCharge> Order(List<OpenCharge> open, DateOnly day, LedgerPayment payment, AllocationStrategy strategy)
    {
        OpenCharge? target = null;
        if (strategy == AllocationStrategy.ByPurpose && payment.TargetChargeId is { } targetId)
        {
            target = open.Find(c => c.Key == ChargeKey.Stored(targetId));
            if (target is not null)
            {
                yield return target;
            }
        }

        foreach (var charge in open
                     .Where(c => c.Due <= day && c.Outstanding > 0 && c != target)
                     .OrderBy(c => c.Kind == ChargeKind.Penalty ? 0 : 1)
                     .ThenBy(c => c.Due)
                     .ThenBy(c => Rank(c.Kind))
                     .ThenBy(c => c.Number)
                     .ThenBy(c => c.Key.Id))
        {
            yield return charge;
        }
    }

    /// <summary>Within a day: the advance and the commission of the contract before the lease payment, the buyout last.</summary>
    private static int Rank(ChargeKind kind) => kind switch
    {
        ChargeKind.Advance => 0,
        ChargeKind.Commission => 1,
        ChargeKind.Lease => 2,
        _ => 3,
    };

    private sealed class OpenCharge(ChargeKey key, ChargeKind kind, int number, DateOnly due, decimal amount)
    {
        public ChargeKey Key { get; } = key;

        public ChargeKind Kind { get; } = kind;

        public int Number { get; } = number;

        public DateOnly Due { get; } = due;

        public decimal Paid { get; set; }

        public decimal Outstanding => amount - Paid;
    }

    private sealed class Source(LedgerPayment payment)
    {
        private decimal _spent;
        private decimal _spentInPaymentCurrency;

        public LedgerPayment Payment { get; } = payment;

        public decimal Remaining => Payment.ContractAmount - _spent;

        /// <summary>Spends <paramref name="amount"/> and returns its payment-currency side.</summary>
        public decimal Take(decimal amount)
        {
            _spent += amount;
            var cumulative = PaymentSide(_spent, Payment.ContractAmount, Payment.Amount);
            var part = cumulative - _spentInPaymentCurrency;
            _spentInPaymentCurrency = cumulative;
            return part;
        }
    }
}

