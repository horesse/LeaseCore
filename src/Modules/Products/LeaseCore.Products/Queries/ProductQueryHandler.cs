using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using LeaseCore.Products.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Products.Queries;

/// <summary>Wolverine handlers for the cross-module product queries.</summary>
[NonTransactional]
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

    /// <summary>APP-1, APP-4: the version an application is bound to, with its form rules.</summary>
    public static async Task<ProductVersionSummary> Handle(GetProductVersionSummary query, ProductsDbContext db, CancellationToken ct)
    {
        var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == query.ProductVersionId, ct)
            ?? throw new NotFoundException($"Версия продукта {query.ProductVersionId} не найдена.");
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == version.ProductId, ct);
        return new ProductVersionSummary(
            product.Id,
            product.Code,
            product.Name,
            version.Id,
            version.Number,
            version.Status != ProductVersionStatus.Draft,
            version.Terms.ClientTypes,
            version.Terms.AssetTypeIds,
            version.Form.Sections
                .Where(s => s.Enabled || ApplicationForm.Mandatory.Contains(s.Section))
                .OrderBy(s => s.Order)
                .Select(s => new FormSectionRule((ApplicationSection)s.Section, s.Required || ApplicationForm.Mandatory.Contains(s.Section)))
                .ToList(),
            version.Form.Sections.Any(s => s.Section == FormSection.Extra && s.Enabled)
                ? version.Form.ExtraFields.OrderBy(f => f.Order).Select(f => new ExtraFieldRule(f.Code, f.Required)).ToList()
                : [],
            new ScheduleSettings(version.Terms.VatPercent, version.Terms.BuyoutPercent, version.Terms.SeasonalCoefficients),
            new ContractSettings(
                version.Terms.ContractNumberMask,
                version.Terms.ExchangeRateMarkupPercent,
                version.Terms.AllocationStrategy.ToString(),
                version.Terms.PenaltyRatePerDay,
                version.Terms.AgentFeePercent),
            version.ValidFrom,
            version.ValidTo,
            version.Form.Options);
    }

    /// <summary>FRM-6: rate, minimum advance, commission and eligibility of application terms.</summary>
    public static async Task<ProductTermsEvaluation> Handle(
        EvaluateProductTerms query, ProductsDbContext db, ProductReferencesLoader loader, IMessageBus bus, CancellationToken ct)
    {
        var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == query.ProductVersionId, ct)
            ?? throw new NotFoundException($"Версия продукта {query.ProductVersionId} не найдена.");
        if (version.Status == ProductVersionStatus.Draft)
        {
            throw new DomainException($"Версия {version.Number} ещё черновик: условия считаются только по опубликованной версии.");
        }

        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == version.ProductId, ct);
        var references = await loader.LoadAsync(version, query.Terms.Date, ct);
        var terms = query.Terms;

        // REF-4: «index + margin» takes the index value on the application date from Reference unless the caller gave it.
        var indexCodes = new[] { version.Terms.Rate, version.Terms.Advance, version.Terms.Commission }
            .Where(p => p is { Kind: PricingKind.IndexMargin, IndexCode: not null })
            .Select(p => p!.IndexCode!)
            .Where(code => terms.Indexes?.ContainsKey(code) != true)
            .Distinct()
            .ToList();
        if (indexCodes.Count > 0)
        {
            var found = await bus.InvokeAsync<RateIndexValues>(new GetRateIndexValues(indexCodes, terms.Date), ct);
            var indexes = new Dictionary<string, decimal>(terms.Indexes ?? new Dictionary<string, decimal>(), StringComparer.Ordinal);
            foreach (var (code, value) in found.Values)
            {
                indexes[code] = value;
            }

            terms = terms with { Indexes = indexes };
        }

        return ProductCalculator.Evaluate(product.Code, version, references.Schemas, references.ExtraFields, terms, references.Tables);
    }
}
