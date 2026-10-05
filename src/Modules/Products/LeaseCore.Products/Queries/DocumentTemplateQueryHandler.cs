using LeaseCore.Products.Contracts;
using LeaseCore.Products.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Products.Queries;

/// <summary>DOC-1: the templates Contracts prints from.</summary>
[NonTransactional]
public static class DocumentTemplateQueryHandler
{
    /// <summary>One template per document type in force on the date; the product's own wins over one for all products.</summary>
    public static async Task<DocumentTemplates> Handle(GetDocumentTemplates query, ProductsDbContext db, CancellationToken ct)
    {
        var date = query.OnDate;
        var templates = await db.DocumentTemplates.AsNoTracking()
            .Where(t => (t.ProductId == query.ProductId || t.ProductId == null)
                && t.ValidFrom <= date && (t.ValidTo == null || date < t.ValidTo))
            .ToListAsync(ct);
        return new DocumentTemplates(templates
            .GroupBy(t => t.Type)
            .Select(g => g.OrderBy(t => t.ProductId is null).First().ToRef())
            .OrderBy(t => t.Type)
            .ToList());
    }
}
