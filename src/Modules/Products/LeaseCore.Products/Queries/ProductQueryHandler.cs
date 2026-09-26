using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using LeaseCore.Products.Persistence;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Products.Queries;

/// <summary>Wolverine handlers for the cross-module product queries.</summary>
public static class ProductQueryHandler
{
    /// <summary>APP-1: the published version in force on the date. Archived versions are no longer offered.</summary>
    public static async Task<ActiveProductVersion> Handle(GetActiveProductVersion query, ProductsDbContext db, CancellationToken ct)
    {
        var date = query.Date;
        var version = await db.Versions.AsNoTracking()
            .Where(v => v.ProductId == query.ProductId && v.Status == ProductVersionStatus.Published
                && v.ValidFrom <= date && (v.ValidTo == null || date < v.ValidTo))
            .Select(v => new { v.Id, v.Number })
            .SingleOrDefaultAsync(ct);
        return new ActiveProductVersion(version?.Id, version?.Number);
    }

    /// <summary>FRM-6: rate, minimum advance, commission and eligibility of application terms.</summary>
    public static async Task<ProductTermsEvaluation> Handle(
        EvaluateProductTerms query, ProductsDbContext db, ProductReferencesLoader loader, CancellationToken ct)
    {
        var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == query.ProductVersionId, ct)
            ?? throw new NotFoundException($"Версия продукта {query.ProductVersionId} не найдена.");
        if (version.Status == ProductVersionStatus.Draft)
        {
            throw new DomainException($"Версия {version.Number} ещё черновик: условия считаются только по опубликованной версии.");
        }

        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == version.ProductId, ct);
        var references = await loader.LoadAsync(version, query.Terms.Date, ct);
        return ProductCalculator.Evaluate(product.Code, version, references.Schemas, references.ExtraFields, query.Terms);
    }
}
