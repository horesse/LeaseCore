using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Products.Domain;

/// <summary>
/// PRD-8: the product supplements the payment methods of the contract's unit (ORG-16) and does not replace them: it
/// turns off a use, adds its own account for every unit, and says what happens to a payment in another currency.
/// One setting for the product, not per version: it is about where money goes, not about the terms of the deal.
/// </summary>
public sealed class ProductPaymentSettings
{
    private ProductPaymentSettings()
    {
    }

    public long ProductId { get; private set; }

    public List<PaymentUse> DisabledUses { get; private set; } = [];

    public List<PaymentMethod> Extras { get; private set; } = [];

    public ForeignCurrencyRule ForeignCurrency { get; private set; }

    public ProductPaymentRules Rules => new(DisabledUses, Extras, ForeignCurrency);

    public static ProductPaymentSettings Create(long productId, ProductPaymentRules rules)
    {
        var settings = new ProductPaymentSettings { ProductId = productId };
        settings.Change(rules);
        return settings;
    }

    public void Change(ProductPaymentRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var extras = rules.Extras.Select(m => m.Normalize()).ToList();
        var errors = PaymentMethodRules.Check(extras, "extras");
        if (errors.Count > 0)
        {
            throw new DomainValidationException("Способы оплаты продукта не сохранены: проверьте поля.", errors);
        }

        DisabledUses = [.. rules.DisabledUses.Distinct().Order()];
        Extras = extras;
        ForeignCurrency = rules.ForeignCurrency;
    }
}
