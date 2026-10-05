using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Reference.Queries;

/// <summary>FRM-10: dictionaries with coefficients as lookup tables on a date.</summary>
[NonTransactional]
public static class GetLookupTablesHandler
{
    public static async Task<LookupTables> Handle(GetLookupTables query, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionaries = db.Dictionaries.AsNoTracking();
        if (query.Codes is { } codes)
        {
            var wanted = codes.Distinct(StringComparer.Ordinal).ToList();
            dictionaries = dictionaries.Where(d => wanted.Contains(d.Code));
        }
        else
        {
            dictionaries = dictionaries.Where(d => db.Entries.Any(e => e.DictionaryId == d.Id && e.Value != null));
        }

        var found = await dictionaries.OrderBy(d => d.Code).Select(d => new { d.Id, d.Code, d.Name }).ToListAsync(ct);
        var ids = found.Select(d => d.Id).ToList();
        var date = query.Date;
        var rows = (await db.Entries.AsNoTracking()
                .Where(e => ids.Contains(e.DictionaryId) && e.Value != null && e.ValidFrom <= date && (e.ValidTo == null || date < e.ValidTo))
                .Select(e => new { e.DictionaryId, e.Code, Value = e.Value!.Value })
                .ToListAsync(ct))
            .ToLookup(e => e.DictionaryId);
        return new LookupTables(found
            .Select(d => new LookupTableRef(
                d.Code, d.Name, rows[d.Id].ToDictionary(r => r.Code, r => r.Value, StringComparer.Ordinal)))
            .ToList());
    }
}
