using LeaseCore.SharedKernel.Money;

namespace LeaseCore.UnitTests.SharedKernel;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("0.005", "0.01")]
    [InlineData("0.015", "0.02")]
    [InlineData("-0.005", "-0.01")]
    [InlineData("1.004", "1.00")]
    public void RoundToCents_rounds_midpoint_away_from_zero(string amount, string expected)
    {
        var money = new Money(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Currency.Eur);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), money.RoundToCents().Amount);
    }

    [Fact]
    public void Adding_different_currencies_throws()
    {
        var eur = new Money(1m, Currency.Eur);
        var byn = new Money(1m, Currency.Byn);

        Assert.Throws<InvalidOperationException>(() => eur + byn);
    }

    [Fact]
    public void Arithmetic_keeps_currency()
    {
        var sum = new Money(10.10m, Currency.Usd) + new Money(0.05m, Currency.Usd) - new Money(0.15m, Currency.Usd);

        Assert.Equal(new Money(10.00m, Currency.Usd), sum);
    }

    [Theory]
    [InlineData("eur")]
    [InlineData("EU")]
    [InlineData("EURO")]
    [InlineData("")]
    public void Currency_requires_iso_alpha_code(string code) =>
        Assert.Throws<ArgumentException>(() => new Currency(code));
}
