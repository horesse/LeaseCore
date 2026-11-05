using FluentValidation;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Persistence;
using LeaseCore.SharedKernel.Payments;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Products.Endpoints;

public sealed record SaveProductPaymentRequest(IReadOnlyList<PaymentUse> DisabledUses, IReadOnlyList<PaymentMethod> Extras, ForeignCurrencyRule ForeignCurrency);

public sealed class SaveProductPaymentRequestValidator : AbstractValidator<SaveProductPaymentRequest>
{
    public SaveProductPaymentRequestValidator()
    {
        RuleFor(r => r.DisabledUses).NotNull();
        RuleFor(r => r.Extras).NotNull();
        RuleForEach(r => r.Extras).NotNull().ChildRules(m => m.RuleFor(x => x.ContractCurrencies).NotNull());
        RuleFor(r => r.ForeignCurrency).IsInEnum();
    }
}

/// <summary>PRD-8: the «Оплата» tab of a product. Read by everyone who sees the product, changed by the product owner.</summary>
[Tags("Products")]
public static class ProductPaymentEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/products/{id:long}/payment")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ProductPaymentRules>, NotFound>> Get(
        long id, ProductsDbContext db, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var settings = await db.PaymentSettings.AsNoTracking().SingleOrDefaultAsync(s => s.ProductId == id, ct);
        return TypedResults.Ok(settings?.Rules ?? ProductPaymentRules.None);
    }

    [WolverinePut("/api/products/{id:long}/payment")]
    [Authorize(Policy = Policies.ProductWrite)]
    public static async Task<Results<Ok<ProductPaymentRules>, NotFound>> Save(
        long id, SaveProductPaymentRequest request, ProductsDbContext db, ILogger<ProductPaymentSettings> logger, CancellationToken ct)
    {
        if (!await db.Products.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var rules = new ProductPaymentRules(request.DisabledUses, request.Extras, request.ForeignCurrency);
        if (await db.PaymentSettings.FindAsync([id], ct) is { } settings)
        {
            settings.Change(rules);
        }
        else
        {
            settings = ProductPaymentSettings.Create(id, rules);
            db.PaymentSettings.Add(settings);
        }

        await db.SaveChangesAsync(ct);
        ProductsLog.PaymentChanged(logger, id, settings.DisabledUses.Count, settings.Extras.Count, settings.ForeignCurrency.ToString());
        return TypedResults.Ok(settings.Rules);
    }
}
