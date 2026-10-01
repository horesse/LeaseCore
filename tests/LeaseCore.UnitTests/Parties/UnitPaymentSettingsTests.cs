using CsCheck;
using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.UnitTests.Parties;

/// <summary>ORG-16: a unit uses its own payment settings, else those of the nearest ancestor that has them.</summary>
public sealed class UnitPaymentSettingsTests
{
    private static readonly Gen<string> Path = Gen.OneOfConst("a", "b", "c").Array[1, 5].Select(p => "hq." + string.Join('.', p));

    [Fact]
    public void Source_is_the_deepest_configured_ancestor_or_the_unit_itself()
    {
        Gen.Select(Path, Path.List[0, 8]).Sample((path, configured) =>
        {
            var source = UnitPaymentInheritance.Source(path, configured);
            var ancestors = configured.Where(p => p == path || path.StartsWith(p + ".", StringComparison.Ordinal)).ToList();
            if (ancestors.Count == 0)
            {
                Assert.Null(source);
            }
            else
            {
                Assert.Contains(source, ancestors);
                Assert.All(ancestors, a => Assert.True(a.Length <= source!.Length));
            }
        });
    }

    [Fact]
    public void A_sibling_with_a_common_prefix_is_not_an_ancestor() =>
        Assert.Equal("hq", UnitPaymentInheritance.Source("hq.minsk1", ["hq", "hq.minsk", "hq.minsk1x"]));

    [Fact]
    public void Settings_need_a_method_a_recipient_and_the_number_in_the_purpose()
    {
        var error = Assert.Throws<DomainValidationException>(() => UnitPaymentSettings.Create(1, " ", "12345", "Платёж", []));

        Assert.Equal(["methods", "purposeTemplate", "recipient", "recipientUnp"], error.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Settings_keep_methods_in_canonical_form()
    {
        var settings = UnitPaymentSettings.Create(
            1, "ООО «Лизинг»", "190000001", PaymentPurpose.Default,
            [new PaymentMethod(PaymentMethodKind.BankTransfer, "eur", ["usd", "EUR", "EUR"], Account: "BY05 DEMO 3012 0000 0000 0000 0102", BankName: "Банк", Bic: "demoby2x", Title: " ")]);

        var expected = new PaymentMethod(PaymentMethodKind.BankTransfer, "EUR", [], Account: "BY05DEMO30120000000000000102", BankName: "Банк", Bic: "DEMOBY2X");
        Assert.Equal(expected, settings.Methods.Single() with { ContractCurrencies = expected.ContractCurrencies });
        Assert.Equal(["EUR", "USD"], settings.Methods.Single().ContractCurrencies);
    }
}
