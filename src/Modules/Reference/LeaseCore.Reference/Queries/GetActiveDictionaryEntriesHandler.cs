using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Reference.Queries;

/// <summary>Wolverine handler for the cross-module query.</summary>
[NonTransactional]
public static class GetActiveDictionaryEntriesHandler
{
    public static async Task<ActiveDictionaryEntries> Handle(GetActiveDictionaryEntries query, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == query.DictionaryCode, ct);
        if (dictionary is null)
        {
            return new ActiveDictionaryEntries(false, []);
        }

        var date = query.Date;
        var entries = await db.Entries.AsNoTracking()
            .Where(e => e.DictionaryId == dictionary.Id && e.ValidFrom <= date && (e.ValidTo == null || date < e.ValidTo))
            .OrderBy(e => e.SortOrder).ThenBy(e => e.Name)
            .Select(e => new DictionaryEntryRef(e.Code, e.Name, db.Entries.Where(p => p.Id == e.ParentId).Select(p => p.Code).FirstOrDefault()))
            .ToListAsync(ct);
        return new ActiveDictionaryEntries(true, entries, dictionary.IsArchived);
    }
}
