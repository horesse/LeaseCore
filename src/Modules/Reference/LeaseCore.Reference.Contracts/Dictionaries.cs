namespace LeaseCore.Reference.Contracts;

/// <summary>
/// Query (Wolverine mediator): entries of a dictionary valid on <paramref name="Date"/> (REF-1). Used to check
/// that a dictionary value is in force on the document date (CHR-4).
/// </summary>
public sealed record GetActiveDictionaryEntries(string DictionaryCode, DateOnly Date);

/// <param name="DictionaryExists">False when no dictionary has <see cref="GetActiveDictionaryEntries.DictionaryCode"/>.</param>
/// <param name="IsArchived">The dictionary is archived: its entries still validate documents, but new characteristics do not take it.</param>
public sealed record ActiveDictionaryEntries(bool DictionaryExists, IReadOnlyList<DictionaryEntryRef> Entries, bool IsArchived = false);

/// <param name="ParentCode">The parent entry's code in a hierarchical dictionary (CHR-6 марка → модель).</param>
public sealed record DictionaryEntryRef(string Code, string Name, string? ParentCode = null);

/// <summary>
/// Query (Wolverine mediator), FRM-10: dictionaries as tables of coefficients for <c>lookup('code', key)</c>. Each
/// table holds the entries valid on <paramref name="Date"/> that have a coefficient, by entry code. With
/// <paramref name="Codes"/> the named dictionaries are returned (a missing one is left out); without it, every
/// dictionary that has a coefficient on some entry.
/// </summary>
public sealed record GetLookupTables(IReadOnlyList<string>? Codes, DateOnly Date);

public sealed record LookupTables(IReadOnlyList<LookupTableRef> Tables);

public sealed record LookupTableRef(string Code, string Name, IReadOnlyDictionary<string, decimal> Rows);
