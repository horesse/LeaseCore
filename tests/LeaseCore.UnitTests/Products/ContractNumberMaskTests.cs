using LeaseCore.Products.Contracts;

namespace LeaseCore.UnitTests.Products;

/// <summary>CTR-2: the mask of contract numbers and the key its counter runs under.</summary>
public sealed class ContractNumberMaskTests
{
    private static readonly DateOnly Date = new(2026, 9, 26);

    [Fact]
    public void Default_mask_is_the_product_the_year_and_six_digits()
    {
        Assert.Equal("AGRO-2026-000017", ContractNumberMask.Render(ContractNumberMask.Default, "agro", Date, 17));
    }

    [Fact]
    public void Counter_grows_past_its_digits_instead_of_repeating()
    {
        Assert.Equal("L-1234", ContractNumberMask.Render("L-{СЧЁТЧИК:3}", "agro", Date, 1234));
    }

    [Fact]
    public void Counter_starts_again_with_every_year_of_the_mask()
    {
        var mask = "АГРО/{ГГ}{ММ}/{СЧЕТЧИК:4}";

        Assert.Equal("АГРО/2609/{#}", ContractNumberMask.CounterKey(mask, "agro", Date));
        Assert.NotEqual(ContractNumberMask.CounterKey(mask, "agro", Date), ContractNumberMask.CounterKey(mask, "agro", Date.AddYears(1)));
        Assert.Equal("АГРО/2609/0005", ContractNumberMask.Render(mask, "agro", Date, 5));
    }

    [Fact]
    public void Mask_without_a_year_shares_one_counter_across_years()
    {
        Assert.Equal(ContractNumberMask.CounterKey("{ПРОДУКТ}-{СЧЁТЧИК:6}", "agro", Date), ContractNumberMask.CounterKey("{ПРОДУКТ}-{СЧЁТЧИК:6}", "agro", Date.AddYears(3)));
    }

    [Theory]
    [InlineData("{ПРОДУКТ}-{ГГГГ}", "ровно один счётчик")]
    [InlineData("{СЧЁТЧИК:3}-{СЧЁТЧИК:3}", "ровно один счётчик")]
    [InlineData("{ПРОДУКТ}-{ДЕНЬ}-{СЧЁТЧИК:6}", "Неизвестная часть маски {ДЕНЬ}")]
    [InlineData("{СЧЁТЧИК:0}", "от 1 до 12 цифр")]
    [InlineData("A}-{СЧЁТЧИК:6}", "Фигурные скобки")]
    [InlineData(" ", "Укажите маску")]
    public void Invalid_mask_says_what_is_wrong(string mask, string error)
    {
        Assert.Contains(ContractNumberMask.Validate(mask), e => e.Contains(error, StringComparison.Ordinal));
        Assert.ThrowsAny<ArgumentException>(() => ContractNumberMask.Render(mask, "agro", Date, 1));
    }

    [Fact]
    public void Valid_masks_have_no_errors()
    {
        Assert.Empty(ContractNumberMask.Validate(ContractNumberMask.Default));
        Assert.Empty(ContractNumberMask.Validate("ЛД-{ГГГГ}/{СЧЁТЧИК:4}"));
    }
}
