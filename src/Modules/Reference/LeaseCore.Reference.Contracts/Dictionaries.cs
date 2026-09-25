namespace LeaseCore.Reference.Contracts;

/// <summary>
/// Query (Wolverine mediator): entries of a dictionary valid on <paramref name="Date"/> (REF-1). Used to check
/// that a dictionary value is in force on the document date (CHR-4).
/// </summary>
public sealed record GetActiveDictionaryEntries(string DictionaryCode, DateOnly Date);

/// <param name="DictionaryExists">False when no dictionary has <see cref="GetActiveDictionaryEntries.DictionaryCode"/>.</param>
public sealed record ActiveDictionaryEntries(bool DictionaryExists, IReadOnlyList<DictionaryEntryRef> Entries);

public sealed record DictionaryEntryRef(string Code, string Name);
