namespace LeaseCore.SharedKernel.Payments;

/// <summary>PRD-8: what a product changes in the payment methods of the contract's unit.</summary>
/// <param name="DisabledUses">Uses the product turns off for the methods of the units.</param>
/// <param name="Extras">The product's own methods, for every unit (e.g. an account for a state programme).</param>
public sealed record ProductPaymentRules(IReadOnlyList<PaymentUse> DisabledUses, IReadOnlyList<PaymentMethod> Extras, ForeignCurrencyRule ForeignCurrency)
{
    /// <summary>A product with no settings: the unit's methods as they are, other currencies converted.</summary>
    public static readonly ProductPaymentRules None = new([], [], ForeignCurrencyRule.Convert);
}

/// <summary>Where a method of a contract comes from.</summary>
public enum PaymentMethodOrigin
{
    Unit,
    Product,
}

/// <summary>Why a method is not offered on a contract.</summary>
public enum PaymentExclusion
{
    /// <summary>The method is for contracts in other currencies.</summary>
    OtherContractCurrency,

    /// <summary>The product accepts the contract currency only, and the method is in another one.</summary>
    ForeignCurrencyNotAccepted,

    /// <summary>The product turned this use off.</summary>
    DisabledByProduct,
}

/// <param name="Excluded">Why the method is not offered; <c>null</c> when it is.</param>
public sealed record ResolvedPaymentMethod(PaymentMethod Method, PaymentMethodOrigin Origin, PaymentUse Use, PaymentExclusion? Excluded);

/// <summary>
/// PRD-8: the payment methods of a contract. The unit's methods (own or inherited, ORG-16), minus the uses the product
/// turned off, plus the product's own methods; only those for the contract currency, and only in that currency when
/// the product does not convert. A pure function: the contract card, the product's check and the client portal agree.
/// </summary>
public static class PaymentMethodResolver
{
    /// <returns>Every method in order, unit's first; those not offered carry the reason.</returns>
    public static IReadOnlyList<ResolvedPaymentMethod> Resolve(IReadOnlyList<PaymentMethod> unitMethods, ProductPaymentRules product, string contractCurrency)
    {
        ArgumentNullException.ThrowIfNull(unitMethods);
        ArgumentNullException.ThrowIfNull(product);
        return
        [
            .. unitMethods.Select(m => Resolve(m, PaymentMethodOrigin.Unit, product, contractCurrency)),
            .. product.Extras.Select(m => Resolve(m, PaymentMethodOrigin.Product, product, contractCurrency)),
        ];
    }

    /// <summary>Only what the client is offered.</summary>
    public static IReadOnlyList<ResolvedPaymentMethod> Offered(IReadOnlyList<PaymentMethod> unitMethods, ProductPaymentRules product, string contractCurrency) =>
        [.. Resolve(unitMethods, product, contractCurrency).Where(m => m.Excluded is null)];

    private static ResolvedPaymentMethod Resolve(PaymentMethod method, PaymentMethodOrigin origin, ProductPaymentRules product, string contractCurrency)
    {
        var use = method.UseFor(contractCurrency);
        PaymentExclusion? excluded =
            !method.Serves(contractCurrency) ? PaymentExclusion.OtherContractCurrency
            : product.ForeignCurrency == ForeignCurrencyRule.ContractCurrencyOnly && method.Currency != contractCurrency ? PaymentExclusion.ForeignCurrencyNotAccepted
            : origin == PaymentMethodOrigin.Unit && product.DisabledUses.Contains(use) ? PaymentExclusion.DisabledByProduct
            : null;
        return new ResolvedPaymentMethod(method, origin, use, excluded);
    }
}
