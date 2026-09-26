using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

/// <summary>
/// An entry valid in the business period [ValidFrom, ValidTo). The same code may appear again later
/// (renamed value), but two periods of one code never overlap. Temporal via Hindsight, so the
/// system time of every change is kept too.
/// </summary>
public sealed class DictionaryEntry
{
    private DictionaryEntry()
    {
    }

    public long Id { get; private set; }

    public long DictionaryId { get; private set; }

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public int SortOrder { get; private set; }

    public long? ParentId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    /// <summary>FRM-10: the coefficient of this row when the dictionary serves as a table for <c>lookup()</c>.</summary>
    public decimal? Value { get; private set; }

    public static DictionaryEntry Create(
        ReferenceDictionary dictionary,
        string code,
        string name,
        int sortOrder,
        DateOnly validFrom,
        DateOnly? validTo,
        DictionaryEntry? parent,
        IEnumerable<DictionaryEntry> sameCode,
        decimal? value = null)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 64)
        {
            throw new DomainException("Код записи обязателен, до 64 символов.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Наименование записи обязательно.");
        }

        EnsurePeriod(validFrom, validTo);

        if (parent is not null)
        {
            if (!dictionary.IsHierarchical)
            {
                throw new DomainException($"Справочник «{dictionary.Name}» не иерархический.");
            }

            if (parent.DictionaryId != dictionary.Id)
            {
                throw new DomainException("Родительская запись должна быть из того же справочника.");
            }
        }

        var entry = new DictionaryEntry
        {
            DictionaryId = dictionary.Id,
            Code = code.Trim(),
            Name = name.Trim(),
            SortOrder = sortOrder,
            ParentId = parent?.Id,
            ValidFrom = validFrom,
            ValidTo = validTo,
            Value = EnsureValue(value),
        };
        entry.EnsureNoOverlap(sameCode);
        return entry;
    }

    public bool IsActiveOn(DateOnly date) => ValidFrom <= date && (ValidTo is null || date < ValidTo);

    public bool Overlaps(DateOnly from, DateOnly? to) =>
        (ValidTo is null || from < ValidTo) && (to is null || ValidFrom < to);

    public void Rename(string name, int sortOrder, decimal? value = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Наименование записи обязательно.") : name.Trim();
        SortOrder = sortOrder;
        Value = EnsureValue(value);
    }

    /// <summary>Ends the period: the entry stays for history and old documents but is not offered from <paramref name="validTo"/>.</summary>
    public void Close(DateOnly validTo)
    {
        EnsurePeriod(ValidFrom, validTo);
        ValidTo = validTo;
    }

    private void EnsureNoOverlap(IEnumerable<DictionaryEntry> sameCode)
    {
        if (sameCode.Any(e => !ReferenceEquals(e, this) && e.Code == Code && e.Overlaps(ValidFrom, ValidTo)))
        {
            throw new ConflictException($"Запись с кодом «{Code}» уже действует в этом периоде.");
        }
    }

    private static decimal? EnsureValue(decimal? value) =>
        value is < -1_000_000 or > 1_000_000 ? throw new DomainException("Коэффициент: от −1 000 000 до 1 000 000.") : value;

    private static void EnsurePeriod(DateOnly from, DateOnly? to)
    {
        if (to is not null && to <= from)
        {
            throw new DomainException("Дата окончания должна быть позже даты начала.");
        }
    }
}
