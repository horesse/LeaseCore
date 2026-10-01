using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Products.Contracts;

/// <summary>
/// PRD-8: query (Wolverine mediator) for what a product changes in the payment methods of the units:
/// <see cref="ProductPaymentRules.None"/> when the product has no settings.
/// </summary>
public sealed record GetProductPaymentRules(long ProductId);
