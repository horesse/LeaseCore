namespace LeaseCore.SharedKernel.Money;

/// <summary>
/// Amount in a currency. Arithmetic is decimal-only and never mixes currencies;
/// conversion goes through an explicit rate (PAY-3).
/// </summary>
public readonly record struct Money(decimal Amount, Currency Currency)
{
    public static Money Zero(Currency currency) => new(0m, currency);

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left with { Amount = left.Amount + right.Amount };
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return left with { Amount = left.Amount - right.Amount };
    }

    public static Money operator -(Money value) => value with { Amount = -value.Amount };

    /// <summary>Rounds to 0.01 with MidpointRounding.AwayFromZero (NFR "Арифметика денег").</summary>
    public Money RoundToCents() => this with { Amount = Math.Round(Amount, 2, MidpointRounding.AwayFromZero) };

    public override string ToString() => $"{Amount:0.00} {Currency}";

    private static void EnsureSameCurrency(Money left, Money right)
    {
        if (left.Currency != right.Currency)
        {
            throw new InvalidOperationException($"Currency mismatch: {left.Currency} vs {right.Currency}.");
        }
    }
}
