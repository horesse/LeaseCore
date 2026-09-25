using LeaseCore.Parties.Domain;

namespace LeaseCore.UnitTests.Parties;

public sealed class UnpTests
{
    [Theory]
    [InlineData("190000001", true)]
    [InlineData("AB1234567", true)]
    [InlineData("19000000", false)]
    [InlineData("1900000011", false)]
    [InlineData("19000000a", false)]
    public void Unp_is_nine_digits_or_capital_letters(string value, bool valid)
    {
        Assert.Equal(valid, Unp.IsValid(value));
    }
}
