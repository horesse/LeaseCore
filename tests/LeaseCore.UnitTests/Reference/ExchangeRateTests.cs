using LeaseCore.Reference.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Reference;

/// <summary>REF-3: NBRB publishes some rates per 10 or 100 units; the per-unit rate divides by the scale.</summary>
public sealed class ExchangeRateTests
{
    [Fact]
    public void Per_unit_rate_divides_by_scale()
    {
        var rub = ExchangeRate.Create("rub", new DateOnly(2026, 9, 25), 3.5678m, 100, RateSource.Nbrb);

        Assert.Equal("RUB", rub.CurrencyCode);
        Assert.Equal(0.035678m, rub.PerUnit);
    }

    [Theory]
    [InlineData("BYN")]
    [InlineData("EURO")]
    [InlineData("E1R")]
    public void Currency_must_be_foreign_iso_code(string code)
    {
        Assert.Throws<DomainException>(() => ExchangeRate.Create(code, new DateOnly(2026, 9, 25), 1m, 1, RateSource.Manual));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3.5, 3)]
    public void Rate_and_scale_are_validated(double rate, int scale)
    {
        Assert.Throws<DomainException>(() => ExchangeRate.Create("EUR", new DateOnly(2026, 9, 25), (decimal)rate, scale, RateSource.Manual));
    }
}
