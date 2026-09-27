using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;

namespace LeaseCore.UnitTests.Billing;

/// <summary>PAY-9: an FX difference per allocation, the charge date's rate against the payment date's.</summary>
public sealed class FxDifferencesTests
{
    private static readonly DateOnly Due = new(2026, 10, 15);

    private static readonly Dictionary<DateOnly, decimal> Rates = new()
    {
        [Due.AddDays(-5)] = 3.40m,
        [Due] = 3.45m,
        [Due.AddDays(20)] = 3.46m,
        [Due.AddDays(30)] = 3.41m,
    };

    private static FxAllocation Paid(long id, DateOnly on, decimal amount, ChargeKind kind = ChargeKind.Lease) => new(id, 1, 10, kind, 1, Due, on, amount);

    [Fact]
    public void Late_payment_at_a_higher_rate_is_income_and_at_a_lower_one_an_expense()
    {
        var lines = FxDifferences.Compute("EUR", [Paid(1, Due.AddDays(30), 500m), Paid(2, Due.AddDays(20), 1000m)], d => Rates.GetValueOrDefault(d));

        Assert.Equal(
            [(2L, 3450m, 3460m, 10m), (1L, 1725m, 1705m, -20m)],
            lines.Select(l => (l.AllocationId, l.DueByn, l.PaidByn, l.Difference)));
    }

    [Fact]
    public void Advance_on_time_payment_BYN_contract_and_missing_rate_make_no_line()
    {
        FxAllocation[] allocations = [Paid(1, Due.AddDays(-5), 100m), Paid(2, Due, 100m), Paid(3, Due.AddDays(3), 100m)];

        Assert.Empty(FxDifferences.Compute("EUR", allocations, d => Rates.TryGetValue(d, out var r) ? r : null));
        Assert.Empty(FxDifferences.Compute("BYN", [Paid(1, Due.AddDays(30), 500m)], _ => 1m));
        Assert.Equal([Due, Due.AddDays(3)], FxDifferences.Dates(allocations).Order());
    }
}
