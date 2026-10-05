using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Formulas;
using LeaseCore.Products.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Products.Queries;

/// <summary>Wolverine handler: which products read a dictionary with <c>lookup()</c> (FRM-10, вне ТЗ).</summary>
[NonTransactional]
public static class DictionaryLookupsHandler
{
    public static async Task<DictionaryLookups> Handle(GetDictionaryLookups query, ProductsDbContext db, CancellationToken ct)
    {
        // Terms and rules are jsonb and formulas have to be parsed: the few versions there are are scanned in memory.
        var versions = await db.Versions.AsNoTracking().ToListAsync(ct);
        var reading = versions
            .Where(v => ProductCheck.Formulas(v.Terms, v.Rules)
                .Any(f => FormulaEngine.LookupTables(f.Expression).Contains(query.DictionaryCode, StringComparer.Ordinal)))
            .ToLookup(v => v.ProductId, v => v.Number);
        if (reading.Count == 0)
        {
            return new DictionaryLookups([]);
        }

        var productIds = reading.Select(g => g.Key).ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).OrderBy(p => p.Name).ToListAsync(ct);
        return new DictionaryLookups(products
            .Select(p => new DictionaryLookupUse(p.Id, p.Code, p.Name, reading[p.Id].Order().ToList()))
            .ToList());
    }
}
