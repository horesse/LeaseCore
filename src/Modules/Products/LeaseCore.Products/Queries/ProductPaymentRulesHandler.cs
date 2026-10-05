using LeaseCore.Products.Contracts;
using LeaseCore.Products.Persistence;
using LeaseCore.SharedKernel.Payments;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Products.Queries;

/// <summary>PRD-8: the payment rules of a product for the contract card and for matching payments.</summary>
[NonTransactional]
public static class ProductPaymentRulesHandler
{
    public static async Task<ProductPaymentRules> Handle(GetProductPaymentRules query, ProductsDbContext db, CancellationToken ct) =>
        (await db.PaymentSettings.AsNoTracking().SingleOrDefaultAsync(s => s.ProductId == query.ProductId, ct))?.Rules ?? ProductPaymentRules.None;
}
