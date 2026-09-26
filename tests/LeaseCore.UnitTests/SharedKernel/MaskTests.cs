using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.UnitTests.SharedKernel;

public sealed class MaskTests
{
    [Theory]
    [InlineData("MP1234567", MaskMode.Partial, "MP *****67")]
    [InlineData("BY20ALFA30120000000000000001", MaskMode.Partial, "BY *****01")]
    [InlineData("+375291234567", MaskMode.Full, "***")]
    [InlineData("12345", MaskMode.Partial, "***")]
    public void Apply_keeps_only_the_ends_of_long_values(string value, MaskMode mode, string expected)
    {
        Assert.Equal(expected, Mask.Apply(value, mode));
    }
}
