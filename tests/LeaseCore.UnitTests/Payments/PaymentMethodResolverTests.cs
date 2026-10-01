using CsCheck;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.UnitTests.Payments;

/// <summary>
/// PRD-8 over random settings (CsCheck): what the client is offered is the unit's methods minus the uses the product
/// turned off plus the product's own, only for the contract currency and only in it when the product does not convert.
/// </summary>
public sealed class PaymentMethodResolverTests
{
    private static readonly Gen<string> Currency = Gen.OneOfConst("BYN", "EUR", "USD");

    private static readonly Gen<PaymentMethod> Method =
        from kind in Gen.OneOfConst(PaymentMethodKind.Erip, PaymentMethodKind.BankTransfer)
        from currency in Currency
        from contract in Currency.Array[1, 3]
        select new PaymentMethod(kind, kind == PaymentMethodKind.Erip ? "BYN" : currency, contract.Distinct().ToList());

    private static readonly Gen<(List<PaymentMethod> Unit, ProductPaymentRules Product, string Currency)> Case =
        from unit in Method.List[0, 6]
        from extras in Method.List[0, 3]
        from disabled in Gen.OneOfConst(PaymentUse.Erip, PaymentUse.Transfer, PaymentUse.ConvertedTransfer).Array[0, 3]
        from rule in Gen.OneOfConst(ForeignCurrencyRule.Convert, ForeignCurrencyRule.ContractCurrencyOnly)
        from currency in Currency
        select (unit, new ProductPaymentRules(disabled.Distinct().ToList(), extras, rule), currency);

    [Fact]
    public void Offered_methods_serve_the_contract_currency_and_respect_the_product()
    {
        Case.Sample(c =>
        {
            var offered = PaymentMethodResolver.Offered(c.Unit, c.Product, c.Currency);
            Assert.All(offered, m => Assert.True(m.Method.Serves(c.Currency)));
            Assert.All(offered.Where(m => m.Origin == PaymentMethodOrigin.Unit), m => Assert.DoesNotContain(m.Use, c.Product.DisabledUses));
            if (c.Product.ForeignCurrency == ForeignCurrencyRule.ContractCurrencyOnly)
            {
                Assert.All(offered, m => Assert.Equal(c.Currency, m.Method.Currency));
            }
        });
    }

    [Fact]
    public void Every_method_is_kept_in_order_and_only_the_excluded_carry_a_reason()
    {
        Case.Sample(c =>
        {
            var all = PaymentMethodResolver.Resolve(c.Unit, c.Product, c.Currency);
            Assert.Equal(c.Unit.Concat(c.Product.Extras), all.Select(m => m.Method));
            Assert.Equal(c.Unit.Count, all.TakeWhile(m => m.Origin == PaymentMethodOrigin.Unit).Count());
            foreach (var m in all)
            {
                var fits = m.Method.Serves(c.Currency)
                    && (c.Product.ForeignCurrency == ForeignCurrencyRule.Convert || m.Method.Currency == c.Currency)
                    && (m.Origin == PaymentMethodOrigin.Product || !c.Product.DisabledUses.Contains(m.Use));
                Assert.Equal(fits, m.Excluded is null);
            }
        });
    }

    [Fact]
    public void A_product_without_settings_offers_the_units_methods_for_the_currency_as_they_are()
    {
        Case.Sample(c =>
        {
            var offered = PaymentMethodResolver.Offered(c.Unit, ProductPaymentRules.None, c.Currency);
            Assert.Equal(c.Unit.Where(m => m.Serves(c.Currency)), offered.Select(m => m.Method));
        });
    }

    [Fact]
    public void Eur_contract_in_a_branch_with_byn_and_eur_accounts_and_a_product_without_conversion()
    {
        List<PaymentMethod> branch =
        [
            new(PaymentMethodKind.Erip, "BYN", ["BYN", "EUR", "USD"], "Лизинг › Гомель", "4440631"),
            new(PaymentMethodKind.BankTransfer, "BYN", ["BYN", "EUR", "USD"], Account: "BY32DEMO30120000000000000101"),
            new(PaymentMethodKind.BankTransfer, "EUR", ["EUR"], Account: "BY05DEMO30120000000000000102"),
        ];
        var product = new ProductPaymentRules(
            [PaymentUse.ConvertedTransfer], [new(PaymentMethodKind.BankTransfer, "BYN", ["BYN"], Account: "BY90DEMO30120000000000000900")], ForeignCurrencyRule.Convert);

        var all = PaymentMethodResolver.Resolve(branch, product, "EUR");

        Assert.Equal(
            [(PaymentUse.Erip, null), (PaymentUse.ConvertedTransfer, PaymentExclusion.DisabledByProduct), (PaymentUse.Transfer, null), (PaymentUse.ConvertedTransfer, PaymentExclusion.OtherContractCurrency)],
            all.Select(m => (m.Use, m.Excluded)));
    }

    [Theory]
    [InlineData("BY32DEMO30120000000000000101", true)]
    [InlineData("BY33DEMO30120000000000000101", false)]
    [InlineData("BY32DEMO3012000000000000010", false)]
    [InlineData("DE89370400440532013000", true)]
    [InlineData("by32demo30120000000000000101", false)]
    public void Iban_check_digits_are_verified(string value, bool valid) => Assert.Equal(valid, Iban.IsValid(value));

    [Fact]
    public void Method_errors_are_keyed_by_field_and_duplicates_are_named()
    {
        List<PaymentMethod> methods =
        [
            new PaymentMethod(PaymentMethodKind.Erip, "EUR", ["EUR"], "", "12a").Normalize(),
            new PaymentMethod(PaymentMethodKind.BankTransfer, "BYN", [], Account: "by32 demo 3012 0000 0000 0000 0101", BankName: "Банк", Bic: "demoby2x").Normalize(),
            new PaymentMethod(PaymentMethodKind.BankTransfer, "BYN", ["BYN"], Account: "BY32DEMO30120000000000000101", BankName: "Банк", Bic: "DEMOBY2X").Normalize(),
        ];

        var errors = PaymentMethodRules.Check(methods, "methods");

        Assert.Equal(
            ["methods[0].currency", "methods[0].eripPath", "methods[0].eripServiceCode", "methods[1].contractCurrencies", "methods[2]"],
            errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("BY32DEMO30120000000000000101", methods[1].Account);
    }

    [Theory]
    [InlineData("Лизинговый платёж по договору {{договор.номер}} от {{договор.дата}}", 0)]
    [InlineData("Лизинговый платёж от {{договор.дата}}", 1)]
    [InlineData("По договору {{договор.номер}}, клиент {{клиент.унп}}", 1)]
    [InlineData("", 1)]
    public void Purpose_needs_the_contract_number_and_known_tags_only(string template, int errors) =>
        Assert.Equal(errors, PaymentPurpose.Check(template).Count);

    [Fact]
    public void Purpose_is_rendered_with_the_number_and_date() =>
        Assert.Equal(
            "Лизинговый платёж по договору АГРО-2026-000017 от 03.03.2026",
            PaymentPurpose.Render(PaymentPurpose.Default, "АГРО-2026-000017", new DateOnly(2026, 3, 3)));
}
